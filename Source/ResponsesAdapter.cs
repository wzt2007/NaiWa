using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
namespace Naiwa {
    // Stateless complete responses; opaque native items are replayed only to the same endpoint/model.
    static class ResponsesAdapter {
        static Dictionary<string,object> O(params object[] pairs){var d=new Dictionary<string,object>();for(int i=0;i<pairs.Length;i+=2)d[(string)pairs[i]]=pairs[i+1];return d;}
        public static object Request(Config c,Dictionary<string,object> payload){
            var input=new List<object>();
            foreach(var m in WebJson.List(WebJson.G(payload,"messages"))){string role=WebJson.S(m,"role");object native=WebJson.G(m,"_native");
                if(role=="assistant"&&native!=null){if(WebJson.S(m,"_native_key")!=ProviderProfiles.Key(c))throw new Exception("原生响应所属地址或模型已变化，不能复用签名。请开始新轮次。");foreach(var item in WebJson.List(native))input.Add(item);continue;}
                if(role=="tool"){input.Add(O("type","function_call_output","call_id",WebJson.S(m,"tool_call_id"),"output",WebJson.S(m,"content")));continue;}
                object content=WebJson.G(m,"content");if(content is string){if(!String.IsNullOrEmpty((string)content))input.Add(O("role",role,"content",content));}
                else {var parts=new List<object>();foreach(var part in WebJson.List(content)){string type=WebJson.S(part,"type");if(type=="text")parts.Add(O("type","input_text","text",WebJson.S(part,"text")));else if(type=="image_url")parts.Add(O("type","input_image","image_url",WebJson.S(WebJson.G(part,"image_url"),"url")));else throw new Exception("Responses 当前支持文本和图片，暂不支持该附件类型。");}if(parts.Count>0)input.Add(O("role",role,"content",parts));}
                foreach(var call in WebJson.List(WebJson.G(m,"tool_calls")))input.Add(O("type","function_call","call_id",WebJson.S(call,"id"),"name",WebJson.S(WebJson.G(call,"function"),"name"),"arguments",WebJson.S(WebJson.G(call,"function"),"arguments")));
            }
            var body=O("model",c.Model,"input",input,"stream",false,"store",false,"include",new[]{"reasoning.encrypted_content"},"max_output_tokens",Providers.OutputReserve(c));var defs=new List<object>();
            foreach(var t in WebJson.List(WebJson.G(payload,"tools"))){var f=WebJson.G(t,"function");defs.Add(O("type","function","name",WebJson.S(f,"name"),"description",WebJson.S(f,"description"),"parameters",WebJson.G(f,"parameters"),"strict",false));}
            if(defs.Count>0){body["tools"]=defs;body["tool_choice"]=WebJson.G(payload,"tool_choice")??"auto";body["parallel_tool_calls"]=false;}
            var p=ProviderProfiles.Get(c);if(p.Reasoning.StartsWith("openai-"))body["reasoning"]=O("effort",p.Reasoning.Substring(7));return body;
        }
        public static Dictionary<string,object> Response(Config c,Dictionary<string,object> root){
            if(root==null||WebJson.G(root,"error")!=null||WebJson.S(root,"status")!="completed")throw new ModelResponseException("incomplete_response","body","Responses 未完整完成，未执行本次工具；请核对输出预算、服务错误或取消状态。",null);
            var items=WebJson.List(WebJson.G(root,"output")).ToList();var text=new StringBuilder();var calls=new List<object>();
            foreach(var item in items){string type=WebJson.S(item,"type"),status=WebJson.S(item,"status");if(status.Length>0&&status!="completed")throw new Exception("Responses 返回了未完成的输出项；本次工具未执行。");
                if(type=="message"){foreach(var part in WebJson.List(WebJson.G(item,"content"))){string kind=WebJson.S(part,"type");if(kind=="output_text")text.Append(WebJson.S(part,"text"));else if(kind=="refusal")throw new Exception("模型拒绝本次请求，未执行工具。");}}
                else if(type=="function_call")calls.Add(O("id",WebJson.S(item,"call_id"),"type","function","function",O("name",WebJson.S(item,"name"),"arguments",WebJson.S(item,"arguments"))));
                else if(type!="reasoning")throw new Exception("Responses 返回尚未适配的输出类型；本次工具未执行。");
            }
            var message=O("role","assistant","content",text.ToString(),"_native",items,"_native_key",ProviderProfiles.Key(c));if(calls.Count>0)message["tool_calls"]=calls;
            string finish=calls.Count>0?"tool_calls":"stop";ModelToolValidation.Check(message,finish,"tool_calls");if(calls.Count==0&&text.Length==0)throw new ModelResponseException("empty_text","body","Responses 完成但没有正文或工具调用。",null);
            var result=O("choices",new object[]{O("message",message,"finish_reason",finish)});var usage=WebJson.G(root,"usage");if(usage!=null)result["usage"]=usage;ProviderProfiles.Observed(c,calls.Count>0);return result;
        }
    }
}
