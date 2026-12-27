using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Http;
using System.Net.Http.Headers;
namespace Naiwa {
 static class StabilityChecks {
  static int count; static string root;
  static void Check(bool value,string name){if(!value)throw new Exception("FAIL: "+name);Console.WriteLine("PASS: "+name);count++;}
  static Dictionary<string,object> Args(params object[] pairs){var a=new Dictionary<string,object>();for(int i=0;i<pairs.Length;i+=2)a[(string)pairs[i]]=pairs[i+1];return a;}
  static Dictionary<string,object> Parse(string s){return MemoryFiles.Json().Deserialize<Dictionary<string,object>>(s);}
  static async Task<Dictionary<string,object>> Cmd(params object[] pairs){return Parse(await CommandSessions.Call(null,"isolated-check",true,Args(pairs),CancellationToken.None));}
  static async Task<Dictionary<string,object>> End(string id){for(int i=0;i<40;i++){var r=await Cmd("action","wait","session_id",id,"wait_ms",500);if(WebJson.S(r,"state")!="running"&&WebJson.S(r,"state")!="starting")return r;}throw new Exception("Session failed to finish");}
  static async Task Ready(string id,string expected){for(int i=0;i<100;i++){var r=await Cmd("action","read","session_id",id);string state=WebJson.S(r,"state");if(state=="running"&&WebJson.S(r,"text")==expected)return;if(state!="starting"&&state!="running")throw new Exception("Session stopped before ready: "+state);await Task.Delay(100);}throw new Exception("Session readiness deadline exceeded");}
  static int Main(string[] args){try{root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);typeof(PetData).GetField("Root").SetValue(null,root);typeof(Diagnostics).GetField("Folder").SetValue(null,Path.Combine(root,"Logs"));ToolApproval.AllOperations=true;Run().GetAwaiter().GetResult();Console.WriteLine("TOTAL PASS: "+count);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
  sealed class MoodReply:HttpMessageHandler {
   public int Calls;public bool SawRepair;public string LastBody;
   protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){
    Calls++;LastBody=await request.Content.ReadAsStringAsync();SawRepair|=LastBody.Contains(OperationRun.RepairInstruction);
    object message=Calls==1?(object)new{role="assistant",content="",tool_calls=new[]{new{id="fixture_mood",type="function",function=new{name="manage_pet",arguments="{\"action\":\"set_mood\",\"mood\":\"happy\"}"}}}}:new{role="assistant",content="回答原问题：这是测试正文。"};
    return new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent(MemoryFiles.Json().Serialize(new{choices=new[]{new{message=message,finish_reason=Calls==1?"tool_calls":"stop"}}}),Encoding.UTF8,"application/json")};
   }
  }
  static async Task MoodConversation(bool available){
   var cfg=new Config{Provider="openai",Model="fixture",Address="http://localhost:19999"};cfg.SetKey("isolated-fixture-key");
   var agent=new AgentTools(null,()=>null,()=>cfg);agent.Upgrade.Interactive=true;agent.ChatMcp=()=>false;int actions=0;
   if(available)agent.PetManage=(a,t)=>{actions++;return "状态已更新";};
   var reply=new MoodReply();var final=new StringBuilder();OperationOutcome outcome=null;
   using(var client=new HttpClient(reply))await ComputerAPI.Run(cfg,new List<Message>{new Message("user","请回答原问题")},s=>{},null,CancellationToken.None,agent:agent,outcome:o=>outcome=o,operationScope:"fixture-mood-"+available,finalOutput:s=>final.Append(s),suppliedClient:client);
   if(available){Check(reply.Calls==2&&actions==1&&!reply.SawRepair,"real chat loop completes mood with no extra model repair or replay");Check(final.ToString()=="回答原问题：这是测试正文。\n"&&outcome.State=="returned","real chat loop delivers final answer without false operation warning");}
   else{Check(reply.Calls==3&&actions==0&&reply.SawRepair,"missing pet host fails explicitly with one bounded repair");Check(final.ToString().Contains("[操作状态]")&&outcome.State=="needs_review","missing host never reports successful completion");}
  }
  static async Task Run(){
   await MoodConversation(true);await MoodConversation(false);
   using(ToolApproval.ForTask(true))using(new ChatRunScope("command-owner","Owner fixture",false,null)){
    var worker=await Cmd("action","start","command","[Console]::Out.Write('lease-ready');Start-Sleep -Seconds 20","reason","isolated resource lease","working_directory",root);string workerId=WebJson.S(worker,"session_id");await Ready(workerId,"lease-ready");string blocker="";var blocked=ChatExecutionCoordinator.Acquire("other-chat","Other",new ChatResourceRequest{Key="file:fixture",Write=true},CancellationToken.None,x=>blocker=x);Check(!blocked.IsCompleted&&blocker.Contains("Owner fixture"),"background worker holds resource after start returns");await Cmd("action","cancel","session_id",workerId);await End(workerId);if(await Task.WhenAny(blocked,Task.Delay(5000))!=blocked)throw new Exception("resource not released after cancel");using(await blocked)Check(true,"cancelled worker releases resource for other chat");
   }
   string path=Path.Combine(root,"sample.txt");File.WriteAllText(path,"alpha\r\n中文😀\r\nomega",new UTF8Encoding(true));var before=File.ReadAllBytes(path);string hash=TextFiles.Hash(before);
   var page=Parse(await ReliableFiles.Read(null,Args("path",path,"action","read","line",2,"limit",4),CancellationToken.None,""));Check(WebJson.S(page,"text")=="中文😀","UTF8 BOM and line offset");
   bool rejected=false;try{TextFiles.Commit(path,"replace_text","bad","alpha","wrong",CancellationToken.None);}catch{rejected=true;}Check(rejected&&TextFiles.Hash(File.ReadAllBytes(path))==hash,"stale hash cannot overwrite");
   TextFiles.Commit(path,"replace_text","beta","alpha",hash,CancellationToken.None);Check(File.ReadAllText(path)=="beta\r\n中文😀\r\nomega","exact replacement preserves CRLF");Check(File.ReadAllBytes(path)[0]==239,"preserve BOM");
   rejected=false;try{TextFiles.Apply("aaa","replace_text","X","aa");}catch{rejected=true;}Check(rejected,"overlapping duplicate fragment rejected");
   var s=await Cmd("action","start","command","[Console]::Out.Write('hello'); [Console]::Error.Write('warning')","reason","isolated check","working_directory",root);string id=WebJson.S(s,"session_id");var done=await End(id);Check(WebJson.S(done,"state")=="completed"&&WebJson.S(done,"text")=="hello","session stdout completes");var err=await Cmd("action","read","session_id",id,"channel","stderr");Check(WebJson.S(err,"text")=="warning","stderr independent");
   s=await Cmd("action","start","command","[Console]::Out.Write('ready');$v=[Console]::ReadLine();[Console]::Out.Write('got:'+ $v)","reason","input check","working_directory",root);id=WebJson.S(s,"session_id");await Ready(id,"ready");await Cmd("action","input","session_id",id,"text","test\n");done=await End(id);Check(WebJson.S(done,"text")=="readygot:test","stdin delivered and flushed");
   s=await Cmd("action","start","command","Start-Sleep -Seconds 20","timeout_seconds",1,"reason","timeout check","working_directory",root);done=await End(WebJson.S(s,"session_id"));Check(WebJson.S(done,"state")=="timed_out","timeout classified");
   s=await Cmd("action","start","command","Start-Sleep -Seconds 20","reason","cancel check","working_directory",root);id=WebJson.S(s,"session_id");await Cmd("action","cancel","session_id",id);done=await End(id);Check(WebJson.S(done,"state")=="cancelled","cancel classified");
   for(int attempt=0;attempt<6;attempt++){var race=await Cmd("action","start","command","Start-Sleep -Seconds 20","reason","startup cancellation race","working_directory",root);string raceId=WebJson.S(race,"session_id");await Cmd("action","cancel","session_id",raceId);var raced=await End(raceId);Check(WebJson.S(raced,"state")=="cancelled","startup cancellation remains cancelled "+attempt);}
   rejected=false;try{await CommandSessions.Call(null,"other-scope",true,Args("action","read","session_id",id),CancellationToken.None);}catch{rejected=true;}Check(rejected,"cross scope denied");
   s=await Cmd("action","start","command","[Console]::Out.Write('早期输出');Start-Sleep -Seconds 2;[Console]::Out.Write('结束')","reason","stream check","working_directory",root);id=WebJson.S(s,"session_id");await Ready(id,"早期输出");var live=await Cmd("action","read","session_id",id);Check(WebJson.S(live,"state")=="running"&&WebJson.S(live,"text")=="早期输出","incremental unicode output before exit");await End(id);
   s=await Cmd("action","start","command","[Console]::Out.Write(('X'*150000))","reason","output cap check","working_directory",root);id=WebJson.S(s,"session_id");done=await End(id);Check(Convert.ToInt32(done["retained_characters"])==128000&&Convert.ToInt32(done["observed_characters"])==150000&&Convert.ToBoolean(done["output_truncated"]),"large output drains and reports truncation");
   var tail=await Cmd("action","read","session_id",id,"offset",127000);Check(WebJson.S(tail,"text").Length==1000&&!Convert.ToBoolean(tail["has_more"]),"output last page exact");
   s=await Cmd("action","start","command","exit 7","reason","exit check","working_directory",root);done=await End(WebJson.S(s,"session_id"));Check(WebJson.S(done,"state")=="failed"&&Convert.ToInt32(done["exit_code"])==7,"nonzero exit is failure");
   using(var response=new HttpResponseMessage()){response.Content=new ByteArrayContent(new byte[]{0xe4,0xb8});rejected=false;try{await ModelResponse.Read(response,CancellationToken.None);}catch(ModelResponseException){rejected=true;}Check(rejected,"truncated UTF8 response rejected");}
   using(var response=new HttpResponseMessage()){response.Content=new StringContent(" ");rejected=false;try{await ModelResponse.Read(response,CancellationToken.None);}catch(ModelResponseException e){rejected=e.Code=="empty_response";}Check(rejected,"empty response rejected");}
   string stream="data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_1\",\"type\":\"function\",\"function\":{\"name\":\"read_local_file\",\"arguments\":\"{}\"}}]},\"finish_reason\":\"tool_calls\"}]}\n\ndata: [DONE]\n\n";
   using(var response=new HttpResponseMessage()){response.Content=new StringContent(stream);response.Content.Headers.ContentType=new MediaTypeHeaderValue("text/event-stream");var parsed=await ModelToolStream.Read(new Config(),response,CancellationToken.None);Check(parsed.ContainsKey("choices"),"complete SSE tool response accepted");}
   using(var response=new HttpResponseMessage()){response.Content=new StringContent(stream.Replace("data: [DONE]\n\n",""));response.Content.Headers.ContentType=new MediaTypeHeaderValue("text/event-stream");rejected=false;try{await ModelToolStream.Read(new Config(),response,CancellationToken.None);}catch(ModelResponseException e){rejected=e.Code=="incomplete_stream";}Check(rejected,"missing DONE cannot execute tools");}
   using(var run=new OperationRun("test","check",null)) {
    var op=Args("action","start","command","echo test");run.Begin("command_session",op);run.Record("command_session",op,"session result",false,true);Check(run.Before("command_session",op)!=null,"same command is not replayed");
    rejected=false;try{run.Control(Args("action","checkpoint","receipt_id","r1","evidence_ids",new[]{"r1"},"evidence","self"));}catch{rejected=true;}Check(rejected,"self evidence rejected");
    run.Begin("read_local_file",Args("action","stat"));run.Record("read_local_file",Args("action","stat"),"observed",false,true);run.Control(Args("action","checkpoint","receipt_id","r1","evidence_ids",new[]{"r2"},"evidence","observed state"));Check(!run.NeedsReview,"later read evidence accepts checkpoint");
    var saved=Parse(run.Control(Args("action","result","receipt_id","r1")));Check(WebJson.S(saved,"text")=="session result","receipt body persisted");
   }
   using(var moodRun=new OperationRun("chat response","mood-check",null)) {
    var mood=Args("action","set_mood","mood","happy","reason","conversation context");moodRun.Begin("manage_pet",mood);string receipt=moodRun.Record("manage_pet",mood,"状态已更新",false,true);
    Check(receipt.Contains("action_complete=True")&&receipt.Contains("review_required=False"),"successful local mood update is terminal and has no review warning");
    var moodSnapshot=Parse(moodRun.Snapshot());Check(!moodRun.NeedsReview&&!moodRun.Repair()&&((System.Collections.ICollection)moodSnapshot["pending"]).Count==0,"completed mood update does not trigger operation repair");
    moodRun.Finish("returned");Check(WebJson.S(Parse(moodRun.Snapshot()),"state")=="returned","mood-only chat ends normally");
   }
   using(var moodFailure=new OperationRun("chat response","mood-failure-check",null)) {
    var mood=Args("action","set_mood","mood","happy","reason","conversation context");moodFailure.Begin("manage_pet",mood);moodFailure.Record("manage_pet",mood,"状态更新失败",true,true);
    Check(moodFailure.NeedsReview,"failed mood update remains visible for recovery");
   }
   using(var denied=new OperationRun("denied mood","denied-mood",null)) {
    var a=Args("action","set_mood","mood","happy");denied.Record("manage_pet",a,"not executed",true,false);
    var row=(Dictionary<string,object>)((System.Collections.IList)Parse(denied.Snapshot())["receipts"])[0];
    Check(!Convert.ToBoolean(row["ActionComplete"])&&!Convert.ToBoolean(row["modelVerified"])&&WebJson.S(row,"VerificationSource")=="none","denied action cannot acquire completion proof");
   }
   using(var mixed=new OperationRun("mixed task","mixed-mood",null)) {
    mixed.Record("manage_pet",Args("action","set_mood"),"updated",false,true);
    var row=(Dictionary<string,object>)((System.Collections.IList)Parse(mixed.Snapshot())["receipts"])[0];
    Check(Convert.ToBoolean(row["verified"])&&!Convert.ToBoolean(row["modelVerified"])&&WebJson.S(row,"VerificationSource")=="host_return","host completion is distinct from model verification");
    mixed.Record("command_session",Args("action","start","command","fixture"),"running",false,true);
    Check(mixed.NeedsReview&&mixed.Repair()&&!mixed.Repair(),"mood does not hide real pending work; repair is bounded");
    mixed.Record("read_local_file",Args("action","stat"),"observed",false,true);
    mixed.Control(Args("action","checkpoint","receipt_id","r2","evidence_ids",new[]{"r3"},"evidence","compared actual state"));
    row=(Dictionary<string,object>)((System.Collections.IList)Parse(mixed.Snapshot())["receipts"])[1];
    Check(!mixed.NeedsReview&&Convert.ToBoolean(row["modelVerified"])&&WebJson.S(row,"VerificationSource")=="model_observation","checkpoint keeps model observation provenance");
   }
   using(var interrupted=new OperationRun("mood interruption","interrupted-mood",null)) {
    interrupted.Begin("manage_pet",Args("action","set_mood"));interrupted.Finish("interrupted");
    Check(interrupted.NeedsReview&&WebJson.S(Parse(interrupted.Snapshot()),"state")=="interrupted","interrupted mood cannot become completed");
   }
   using(var queuedAction=new OperationRun("file task","queued-action-check",null)) {
    var action=Args("action","pack_files","paths",new[]{Path.Combine(root,"item.txt")});queuedAction.Begin("manage_pet",action);queuedAction.Record("manage_pet",action,"已排队，等待用户确认",false,true);
    Check(queuedAction.NeedsReview,"queued file interaction still requires outcome review");
   }
  }
 }
}
