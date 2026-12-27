using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
namespace Naiwa {
    public sealed class ModelConnectionOptions {
        public string Kind="",Id="",Name="",Auth="auto",HeaderName="X-API-Key",HeaderPrefix="",EncryptedHeaders="",HeadersOrigin="";
        public bool AllowLanHttp=false,BypassProxy=false;
        public int HeaderSeconds=180,IdleSeconds=300,TotalSeconds=600;
    }
    public sealed class ModelConnectionPreset {
        public string Address="",Provider="openai",Model="";
        public ModelConnectionOptions Options=new ModelConnectionOptions();
        public override string ToString(){return Options.Name;}
    }
    static class ModelConnections {
        public static T Clone<T>(T value){return MemoryFiles.Json().Deserialize<T>(MemoryFiles.Json().Serialize(value));}
        public static ModelConnectionOptions Options(Config c){return c.Connection??new ModelConnectionOptions();}
        public static string Origin(Config c){return c.Provider+"|"+c.BaseAddress;}
        public static bool PrivateAddress(Uri uri){IPAddress ip;if(!IPAddress.TryParse(uri.DnsSafeHost.Trim('[',']'),out ip))return false;byte[] b=ip.GetAddressBytes();if(b.Length==4)return b[0]==10||(b[0]==172&&b[1]>=16&&b[1]<=31)||(b[0]==192&&b[1]==168);return b.Length==16&&(b[0]&254)==252;}
        public static Uri Endpoint(Config c,bool listModels=false){
            Uri uri;string root=c.BaseAddress;
            if(root.Length>2048||!Uri.TryCreate(root,UriKind.Absolute,out uri)||uri.UserInfo.Length>0||uri.Query.Length>0||uri.Fragment.Length>0)throw new Exception("API 地址无效：请填写完整 HTTP/HTTPS 地址，不能含密钥、查询参数或 # 片段。");
            if(uri.Scheme!="https"&&!(uri.Scheme=="http"&&(uri.IsLoopback||(Options(c).AllowLanHttp&&PrivateAddress(uri)))))throw new Exception("远程服务必须使用 HTTPS；本机允许 HTTP。局域网 HTTP 需填写私有 IP 并明确勾选允许。");
            if(!new[]{"openai","responses","anthropic","gemini","deepseek","qwen"}.Contains(c.Provider))throw new Exception("尚不支持此接口协议，请选择已实现的协议。");
            string expected=c.Provider=="responses"?"/responses":c.Provider=="anthropic"?"/messages":"/chat/completions";
            if(c.Provider=="gemini"){
                int modelAt=root.IndexOf("/models/",StringComparison.Ordinal);if(modelAt>=0){if(!root.EndsWith(":generateContent",StringComparison.Ordinal))throw new Exception("Gemini完整端点必须以 :generateContent 结尾。");string configured=root.Substring(modelAt+8,root.Length-modelAt-8-16);if(!String.Equals(Uri.UnescapeDataString(configured),(c.Model??"").Replace("models/",""),StringComparison.Ordinal)&&!listModels)throw new Exception("完整 Gemini 地址中的模型与模型 ID 不一致。");return new Uri(listModels?root.Substring(0,modelAt)+"/models":root);}
                if(uri.AbsolutePath=="/")root+="/v1beta";
                if(listModels)return new Uri(root+"/models");string model=(c.Model??"").Trim();if(model.StartsWith("models/"))model=model.Substring(7);if(model.Length==0)throw new Exception("请填写模型 ID。");return new Uri(root+"/models/"+Uri.EscapeDataString(model)+":generateContent");
            }
            foreach(string suffix in new[]{"/chat/completions","/responses","/messages"})if(root.EndsWith(suffix,StringComparison.Ordinal)){if(suffix!=expected)throw new Exception("接口类型与完整端点不一致，请选择匹配的协议或填写服务基础地址。");return new Uri(listModels?root.Substring(0,root.Length-suffix.Length)+"/models":root);}
            if(uri.AbsolutePath=="/"&&c.Provider!="deepseek")root+=c.Provider=="qwen"?"/compatible-mode/v1":"/v1";
            return new Uri(root+(listModels?"/models":expected));
        }
        public static void Validate(Config c,bool model=true){
            Endpoint(c,!model);var o=Options(c);
            if(model&&(String.IsNullOrWhiteSpace(c.Model)||c.Model.Length>256||c.Model.Any(Char.IsControl)))throw new Exception("请填写有效的模型 ID（不超过256字）。");
            if(!new[]{"auto","none","bearer","header"}.Contains(o.Auth))throw new Exception("认证方式无效。");
            if(o.HeaderSeconds<5||o.HeaderSeconds>1800||o.IdleSeconds<5||o.IdleSeconds>1800||o.TotalSeconds<Math.Max(o.HeaderSeconds,o.IdleSeconds)||o.TotalSeconds>3600)throw new Exception("响应头及空闲等待须为5至1800秒；总时限不能小于前两项且最多3600秒。");
            if(o.Auth=="header"&&(!HeaderToken(o.HeaderName)||Reserved(o.HeaderName)&&!new[]{"authorization","x-api-key","x-goog-api-key"}.Contains(o.HeaderName.ToLowerInvariant())))throw new Exception("认证请求头名称无效或属于受保护的传输字段。");
            if((o.HeaderPrefix??"").Any(Char.IsControl)||(o.HeaderPrefix??"").Length>100)throw new Exception("认证前缀无效。");
            if((o.Name??"").Length>80||c.ConnectionPresets!=null&&c.ConnectionPresets.Count>50)throw new Exception("连接名称最多80字，最多保存50个连接。");
        }
        public static bool Ready(Config c){try{Validate(c);return Options(c).Auth=="none"||(Options(c).Auth=="auto"&&c.Endpoint().IsLoopback)||!String.IsNullOrWhiteSpace(c.Key());}catch{return false;}}
        public static void EnsureReady(Config c){Validate(c);if(Options(c).Auth!="none"&&!(Options(c).Auth=="auto"&&c.Endpoint().IsLoopback)&&String.IsNullOrWhiteSpace(c.Key()))throw new Exception("请填写此连接的密钥；如果服务无需认证，请在模型与连接中明确选择“无需认证”。");}
        static bool HeaderToken(string name){return Regex.IsMatch(name??"",@"^[!#$%&'*+.^_`|~0-9A-Za-z-]{1,80}$");}
        static bool Reserved(string name){return new[]{"host","content-length","content-type","transfer-encoding","connection","proxy-authorization","authorization","x-api-key","x-goog-api-key","anthropic-version","accept","accept-encoding","cookie"}.Contains((name??"").ToLowerInvariant());}
        public static Dictionary<string,string> ParseHeaders(string text){var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);if((text??"").Length>16000)throw new Exception("附加请求头过长。");foreach(string line in (text??"").Split('\n')){if(String.IsNullOrWhiteSpace(line))continue;int at=line.IndexOf(':');if(at<=0)throw new Exception("附加请求头须每行填写 名称: 值。");string name=line.Substring(0,at).Trim(),value=line.Substring(at+1).Trim();if(!HeaderToken(name)||Reserved(name)||value.Any(Char.IsControl)||value.Length==0||result.ContainsKey(name))throw new Exception("附加请求头包含无效、重复或受保护字段。认证请使用上方认证设置。");result.Add(name,value);}if(result.Count>24)throw new Exception("附加请求头最多24项。");return result;}
        public static void SetHeaders(Config c,string text){var headers=ParseHeaders(text);c.Connection.EncryptedHeaders=headers.Count==0?"":Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(MemoryFiles.Json().Serialize(headers)),null,DataProtectionScope.CurrentUser));c.Connection.HeadersOrigin=Origin(c);}
        static Dictionary<string,string> Headers(Config c){var o=Options(c);if(String.IsNullOrEmpty(o.EncryptedHeaders)||o.HeadersOrigin!=Origin(c))return new Dictionary<string,string>();try{return MemoryFiles.Json().Deserialize<Dictionary<string,string>>(Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(o.EncryptedHeaders),null,DataProtectionScope.CurrentUser)));}catch{throw new Exception("附加请求头无法解密，请在当前Windows账户重新填写。");}}
        public static void Apply(HttpRequestMessage request,Config c){
            Validate(c,false);var o=Options(c);string key=o.Auth=="none"?"":c.Key();if(key.Any(Char.IsControl))throw new Exception("密钥包含非法换行或控制字符。");
            if(c.Provider=="anthropic")request.Headers.Add("anthropic-version","2023-06-01");
            if(key.Length>0){string name=o.Auth=="header"?o.HeaderName:o.Auth=="bearer"?"Authorization":c.Provider=="anthropic"?"x-api-key":c.Provider=="gemini"?"x-goog-api-key":"Authorization";string prefix=o.Auth=="header"?o.HeaderPrefix:name=="Authorization"?"Bearer ":"";request.Headers.Add(name,prefix+key);}
            foreach(var h in Headers(c))request.Headers.Add(h.Key,h.Value);
            request.Properties["naiwa.connection"]=Clone(o);
        }
        public static HttpClientHandler Handler(Config c){return new HttpClientHandler{AllowAutoRedirect=false,UseProxy=!(Endpoint(c,true).IsLoopback||Options(c).BypassProxy)};}
        public static void Remember(Config c){Validate(c);if(c.ConnectionPresets==null)c.ConnectionPresets=new List<ModelConnectionPreset>();if(String.IsNullOrEmpty(c.Connection.Id)){string key=c.Key();c.Connection.Id=Guid.NewGuid().ToString("N");if(key.Length>0)c.SetKey(key);}if(String.IsNullOrWhiteSpace(c.Connection.Name))c.Connection.Name="连接 "+(c.ConnectionPresets.Count+1);var preset=new ModelConnectionPreset{Address=c.Address,Provider=c.Provider,Model=c.Model,Options=Clone(c.Connection)};int index=c.ConnectionPresets.FindIndex(p=>p.Options.Id==c.Connection.Id);if(index<0){if(c.ConnectionPresets.Count>=50)throw new Exception("最多保存50个连接。");c.ConnectionPresets.Add(preset);}else c.ConnectionPresets[index]=preset;}
        public static void Select(Config c,ModelConnectionPreset p){c.Address=p.Address;c.Provider=p.Provider;c.Model=p.Model;c.Connection=Clone(p.Options);}
        static readonly object gate=new object();static readonly Dictionary<string,string> evidence=new Dictionary<string,string>();
        static string EvidenceKey(Config c){return WebJson.Hash(MemoryFiles.Json().Serialize(ProviderProfiles.Get(c))+"|"+ProviderProfiles.Key(c)+"|"+Options(c).Auth+"|"+(Options(c).Auth=="none"?"":c.Key())+"|"+Options(c).EncryptedHeaders+"|"+Options(c).HeaderName+"|"+Options(c).HeaderPrefix);}
        static string Evidence(Config c,string mode){lock(gate){string value;return evidence.TryGetValue(EvidenceKey(c)+":"+mode,out value)?value:"未验证";}}
        public static object Status(Config c){return new{serviceCategory=Options(c).Kind,serviceSpecificSettings=true,protocolSelection="Chat Completions default; Responses/Messages/GenerateContent opt-in; existing legacy connection retained",switchTiming="api.connection.switch records service, saved-profile, and advanced-panel UI milliseconds; no network call on selection",savedConnections=c.ConnectionPresets==null?0:c.ConnectionPresets.Count,local=c.Endpoint().IsLoopback,authentication=Options(c).Auth,headerSeconds=Options(c).HeaderSeconds,idleSeconds=Options(c).IdleSeconds,totalSeconds=Options(c).TotalSeconds,textProbe=Evidence(c,"text"),streamProbe=Evidence(c,"stream"),toolsProbe=Evidence(c,"tools"),evidenceScope="current process / exact model and credential",images="未通过连接检测验证",embeddings="独立配置，不由聊天连通推断",responsesStreaming=false,automaticFailover=false,automaticReplay=false};}
        public static async Task<List<string>> Models(Config c,CancellationToken token,HttpMessageHandler supplied=null){
            Validate(c,false);
            using(var handler=supplied??Handler(c))using(var client=new HttpClient(handler))using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)){
                client.Timeout=Timeout.InfiniteTimeSpan;timeout.CancelAfter(TimeSpan.FromSeconds(30));
                try{using(var request=new HttpRequestMessage(HttpMethod.Get,Endpoint(c,true))){Apply(request,c);using(var response=await ModelResponse.Send(client,request,timeout.Token)){
                    if(!response.IsSuccessStatusCode)throw await ModelResponse.HttpError(response,request,"models",timeout.Token);
                    var root=WebJson.Parse(await ModelResponse.Read(response,timeout.Token));if(root==null||root.ContainsKey("error"))throw new Exception("模型列表接口返回错误；可根据服务文档手填模型ID。");
                    var list=new List<string>();foreach(var item in WebJson.List(WebJson.G(root,c.Provider=="gemini"?"models":"data"))){string id=WebJson.S(item,c.Provider=="gemini"?"name":"id");if(id.StartsWith("models/"))id=id.Substring(7);if(id.Length>0&&id.Length<=256&&!id.Any(Char.IsControl))list.Add(id);if(list.Count>=500)break;}
                    Diagnostics.Write("api.connection.models","protocol="+c.Provider+" count="+list.Count);return list.Distinct().OrderBy(x=>x).ToList();
                }}}catch(OperationCanceledException e){if(token.IsCancellationRequested)throw;throw new ModelResponseException("models_timeout","models","读取模型列表超过30秒，已停止；可手填模型ID后单独测试。",e);}
            }
        }
        public static bool NativeSearchAllowed(Config c){string declared=ProviderProfiles.Get(c).NativeSearch;if(declared=="yes")return true;if(declared=="no")return false;string host=c.Endpoint().DnsSafeHost.ToLowerInvariant();return (c.Provider=="openai"||c.Provider=="responses")&&host=="api.openai.com"||c.Provider=="anthropic"&&host=="api.anthropic.com"||c.Provider=="gemini"&&host=="generativelanguage.googleapis.com"||c.Provider=="deepseek"&&host=="api.deepseek.com";}
        public static void EnsureNativeSearch(Config c){if(!NativeSearchAllowed(c))throw new Exception("当前连接未确认支持服务商原生联网搜索，未发送搜索或关键词生成请求。请关闭本次会话的联网搜索；仍可使用已连接的MCP搜索工具或直接读取网址。服务确实支持时，可在“接口能力”中按文档确认原生搜索。聊天连通不代表搜索可用。");}
        public static string Summary(Config c){return "文字："+Evidence(c,"text")+"\r\n流式："+(c.Provider=="responses"?"当前协议使用完整响应":Evidence(c,"stream"))+"\r\n工具调用："+Evidence(c,"tools")+"\r\n图片、向量和搜索能力需另行配置或验证。检测只对当前地址、模型和认证配置有效；重启后显示未验证。";}
        public static async Task<string> Probe(Config c,string mode,CancellationToken token,HttpMessageHandler supplied=null){
            string key=EvidenceKey(c)+":"+mode;lock(gate)evidence[key]="检测中";
            try{return await ProbeCore(c,mode,token,supplied);}catch(OperationCanceledException){lock(gate)evidence[key]="已取消，未验证";throw;}catch{lock(gate)evidence[key]="最近检测未通过";throw;}
        }
        static async Task<string> ProbeCore(Config c,string mode,CancellationToken token,HttpMessageHandler supplied){
            EnsureReady(c);if(!new[]{"text","stream","tools"}.Contains(mode))throw new Exception("检测类型无效。");if(mode=="stream"&&c.Provider=="responses")throw new Exception("Responses 当前使用完整响应模式，未启用流式；请使用文字或工具检测。");var p=ProviderProfiles.Get(c);if(mode=="tools"&&!p.Tools||mode=="stream"&&!p.Streaming)throw new Exception("请先在接口能力中启用要检测的能力。");
            var sample=new Config{Address=c.Address,Provider=c.Provider,Model=c.Model,Keys=new Dictionary<string,string>(c.Keys),Connection=Clone(Options(c)),Memory=Clone(c.Memory)};sample.MemoryContext="";sample.ContextNotice=null;sample.RequestArchive=null;sample.ContextPieces.Clear();sample.RequestOutputLimit=128;
            var body=new Dictionary<string,object>{{"model",c.Model},{"messages",new object[]{new{role="user",content=mode=="tools"?"Call connection_probe with value pong exactly once. Do not write any other text.":"Reply exactly OK."}}}};
            if(mode=="tools")body["tools"]=new object[]{new{type="function",function=new{name="connection_probe",description="Return a fixed test value; no real action is executed.",parameters=new{type="object",properties=new{value=new{type="string",@enum=new[]{"pong"}}},required=new[]{"value"},additionalProperties=false}}}};
            using(var handler=supplied??Handler(sample))using(var client=new HttpClient(handler)){client.Timeout=Timeout.InfiniteTimeSpan;string answer="";bool streamed=false;
                if(mode=="stream"){var sb=new StringBuilder();await API.Run(sample,new List<Message>{new Message("user","Reply exactly OK.")},s=>sb.Append(s),token,null,client,value=>streamed=value);answer=sb.ToString();if(!streamed)throw new Exception("收到完整文字回复，但服务没有返回 SSE 数据流；流式能力仍未验证。");}
                else using(var request=Providers.Request(sample,body,false))using(var response=await ModelResponse.Send(client,request,token)){if(!response.IsSuccessStatusCode)throw await ModelResponse.HttpError(response,request,"connection-probe",token);var result=await ModelToolStream.Read(sample,response,token);var choice=WebJson.List(WebJson.G(result,"choices")).FirstOrDefault();var message=WebJson.G(choice,"message");answer=WebJson.S(message,"content");if(mode=="tools"){var calls=WebJson.List(WebJson.G(message,"tool_calls")).ToList();if(calls.Count!=1||WebJson.S(WebJson.G(calls[0],"function"),"name")!="connection_probe"||WebJson.S(WebJson.Parse(WebJson.S(WebJson.G(calls[0],"function"),"arguments")),"value")!="pong")throw new Exception("请求已返回，但没有生成有效的固定测试工具调用；工具能力未验证，任何真实工具均未执行。");answer="工具格式正确（未执行任何真实工具）";}}
                if(mode!="tools"&&answer.Trim()!="OK")throw new Exception("接口有响应，但未按固定检测要求返回 OK。可能是输出预算不足或响应不兼容；未标记通过，未自动重试。");
                lock(gate)evidence[EvidenceKey(c)+":"+mode]="通过 · "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");Diagnostics.Write("api.connection.probe","protocol="+c.Provider+" mode="+mode+" result=passed realToolsExecuted=false");return mode=="tools"?answer:"文字检测通过"+(streamed?"，SSE 流式完整结束":"")+"。其余能力仍需分别验证。";
            }
        }
    }
}
