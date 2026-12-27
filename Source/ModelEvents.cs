using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
namespace Naiwa {
    // One bounded SSE framer for plain replies and complete tool assembly.
    sealed class ModelEvents {
        readonly StringBuilder line=new StringBuilder(),data=new StringBuilder();readonly Func<string,bool> emit;
        public ModelEvents(Func<string,bool> emit){this.emit=emit;}
        public bool Push(string chunk){foreach(char c in chunk){if(c!='\n'){line.Append(c);if(line.Length>2000000)throw new Exception("模型事件行过大");continue;}string value=line.ToString().TrimEnd('\r');line.Clear();if(value.Length==0){if(data.Length>0){string body=data.ToString().Trim();data.Clear();if(emit(body))return true;}}else if(value.StartsWith("data:")){data.AppendLine(value.Substring(5).TrimStart());if(data.Length>2000000)throw new Exception("模型事件过大");}}return false;}
        public static bool IsStream(HttpResponseMessage r){return r.Content.Headers.ContentType!=null&&String.Equals(r.Content.Headers.ContentType.MediaType,"text/event-stream",StringComparison.OrdinalIgnoreCase);}
        public static ModelResponseException Incomplete(){Diagnostics.Write("api.response.incomplete","replay=false toolsExecuted=false usageUnknown=true");return new ModelResponseException("incomplete_stream","body","模型数据流未完整结束；已显示的文字可能不完整，本次工具未执行。未自动重发，用量可能不完整。",null);}
    }
    static class ModelToolStream {
        sealed class Call {public string Id="",Name="",Type="";public StringBuilder Args=new StringBuilder();}
        public static async Task<Dictionary<string,object>> Read(Config config,HttpResponseMessage response,CancellationToken token){
            var json=new System.Web.Script.Serialization.JavaScriptSerializer{MaxJsonLength=8000000};if(!ModelEvents.IsStream(response))return Providers.Response(config,json.Deserialize<Dictionary<string,object>>(await ModelResponse.Read(response,token)));
            var calls=new SortedDictionary<int,Call>();var content=new StringBuilder();var reasoning=new StringBuilder();string finish="";bool done=false;object usage=null;
            var events=new ModelEvents(data=>{if(data=="[DONE]"){done=true;return true;}var root=WebJson.Parse(data);if(root.ContainsKey("error"))throw new ModelResponseException("stream_error","body","服务商在生成期间返回错误；未执行本次工具，未重发。",null);object raw;if(root.TryGetValue("usage",out raw)&&raw!=null)usage=raw;
                if(root.TryGetValue("choices",out raw)&&raw is System.Collections.IEnumerable)foreach(var item in (System.Collections.IEnumerable)raw){var choice=item as Dictionary<string,object>;if(choice==null)continue;if(choice.ContainsKey("index")&&Convert.ToInt32(choice["index"])!=0)continue;string stop=WebJson.S(choice,"finish_reason");if(stop.Length>0)finish=stop;object deltaRaw;if(!choice.TryGetValue("delta",out deltaRaw))continue;var delta=deltaRaw as Dictionary<string,object>;if(delta==null)continue;content.Append(WebJson.S(delta,"content"));reasoning.Append(WebJson.S(delta,"reasoning_content"));if(!String.IsNullOrEmpty(WebJson.S(delta,"refusal")))throw new Exception("模型拒绝本次请求，未执行工具。");object tc;if(delta.TryGetValue("tool_calls",out tc)&&tc is System.Collections.IEnumerable)foreach(var obj in (System.Collections.IEnumerable)tc){var d=obj as Dictionary<string,object>;if(d==null||!d.ContainsKey("index"))throw ModelEvents.Incomplete();int index=Convert.ToInt32(d["index"]);if(index<0||index>=32)throw new Exception("单次工具数量超过32");Call call;if(!calls.TryGetValue(index,out call)){call=new Call();calls[index]=call;}call.Id+=WebJson.S(d,"id");call.Type+=WebJson.S(d,"type");object fn;var f=d.TryGetValue("function",out fn)?fn as Dictionary<string,object>:null;if(f!=null){call.Name+=WebJson.S(f,"name");call.Args.Append(WebJson.S(f,"arguments"));}}
                }return false;});
            await ModelResponse.Consume(response,token,events.Push);
            if(!done||String.IsNullOrEmpty(finish))throw ModelEvents.Incomplete();if(calls.Count>0&&finish!="tool_calls")throw ModelEvents.Incomplete();
            var message=new Dictionary<string,object>{{"role","assistant"},{"content",content.ToString()}};if(reasoning.Length>0)message["reasoning_content"]=reasoning.ToString();
            if(calls.Count>0){var ids=new HashSet<string>();foreach(var c in calls.Values){if(c.Id.Length==0||c.Name.Length==0||c.Type!="function"||!ids.Add(c.Id))throw ModelEvents.Incomplete();if(!(json.DeserializeObject(c.Args.ToString()) is Dictionary<string,object>))throw ModelEvents.Incomplete();}message["tool_calls"]=calls.Values.Select(c=>(object)new{ id=c.Id,type="function",function=new{name=c.Name,arguments=c.Args.ToString()}}).ToArray();}
            var result=new Dictionary<string,object>{{"choices",new object[]{new Dictionary<string,object>{{"message",message},{"finish_reason",finish}}}}};if(usage!=null)result["usage"]=usage;Diagnostics.Write("api.tool_stream","complete=true toolCount="+calls.Count+" usageReported="+(usage!=null));return Providers.Response(config,json.Deserialize<Dictionary<string,object>>(json.Serialize(result)));
        }
    }
}
