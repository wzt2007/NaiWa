using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Web.Script.Serialization;

namespace Naiwa {
    // Internal conversation format stays Chat Completions; adapters translate at the boundary.
    static class Providers {
        internal const int TextBudgetMultiplier=2;
        internal const long MaximumTextBudgetBytes=400000L;
        internal static int OutputReserve(Config config){int standard=Math.Max(1024,Math.Min(32768,(ProviderProfiles.Get(config).OutputTokens==0?config.Memory.OutputReserveTokens:ProviderProfiles.Get(config).OutputTokens)));return config.RequestOutputLimit>0?Math.Min(standard,Math.Max(128,config.RequestOutputLimit)):standard;}
        internal static long ContextTextLimit(Config config,long systemBytes,long toolSchemaBytes){
            // UTF-8 bytes are a conservative token upper bound, not provider tokenization.
            long window=Math.Max(8192,Math.Min(2000000,ProviderProfiles.Get(config).ContextTokens==0?config.Memory.ContextTokens:ProviderProfiles.Get(config).ContextTokens));
            return Math.Max(2048,Math.Min(MaximumTextBudgetBytes,window-OutputReserve(config)-4096));
        }
        static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength=20000000 }; }
        static Dictionary<string,object> D(object value) { return value as Dictionary<string,object> ?? new Dictionary<string,object>(); }
        static object Get(Dictionary<string,object> d,string key) { object value; return d.TryGetValue(key,out value)?value:null; }
        static string S(Dictionary<string,object> d,string key) { return Convert.ToString(Get(d,key))??""; }
        static IEnumerable<Dictionary<string,object>> Items(object value) {
            var list=value as IEnumerable;
            if(list==null || value is string) yield break;
            foreach(var item in list) yield return D(item);
        }
        static Dictionary<string,object> Obj(params object[] pairs) {
            var d=new Dictionary<string,object>(); for(int i=0;i<pairs.Length;i+=2) d[(string)pairs[i]]=pairs[i+1]; return d;
        }
        static long TextBytes(object value) {
            var text=value as string;if(text!=null)return text.StartsWith("data:")?0:Encoding.UTF8.GetByteCount(text);
            var obj=value as Dictionary<string,object>;if(obj!=null)return obj.Values.Sum(v=>TextBytes(v));
            var items=value as IEnumerable;if(items!=null){long total=0;foreach(var item in items)total+=TextBytes(item);return total;}return 0;
        }
        static int MediaCount(object value){var obj=value as Dictionary<string,object>;if(obj!=null){string kind=S(obj,"type");if(kind=="image_url"||kind=="file")return 1;return obj.Values.Sum(v=>MediaCount(v));}var list=value as IEnumerable;if(list!=null&&!(value is string)){int total=0;foreach(var item in list)total+=MediaCount(item);return total;}return 0;}
        // Compact prose only. Tool names, schema shape, required fields, enums and validation constraints stay exact.
        static int CompactDescriptions(object value,int cap){
            var obj=value as Dictionary<string,object>;int count=0;
            if(obj!=null){foreach(string key in obj.Keys.ToArray()){if(new[]{"enum","const","default","examples"}.Contains(key))continue;var description=obj[key] as string;if(key=="description"&&description!=null&&MemoryBudget.Cost(description)>cap){obj[key]=MemoryBudget.Clip(description,Math.Max(40,cap-100))+" [abridged; use describe_tool for full instructions]";count++;}else count+=CompactDescriptions(obj[key],cap);}return count;}
            var list=value as IEnumerable;if(list!=null&&!(value is string))foreach(var item in list)count+=CompactDescriptions(item,cap);return count;
        }
        static void FitContext(Config config,Dictionary<string,object> payload){
            var messages=Items(Get(payload,"messages")).ToList();if(messages.Count==0)return;
            payload["max_tokens"]=OutputReserve(config);
            long system=messages.Where(m=>S(m,"role")=="system").Sum(m=>TextBytes(m)),definitions=TextBytes(Get(payload,"tools"));
            long limit=Math.Max(2048,ContextTextLimit(config,system,definitions)-MediaCount(messages)*8192L);
            long originalDefinitions=definitions;int compacted=0;
            // Leave room for user turns and tool receipts even when all tools fit by themselves.
            long schemaTarget=Math.Max(4096,Math.Min(limit/3,limit-system-24000));
            var toolList=Items(Get(payload,"tools")).ToList();
            foreach(int cap in new[]{1200,600,300,180}){
                if(TextBytes(Get(payload,"tools"))<=schemaTarget)break;
                // External services can advertise lengthy instructions. Compact these first.
                foreach(var tool in toolList.Where(t=>S(D(Get(t,"function")),"name").StartsWith("mcp_")))compacted+=CompactDescriptions(tool,cap);
            }
            foreach(int cap in new[]{800,400,180}){if(TextBytes(Get(payload,"tools"))<=schemaTarget)break;foreach(var tool in toolList)compacted+=CompactDescriptions(tool,cap);}
            if(compacted>0){messages.Insert(0,Obj("role","system","content","工具说明中abridged表示只精简了说明文字，名称、参数结构、必填项和约束保持原样。需要使用说明被精简的工具时，先用describe_tool读取该工具完整定义，按next_offset读完再调用；不能猜被省略的参数含义或操作条件。该查询不执行目标工具。所有权限和审批规则仍由宿主执行。"));payload["messages"]=messages;system=messages.Where(m=>S(m,"role")=="system").Sum(m=>TextBytes(m));}
            definitions=TextBytes(Get(payload,"tools"));
            int dropped=0;var selected=new List<ContextPiece>(config.ContextPieces??new List<ContextPiece>());
            // Only replace an exact request-owned prefix. Routing, tool permissions and user personality remain intact.
            string originalSystem=config.SystemPrompt();string ownedSuffix="";var owned=messages.FirstOrDefault(m=>S(m,"role")=="system"&&S(m,"content").StartsWith(originalSystem,StringComparison.Ordinal));
            if(owned!=null&&selected.Count>0&&config.MemoryContext==ContextWeave.Render(selected)){
                string suffix=S(owned,"content").Substring(originalSystem.Length);ownedSuffix=suffix;var fitted=config.Copy();
                long allowance=Math.Max(1200,Math.Min(16000,limit/6));
                foreach(var part in selected.OrderBy(p=>p.Priority).ToArray()){
                    if(MemoryBudget.Cost(fitted.MemoryContext)<=allowance)break;
                    selected.Remove(part);dropped++;fitted.MemoryContext=ContextWeave.Render(selected)+"\n部分历史资料未装入本轮；需要细节时使用已有记忆检索工具，不根据摘要补写事实。";
                    owned["content"]=fitted.SystemPrompt()+suffix;
                }
                system=messages.Where(m=>S(m,"role")=="system").Sum(m=>TextBytes(m));
            }
            var references=new Dictionary<Dictionary<string,object>,string>();if(config.RequestArchive!=null)foreach(var message in messages.Where(m=>S(m,"role")!="system")){string text=Get(message,"content") as string;if(text!=null){string id=config.RequestArchive.Keep(S(message,"role"),text);if(id.Length>0)references[message]=id;}}
            int removed=0,shortened=0,excerpted=0;var allTools=messages.Where(m=>S(m,"role")=="tool").ToList();
            // Identical results retain one full copy. Keep protocol IDs and all function arguments intact.
            var seen=new HashSet<string>();foreach(var message in allTools.AsEnumerable().Reverse()){string value=Get(message,"content") as string;if(value==null||MemoryBudget.Cost(value)<1200)continue;if(!seen.Add(value)){message["content"]="[相同工具结果已在本轮后续回执完整保留；调用ID仍保留。]";shortened++;}}
            foreach(int cap in new[]{10000,5000,2000}){
                if(TextBytes(payload)<=limit)break;
                // Most recent tool results are interpreted first; shorten older ones before the latest.
                foreach(var message in allTools){if(TextBytes(payload)<=limit)break;string value=Get(message,"content") as string;if(value==null||MemoryBudget.Cost(value)<=cap)continue;int room=cap-240;string tail=value.Substring(Math.Max(0,value.Length-room/8));string reference=references.ContainsKey(message)?"\n原文引用："+references[message]+"；用read_context分页读取，不重复执行原工具。":"";message["content"]=MemoryBudget.Clip(value,room*2/3)+"\n[中间内容因预算省略；不是失败证据。需要细节请分页读取或缩小范围，不要重复执行写操作。]\n"+MemoryBudget.Clip(tail,room/3)+reference;shortened++;}
            }
            int protectedUser=messages.FindLastIndex(m=>S(m,"role")=="user"),users=0;
            for(int i=messages.Count-1;i>=0;i--)if(S(messages[i],"role")=="user"&&++users==3){protectedUser=i;break;}
            if(users<3)protectedUser=messages.FindIndex(m=>S(m,"role")=="user");
            object protectedMessage=protectedUser>=0?messages[protectedUser]:null;
            while(TextBytes(payload)>limit){int first=messages.FindIndex(m=>S(m,"role")!="system"),protect=protectedMessage==null?0:messages.IndexOf((Dictionary<string,object>)protectedMessage);if(first<0||first>=protect)break;int next=messages.FindIndex(first+1,m=>S(m,"role")=="user");if(next<0||next>protect)break;for(int i=next-1;i>=first;i--)if(S(messages[i],"role")!="system"){messages.RemoveAt(i);removed++;}payload["messages"]=messages;}
            // Older recent text may be excerpted only when its exact original is retrievable in this request.
            int currentUser=messages.FindLastIndex(m=>S(m,"role")=="user");
            if(config.RequestArchive!=null)foreach(var message in messages.Take(Math.Max(0,currentUser)).Where(m=>S(m,"role")!="system"&&S(m,"role")!="tool"&&!m.ContainsKey("tool_calls"))){
                if(TextBytes(payload)<=limit)break;string value=Get(message,"content") as string;if(value==null||MemoryBudget.Cost(value)<2400||!references.ContainsKey(message))continue;
                message["content"]=MemoryBudget.Clip(value,1600)+"\n[历史消息节选，原文引用："+references[message]+"。需要准确细节请用read_context分页读取，不能补写被省略内容。]";excerpted++;
            }
            if(owned!=null&&config.MemoryContext==ContextWeave.Render(config.ContextPieces)){
                foreach(var part in selected.OrderBy(p=>p.Priority).ToArray()){
                    if(TextBytes(payload)<=limit)break;selected.Remove(part);dropped++;var fitted=config.Copy();fitted.MemoryContext=ContextWeave.Render(selected)+"\n部分历史资料未装入本轮；需要细节时使用已有记忆检索工具，不根据摘要补写事实。";
                    owned["content"]=fitted.SystemPrompt()+ownedSuffix;
                }
                system=messages.Where(m=>S(m,"role")=="system").Sum(m=>TextBytes(m));
            }
            long total=TextBytes(payload);Diagnostics.Write("context.budget","textBytes="+total+" limitBytes="+limit+" modelWindow="+config.Memory.ContextTokens+" outputReserve="+OutputReserve(config)+" systemBytes="+system+" toolSchemaBytes="+definitions+" originalToolSchemaBytes="+originalDefinitions+" compactedDescriptions="+compacted+" historyBytes="+messages.Where(m=>S(m,"role")!="system").Sum(m=>TextBytes(m))+" removedMessages="+removed+" shortenedToolResults="+shortened+" historicalExcerpts="+excerpted+" protectedRecentTurns=2 droppedMemorySections="+dropped);
            if(config.ContextNotice!=null)config.ContextNotice("[上下文] 本次装入 "+total+" / "+limit+" 字节（保守估算）；历史资料分区 "+selected.Count+"，暂缓 "+dropped+"；移出旧消息 "+removed+"，精简回执 "+shortened+"，节选历史 "+excerpted+"。原文及长期记忆保留。\n");
            if(total>limit)throw new Exception("上下文预算不足："+total+" / "+limit+" 字节（保守估算，不是服务商Token）。其中系统提示 "+system+"、工具定义 "+definitions+" 字节。已精简工具说明、压缩工具结果并移除较早整轮对话；当前输入及工具参数保持完整，历史节选有原文引用时可分页读取。请减少本次附件或已连接工具，或在记忆设置中按服务商实际窗口调整预算。原文和记忆没有删除。");
        }
        public static HttpRequestMessage Request(Config config,object canonical,bool streaming) {
            var json=Json(); var payload=json.Deserialize<Dictionary<string,object>>(json.Serialize(canonical));
            FitContext(config,payload);
            var profile=ProviderProfiles.Get(config);streaming=streaming&&profile.Streaming&&config.Provider!="responses";payload["stream"]=streaming;if(streaming&&(config.Provider=="deepseek"||config.Provider=="qwen"))payload["stream_options"]=Obj("include_usage",true);Diagnostics.Write("api.request.mode","protocol="+config.Provider+" streaming="+streaming+" reasoning="+profile.Reasoning+" replay=false");
            if(!profile.Tools&&Items(Get(payload,"tools")).Any())throw new Exception("当前模型配置不支持工具调用；可在API能力设置中调整，未发送工具请求。");
            if(profile.Images=="no"&&MediaCount(Get(payload,"messages"))>0)throw new Exception("当前模型配置不支持图片/附件，请换用支持的模型。");
            if(config.Provider!="anthropic"&&config.Provider!="gemini"&&config.Provider!="responses"){
                foreach(var message in Items(Get(payload,"messages"))){foreach(var field in message.Keys.Where(k=>k.StartsWith("_")).ToArray())message.Remove(field);}
                if(profile.OutputField=="max_completion_tokens"){payload["max_completion_tokens"]=payload["max_tokens"];payload.Remove("max_tokens");}
                if(config.Provider=="qwen"&&(profile.Reasoning=="qwen-on"||profile.Reasoning=="qwen-off"))payload["enable_thinking"]=profile.Reasoning=="qwen-on";
                if(profile.Reasoning=="deepseek")payload["thinking"]=Obj("type","enabled");
                else if(profile.Reasoning=="off"||profile.Reasoning=="deepseek-off")payload["thinking"]=Obj("type","disabled");
                else if(profile.Reasoning.StartsWith("openai-"))payload["reasoning_effort"]=profile.Reasoning.Substring(7);
            }
            bool claude=config.Provider=="anthropic",gemini=config.Provider=="gemini";
            Uri endpoint=config.Endpoint();
            if(gemini && streaming) endpoint=new Uri(endpoint.AbsoluteUri.Substring(0,endpoint.AbsoluteUri.Length-":generateContent".Length)+":streamGenerateContent?alt=sse");
            var request=new HttpRequestMessage(HttpMethod.Post,endpoint);
            try {
                ModelConnections.Apply(request,config);
                object body=config.Provider=="responses"?ResponsesAdapter.Request(config,payload):claude || gemini ? ConvertRequest(config,payload,streaming,gemini) : payload;
                request.Content=new StringContent(json.Serialize(body),Encoding.UTF8,"application/json"); return request;
            } catch { request.Dispose(); throw; }
        }
        static List<object> Content(object content,bool gemini) {
            var parts=new List<object>();
            if(content is string) { if(((string)content).Length>0) parts.Add(gemini?Obj("text",content):Obj("type","text","text",content)); return parts; }
            foreach(var part in Items(content)) {
                if(S(part,"type")=="text") parts.Add(gemini?Obj("text",S(part,"text")):Obj("type","text","text",S(part,"text")));
                else if(S(part,"type")=="file") {
                    string url=S(D(Get(part,"file")),"file_data"); int comma=url.IndexOf(',');
                    if(!url.StartsWith("data:application/pdf;base64,") || comma<0) throw new Exception("不支持的文件内容。");
                    string data=url.Substring(comma+1);
                    parts.Add(gemini?Obj("inlineData",Obj("mimeType","application/pdf","data",data)):Obj("type","document","source",Obj("type","base64","media_type","application/pdf","data",data)));
                }
                else if(S(part,"type")=="image_url") {
                    string url=S(D(Get(part,"image_url")),"url"); int comma=url.IndexOf(',');
                    if(!url.StartsWith("data:image/") || comma<0 || !url.Substring(0,comma).EndsWith(";base64")) throw new Exception("图片数据格式无效，需要 base64 图片。");
                    string mime=url.Substring(5,url.IndexOf(';')-5),data=url.Substring(comma+1);
                    parts.Add(gemini?Obj("inlineData",Obj("mimeType",mime,"data",data)):Obj("type","image","source",Obj("type","base64","media_type",mime,"data",data)));
                }
            } return parts;
        }
        static void Append(List<object> messages,string role,List<object> parts,bool gemini) {
            if(parts.Count==0) return;
            string field=gemini?"parts":"content";
            var last=messages.Count>0?D(messages[messages.Count-1]):null;
            // Anthropic requires tool_result first, then screenshot/text in the same user turn.
            if(last!=null && S(last,"role")==role && Get(last,field) is List<object>) ((List<object>)last[field]).AddRange(parts);
            else messages.Add(Obj("role",role,field,parts));
        }
        static object ConvertRequest(Config config,Dictionary<string,object> payload,bool streaming,bool gemini) {
            var messages=new List<object>(); var system=new List<string>();
            var toolNames=new Dictionary<string,string>(); var nativeIDs=new Dictionary<string,string>();
            foreach(var message in Items(Get(payload,"messages"))) {
                string role=S(message,"role");
                if(role=="system") { system.Add(S(message,"content")); continue; }
                if(role=="assistant") {
                    foreach(var call in Items(Get(message,"tool_calls"))) toolNames[S(call,"id")]=S(D(Get(call,"function")),"name");
                    object native=Get(message,"_native");if(native!=null&&S(message,"_native_key")!=ProviderProfiles.Key(config))throw new Exception("工具轮次所属接口/模型已变化，不能复用原生推理签名；请从保存的任务进度开始新轮次。");
                    if(native!=null) {
                        if(gemini) {
                            var original=D(native);
                            foreach(var part in Items(Get(original,"parts"))) {
                                var function=D(Get(part,"functionCall")); string id=S(function,"id");
                                if(id.Length>0) nativeIDs[id]=id;
                            }
                            // Replay full original parts, including Gemini thoughtSignature.
                            messages.Add(original);
                        } else messages.Add(Obj("role","assistant","content",native));
                        continue;
                    }
                    var assistantParts=Content(Get(message,"content"),gemini);foreach(var call in Items(Get(message,"tool_calls"))){var fn=D(Get(call,"function"));object arguments=Json().DeserializeObject(S(fn,"arguments"));assistantParts.Add(gemini?Obj("functionCall",Obj("name",S(fn,"name"),"args",arguments,"id",S(call,"id"))):Obj("type","tool_use","id",S(call,"id"),"name",S(fn,"name"),"input",arguments));if(gemini)nativeIDs[S(call,"id")]=S(call,"id");}Append(messages,gemini?"model":"assistant",assistantParts,gemini); continue;
                }
                if(role=="tool") {
                    string id=S(message,"tool_call_id"),name;
                    if(!toolNames.TryGetValue(id,out name)) throw new Exception("工具响应缺少对应调用，已停止请求。");
                    object part;
                    if(gemini) {
                        var response=Obj("name",name,"response",Obj("result",S(message,"content")));
                        if(nativeIDs.ContainsKey(id)) response["id"]=id;
                        part=Obj("functionResponse",response);
                    } else part=Obj("type","tool_result","tool_use_id",id,"content",S(message,"content"),"is_error",Get(message,"_tool_error") is bool&&(bool)message["_tool_error"]);
                    Append(messages,"user",new List<object>{part},gemini); continue;
                }
                Append(messages,"user",Content(Get(message,"content"),gemini),gemini);
            }
            var body=gemini?Obj("contents",messages,"systemInstruction",Obj("parts",new object[]{Obj("text",String.Join("\n\n",system))})):Obj("model",config.Model,"max_tokens",4096,"system",String.Join("\n\n",system),"messages",messages,"stream",streaming);
            if(payload.ContainsKey("max_tokens")){if(gemini)body["generationConfig"]=Obj("maxOutputTokens",payload["max_tokens"]);else body["max_tokens"]=payload["max_tokens"];}
            var profile=ProviderProfiles.Get(config);
            if(!gemini){if(profile.Reasoning=="claude-adaptive")body["thinking"]=Obj("type","adaptive");else if(profile.Reasoning=="claude-budget"){if(profile.ThinkingBudget>=OutputReserve(config))throw new Exception("思考预算必须小于输出预算");body["thinking"]=Obj("type","enabled","budget_tokens",profile.ThinkingBudget);}else if(profile.Reasoning=="off")body["thinking"]=Obj("type","disabled");}
            else if(profile.Reasoning.StartsWith("gemini-")){var generation=D(Get(body,"generationConfig"));generation["thinkingConfig"]=profile.Reasoning=="gemini-budget"?Obj("thinkingBudget",profile.ThinkingBudget):Obj("thinkingLevel",profile.Reasoning=="gemini-low"?"low":"high");body["generationConfig"]=generation;}
            var declarations=new List<object>();
            foreach(var tool in Items(Get(payload,"tools"))) {
                var f=D(Get(tool,"function"));
                declarations.Add(gemini?Obj("name",S(f,"name"),"description",S(f,"description"),"parametersJsonSchema",Get(f,"parameters")):Obj("name",S(f,"name"),"description",S(f,"description"),"input_schema",Get(f,"parameters")));
            }
            if(declarations.Count>0) {
                body["tools"]=gemini?(object)new object[]{Obj("functionDeclarations",declarations)}:declarations;
                if(!gemini) body["tool_choice"]=Obj("type","auto","disable_parallel_tool_use",true);
            }
            return body;
        }
        public static Dictionary<string,object> Response(Config config,Dictionary<string,object> root) {
            if(config.Provider=="responses")return ResponsesAdapter.Response(config,root);
            if(root==null||root.ContainsKey("error"))throw new ModelResponseException("invalid_response","body","服务商返回错误或无效正文，本次工具未执行；未自动重发。",null);
            if(config.Provider!="anthropic" && config.Provider!="gemini"){var choice=Items(Get(root,"choices")).FirstOrDefault();if(choice==null||!(Get(choice,"message") is Dictionary<string,object>))throw new ModelResponseException("invalid_response","body","模型回复缺少消息正文，本次工具未执行。",null);CheckFinish(S(choice,"finish_reason"));var wireMessage=D(Get(choice,"message"));ModelToolValidation.Check(wireMessage,S(choice,"finish_reason"),"tool_calls");ProviderProfiles.Observed(config,Items(Get(wireMessage,"tool_calls")).Any());return root;}
            if(root.ContainsKey("error")) throw new Exception("服务商返回 API 错误，请检查接口类型、模型和配额。");
            bool gemini=config.Provider=="gemini"; object original;string finish="";
            IEnumerable<Dictionary<string,object>> parts;
            if(gemini) {
                var candidate=Items(Get(root,"candidates")).FirstOrDefault();
                if(candidate==null || Get(candidate,"content")==null) throw new Exception("Gemini 未返回内容，可能被服务商拦截或模型不支持此请求。");
                finish=S(candidate,"finishReason");CheckFinish(finish);original=Get(candidate,"content"); parts=Items(Get(D(original),"parts"));
            } else {finish=S(root,"stop_reason");CheckFinish(finish); original=Get(root,"content"); parts=Items(original); }
            var text=new StringBuilder(); var calls=new List<object>();
            foreach(var part in parts) {
                if(gemini) {
                    if(Get(part,"thought") is bool && (bool)part["thought"]) continue;
                    if(part.ContainsKey("text")) text.Append(S(part,"text"));
                    if(part.ContainsKey("functionCall")) {
                        var f=D(part["functionCall"]); string id=S(f,"id"); if(id.Length==0) id="call_"+Guid.NewGuid().ToString("N");
                        calls.Add(Obj("id",id,"type","function","function",Obj("name",S(f,"name"),"arguments",Json().Serialize(Get(f,"args")??new Dictionary<string,object>()))));
                    }
                } else {
                    if(S(part,"type")=="text") text.Append(S(part,"text"));
                    if(S(part,"type")=="tool_use") calls.Add(Obj("id",S(part,"id"),"type","function","function",Obj("name",S(part,"name"),"arguments",Json().Serialize(Get(part,"input")))));
                }
            }
            var message=Obj("role","assistant","content",text.ToString(),"_native",original,"_native_key",ProviderProfiles.Key(config));
            var visibleThought=VisibleReasoning.FromNative(config.Provider,root);if(visibleThought.Length>0)message["reasoning_content"]=visibleThought;
            if(calls.Count>0) message["tool_calls"]=calls;
            ModelToolValidation.Check(message,finish,gemini?"STOP":"tool_use");
            var result=Obj("choices",new object[]{Obj("message",message)});
            var usage=D(Get(root,gemini?"usageMetadata":"usage"));
            if(gemini && usage.ContainsKey("totalTokenCount")) result["usage"]=Obj("total_tokens",usage["totalTokenCount"]);
            else if(!gemini && usage.ContainsKey("input_tokens") && usage.ContainsKey("output_tokens")) {
                long total=Convert.ToInt64(usage["input_tokens"])+Convert.ToInt64(usage["output_tokens"]);
                foreach(string field in new[]{"cache_creation_input_tokens","cache_read_input_tokens"}) if(usage.ContainsKey(field)) total+=Convert.ToInt64(usage[field]);
                result["usage"]=Obj("total_tokens",total);
            }
            ProviderProfiles.Observed(config,calls.Count>0);return result;
        }
        static void CheckFinish(string reason){if(new[]{"length","max_tokens","MAX_TOKENS","content_filter","SAFETY","RECITATION","MALFORMED_FUNCTION_CALL","REFUSAL","refusal"}.Contains(reason))throw new Exception("模型输出未完整完成："+reason+"。本次响应中的工具未执行；请调整输出预算或请求范围，不要重复已完成的操作。");}
        public static Dictionary<string,object> Stream(Config config,Dictionary<string,object> root) {
            if(config.Provider!="anthropic" && config.Provider!="gemini"){foreach(var choice in Items(Get(root,"choices")))CheckFinish(S(choice,"finish_reason"));return root;}
            if(root.ContainsKey("error") || S(root,"type")=="error") throw new Exception("服务商在流式生成中返回错误。");
            string text="";
            if(config.Provider=="anthropic") {
                var delta=D(Get(root,"delta"));CheckFinish(S(delta,"stop_reason")); if(S(root,"type")=="content_block_delta" && S(delta,"type")=="text_delta") text=S(delta,"text");
            } else {
                foreach(var candidate in Items(Get(root,"candidates")).Take(1)){CheckFinish(S(candidate,"finishReason"));foreach(var part in Items(Get(D(Get(candidate,"content")),"parts"))) {
                    if(!(Get(part,"thought") is bool && (bool)part["thought"])) text+=S(part,"text");
                }}
            }
            return Obj("choices",new object[]{Obj("delta",Obj("content",text))});
        }
    }
}
