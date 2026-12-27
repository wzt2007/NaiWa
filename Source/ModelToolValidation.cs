using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
namespace Naiwa {
    static class ModelToolValidation {
        static ModelResponseException Invalid(){Diagnostics.Write("api.tool_response.invalid","batchRejected=true toolsExecuted=false replay=false");return new ModelResponseException("invalid_tool_response","body","模型工具回复不完整或格式不一致，本组工具均未执行，未自动重发。此前已完成的操作仍有效；请基于已有结果继续。",null);}
        internal static void Check(Dictionary<string,object> message,string finish,string expected) {
            if(message==null)throw Invalid();object raw;
            if(!message.TryGetValue("tool_calls",out raw)||raw==null){if(finish=="tool_calls"||finish=="tool_use")throw Invalid();return;}
            var list=raw as IEnumerable;if(list==null||raw is string||raw is IDictionary)throw Invalid();
            var calls=list.Cast<object>().ToList();if(calls.Count==0){if(finish=="tool_calls"||finish=="tool_use")throw Invalid();return;}
            if(calls.Count>32||finish!=expected)throw Invalid();
            object refusal;if(message.TryGetValue("refusal",out refusal)&&!String.IsNullOrEmpty(Convert.ToString(refusal)))throw Invalid();
            var ids=new HashSet<string>(StringComparer.Ordinal);
            foreach(var item in calls){var call=item as Dictionary<string,object>;if(call==null)throw Invalid();object id,type,fn;
                if(!call.TryGetValue("id",out id)||!(id is string)||String.IsNullOrWhiteSpace((string)id)||!ids.Add((string)id)||!call.TryGetValue("type",out type)||!Equals(type,"function")||!call.TryGetValue("function",out fn))throw Invalid();
                var function=fn as Dictionary<string,object>;object name,args;if(function==null||!function.TryGetValue("name",out name)||!(name is string)||String.IsNullOrWhiteSpace((string)name)||!function.TryGetValue("arguments",out args)||!(args is string))throw Invalid();
                try{if(!(MemoryFiles.Json().DeserializeObject((string)args) is Dictionary<string,object>))throw Invalid();}catch(ModelResponseException){throw;}catch{throw Invalid();}
            }
        }
    }
}
