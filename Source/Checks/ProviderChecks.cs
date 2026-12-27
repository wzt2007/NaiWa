using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
namespace Naiwa {
 static class ProviderChecks {
  sealed class MockHandler:HttpMessageHandler {public string Body,RequestBody;public int Sends;protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){Sends++;RequestBody=await request.Content.ReadAsStringAsync();return new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent(Body)};}}
  static int passed,failed;
  static Dictionary<string,object> Parse(string s){return MemoryFiles.Json().Deserialize<Dictionary<string,object>>(s);}
  static void Check(bool value,string label){Console.WriteLine((value?"PASS: ":"FAIL: ")+label);if(value)passed++;else failed++;}
  static string Open(string calls,string finish){return "{\"choices\":[{\"finish_reason\":"+finish+",\"message\":{\"role\":\"assistant\",\"tool_calls\":"+calls+"}}]}";}
  static string Call(string id,string args){return "{\"id\":\""+id+"\",\"type\":\"function\",\"function\":{\"name\":\"inspect_self\",\"arguments\":"+args+"}}";}
  static void Rejected(string provider,string body,string label){try{Providers.Response(new Config{Provider=provider,Model="mock",Address="http://127.0.0.1:19999"},Parse(body));Check(false,label);}catch(ModelResponseException){Check(true,label);}catch(Exception e){Check(e.Message.Contains("模型输出未完整完成"),label+" ("+e.GetType().Name+")");}}
  static async Task Run(){
   var qwen=new Config{Provider="qwen",Model="qwen-plus",Address="https://dashscope.aliyuncs.com"};Check(qwen.Endpoint().AbsoluteUri=="https://dashscope.aliyuncs.com/compatible-mode/v1/chat/completions","Qwen host-only address resolves compatible endpoint");qwen.Address="https://workspace.cn-beijing.maas.aliyuncs.com/compatible-mode/v1";Check(qwen.Endpoint().AbsoluteUri.EndsWith("/compatible-mode/v1/chat/completions"),"Qwen workspace domain preserved");
   ProviderProfiles.Get(qwen);var profiles=(Dictionary<string,ProviderProfile>)typeof(ProviderProfiles).GetField("profiles",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).GetValue(null);
   foreach(bool thinking in new[]{false,true}){profiles[ProviderProfiles.Key(qwen)]=new ProviderProfile{Reasoning=thinking?"qwen-on":"qwen-off"};using(var request=Providers.Request(qwen,new{model="qwen-plus",max_tokens=4096,messages=new[]{new{role="user",content="test"}}},true)){var body=Parse(await request.Content.ReadAsStringAsync());Check(Equals(body["enable_thinking"],thinking)&&!body.ContainsKey("thinking"),"Qwen thinking uses its boolean field "+thinking);Check(body.ContainsKey("stream_options"),"Qwen streaming requests usage "+thinking);}}profiles.Remove(ProviderProfiles.Key(qwen));
   string call=Call("one","\"{}\"");
   foreach(string provider in new[]{"openai","deepseek","qwen"}){
    var c=new Config{Provider=provider};Check(Providers.Response(c,Parse(Open("["+call+"]","\"tool_calls\"")))!=null,provider+" valid tool");
    Rejected(provider,Open("["+call+"]","null"),provider+" missing finish rejected");
    Rejected(provider,Open("["+call+"]","\"stop\""),provider+" inconsistent finish rejected");
    Rejected(provider,Open("["+call+","+call+"]","\"tool_calls\""),provider+" duplicate IDs rejected before any dispatch");
    Rejected(provider,Open("["+call+",null]","\"tool_calls\""),provider+" malformed later call rejects entire batch");
    Rejected(provider,Open("["+Call("two","\"[]\"")+"]","\"tool_calls\""),provider+" nonobject arguments rejected");
    Rejected(provider,Open("["+Call("","\"{}\"")+"]","\"tool_calls\""),provider+" empty ID rejected");
    Rejected(provider,Open("[]","\"tool_calls\""),provider+" empty tool batch rejected");
    Rejected(provider,"{\"error\":{\"message\":\"mock\"}}",provider+" API error body rejected");
   }
   string claude="{\"stop_reason\":\"tool_use\",\"content\":[{\"type\":\"thinking\",\"thinking\":\"private\",\"signature\":\"signature\"},{\"type\":\"tool_use\",\"id\":\"one\",\"name\":\"inspect_self\",\"input\":{}}],\"usage\":{\"input_tokens\":2,\"output_tokens\":3}}";
   string gemini="{\"candidates\":[{\"finishReason\":\"STOP\",\"content\":{\"role\":\"model\",\"parts\":[{\"functionCall\":{\"name\":\"inspect_self\",\"args\":{}},\"thoughtSignature\":\"signature\"}]}}],\"usageMetadata\":{\"totalTokenCount\":5}}";
   foreach(string provider in new[]{"anthropic","gemini"}){
    var c=new Config{Provider=provider,Model="mock",Address="http://127.0.0.1:19999"};string raw=provider=="anthropic"?claude:gemini;
    var parsed=Providers.Response(c,Parse(raw));string canonical=MemoryFiles.Json().Serialize(parsed);Check(canonical.Contains("signature")&&canonical.Contains("total_tokens"),provider+" preserves native signature and usage");
    Rejected(provider,raw.Replace(provider=="anthropic"?"tool_use\",\"content":"STOP\",\"content",provider=="anthropic"?"pause_turn\",\"content":"OTHER\",\"content"),provider+" incomplete tool finish rejected");
    Rejected(provider,raw.Replace(provider=="anthropic"?"\"input\":{}":"\"args\":{}",provider=="anthropic"?"\"input\":[]":"\"args\":[]"),provider+" invalid native args rejected");
    var message=(Dictionary<string,object>)((Dictionary<string,object>)((System.Collections.IEnumerable)parsed["choices"]).Cast<object>().First())["message"];
    var tool=(Dictionary<string,object>)((System.Collections.IEnumerable)message["tool_calls"]).Cast<object>().First();string id=(string)tool["id"];
    var payload=new{model="mock",max_tokens=4096,messages=new object[]{new{role="system",content="system"},new{role="user",content="test"},message,new{role="tool",tool_call_id=id,content="done"}}};
    using(var request=Providers.Request(c,payload,false)){string text=await request.Content.ReadAsStringAsync();Check(text.Contains("signature")&&text.Contains(provider=="anthropic"?"tool_result":"functionResponse"),provider+" native signed tool roundtrip");Check(!text.Contains("_native_key"),provider+" internal metadata not sent");}
   }
   using(var response=new HttpResponseMessage()){response.Content=new StringContent(Open("["+call+",null]","\"tool_calls\""));try{await ModelToolStream.Read(new Config(),response,CancellationToken.None);Check(false,"nonstream execution entry rejects entire malformed batch");}catch{Check(true,"nonstream execution entry rejects entire malformed batch");}}
   foreach(string provider in new[]{"openai","deepseek","qwen","anthropic","gemini"}){
    var c=new Config{Provider=provider,Model="mock",Address="http://127.0.0.1:19999"};var handler=new MockHandler{Body=provider=="anthropic"?claude:provider=="gemini"?gemini:Open("["+call+"]","\"tool_calls\"")};
    var payload=new{model="mock",max_tokens=4096,messages=new[]{new{role="user",content="inspect"}},tools=new[]{new{type="function",function=new{name="inspect_self",description="inspect",parameters=new{type="object",properties=new{}}}}}};
    using(var client=new HttpClient(handler))using(var request=Providers.Request(c,payload,false))using(var response=await ModelResponse.Send(client,request,CancellationToken.None)){
     var result=await ModelToolStream.Read(c,response,CancellationToken.None);Check(MemoryFiles.Json().Serialize(result).Contains("inspect_self")&&handler.Sends==1,provider+" mocked transport parses tool without replay");Check(handler.RequestBody.Contains(provider=="anthropic"?"input_schema":provider=="gemini"?"functionDeclarations":"parameters"),provider+" request emits protocol tool schema");
    }
   }
  }
  static int Main(string[] args){try{Directory.CreateDirectory(args[0]);typeof(PetData).GetField("Root").SetValue(null,args[0]);typeof(Diagnostics).GetField("Folder").SetValue(null,Path.Combine(args[0],"Logs"));Run().GetAwaiter().GetResult();Console.WriteLine("TOTAL PASS: "+passed+"; FAIL: "+failed);return failed==0?0:1;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
 }
}
