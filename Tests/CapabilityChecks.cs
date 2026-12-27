using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
namespace Naiwa {
    static class CapabilityChecks {
        static int checks;
        static void Check(bool value,string label){if(!value)throw new Exception("FAIL: "+label);checks++;Console.WriteLine("PASS: "+label);}
        static Dictionary<string,object> Args(params object[] pairs){var d=new Dictionary<string,object>();for(int i=0;i<pairs.Length;i+=2)d[(string)pairs[i]]=pairs[i+1];return d;}
        static void Reject(Action action,string label){bool rejected=false;try{action();}catch{rejected=true;}Check(rejected,label);}
        [STAThread] static int Main(string[] args){try{Run(args[0]).GetAwaiter().GetResult();Console.WriteLine("TOTAL PASS: "+checks);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
        static async Task Run(string root) {
            Diagnostics.Begin("本地隔离能力检查");Directory.CreateDirectory(root);var options=new MemoryOptions{Folder=Path.Combine(root,"Memory"),User="test",Project="isolated"};
            var session=new MemorySession(options);var store=session.Store;
            var manual=new MemoryItem{Text="manual-core",Subject="用户",Key="manual",Source="manual",Expires=DateTime.UtcNow.AddDays(-1)};
            var expired=new MemoryItem{Text="obsolete-test",Key="expired",Source="AI",Expires=DateTime.UtcNow.AddDays(-1)};
            var locked=new MemoryItem{Text="locked-core",Key="locked",Source="AI",Locked=true,Expires=DateTime.UtcNow.AddDays(-1)};
            store.Data.Items.AddRange(new[]{manual,expired,locked});store.Save();
            var config=new Config{Memory=options,Model="mock-only",Online=new OnlineOptions()};var tools=new AgentTools(null,()=>session,()=>config);
            var json=new JavaScriptSerializer{MaxJsonLength=16000000};string definitions=json.Serialize(tools.Definitions(false));
            Check(definitions.Contains("write_text_file")&&definitions.Contains("manage_daily_task")&&definitions.Contains("manage_memory")&&definitions.Contains("exploration_report"),"model receives four new tool schemas");
            Check(!definitions.Contains("computer_plan")&&json.Serialize(tools.Definitions(true)).Contains("computer_plan"),"computer plan gated by actual computer permission");
            Check(tools.Context(false).Contains(AgentTools.Build)&&tools.Context(false).Contains("manage_daily_task"),"live capability prompt has current build and task tools");
            Check(TextFiles.Apply("one old two","replace_text","new","old")=="one new two","exact fragment replacement");
            Reject(()=>TextFiles.Apply("old old","replace_text","new","old"),"ambiguous replacement rejected");
            Reject(()=>TextFiles.Apply("abc","replace_text","new","missing"),"missing replacement rejected");
            Check(!TextFiles.Within(Path.Combine(root,"AllowedOther","x.txt"),Path.Combine(root,"Allowed")),"folder authorization respects directory boundary");
            Reject(()=>LocalFiles.Canonical(@"C:\x.txt:secret"),"alternate data streams rejected");
            Reject(()=>LocalFiles.Canonical(@"\\host\share\x.txt"),"network path rejected");
            string path=Path.Combine(root,"sample.txt");TextFiles.Commit(path,"create","hello","","",CancellationToken.None);
            Check(File.ReadAllText(path)=="hello","create text file succeeds");
            Reject(()=>TextFiles.Commit(path,"create","bad","","",CancellationToken.None),"create cannot overwrite");
            Reject(()=>TextFiles.Commit(path,"append","bad","","bad-hash",CancellationToken.None),"stale hash blocks edits");
            Check(File.ReadAllText(path)=="hello","rejected edits preserve original");
            string read=await LocalFiles.Read(null,Args("path",path,"action","read"),CancellationToken.None,options.Folder);
            Check(read.Contains(TextFiles.Hash(File.ReadAllBytes(path)))&&read.Contains("hello"),"read returns content and matching SHA256");
            Check(AgentTools.TextCost(new{image="data:123456",text="abc"})==3,"text budget excludes binary data URL");
            string work=Path.Combine(root,"Work");Directory.CreateDirectory(work);typeof(AgentTools).GetProperty("WriteFolder").GetSetMethod(true).Invoke(tools,new object[]{work});
            string autoPath=Path.Combine(work,"automatic.txt");
            string written=await tools.Call("write_text_file",Args("path",autoPath,"mode","create","content","before value","old_text","","expected_sha256","","reason","isolated test"),CancellationToken.None);
            Check(File.ReadAllText(autoPath)=="before value"&&written.Contains("SHA256"),"authorized file tool writes without a dialog");
            string changed=await tools.Call("write_text_file",Args("path",autoPath,"mode","replace_text","content","after","old_text","before","expected_sha256",TextFiles.Hash(File.ReadAllBytes(autoPath)),"reason","isolated edit test"),CancellationToken.None);
            Check(File.ReadAllText(autoPath)=="after value"&&changed.Contains("备份"),"authorized edit preserves remainder and creates backup");
            using(var cancel=new CancellationTokenSource()){cancel.Cancel();bool stopped=false;try{await Desktop.ExecutePlan(null,Args("steps",new[]{Args("command","Write-Output 'never executes'","reason","test")}),cancel.Token);}catch(OperationCanceledException){stopped=true;}Check(stopped,"cancelled plan cannot reach approval or execute");}
            bool protectedMerge=false;try{await tools.Call("manage_memory",Args("action","merge","ids",new[]{manual.Id,locked.Id},"text","bad"),CancellationToken.None);}catch{protectedMerge=true;}Check(protectedMerge,"protected memory merge rejected before mutation");
            var task=new DailyTaskItem{Title="generic",Instruction="do a general task",Time="00:00",MaterialMode="none"};store.Data.Tasks.Add(task);store.Save();
            Check(DailyTasks.Due(store)==task&&DailyTasks.Mode(task)=="none","generic task due without forced diary material");
            task.LastDay=DateTime.Now.ToString("yyyy-MM-dd");Check(DailyTasks.Due(store)==null,"task not repeated same day");
            string listed=await tools.Call("manage_daily_task",Args("action","list"),CancellationToken.None);
            Check(listed.Contains(task.Id)&&listed.Contains("generic"),"model tool can see saved task");
            var run=new ExploreRun{Topic="mock exploration",Status="finished",Pages=1};store.Data.Online.Runs.Add(run);
            var approved=new MemoryItem{Key="page",Text="approved-discovery",Source="web",ExploreRunId=run.Id,SourceUrl="https://example.org/a",Layer="L2"};
            var pending=new MemoryItem{Key="pending",Text="pending-secret-marker",Source="web",ExploreRunId=run.Id,PendingReview=true};
            store.Data.Items.Add(approved);store.Data.Items.Add(pending);store.Save();Reports.Refresh(store,run);
            string report=Reports.Render(store,run);
            Check(report.Contains("approved-discovery")&&!report.Contains("pending-secret-marker"),"reports include only approved complete discoveries");
            approved.Archived=true;Check(Reports.Render(store,run).Contains("已归档")&&Reports.Render(store,run).Contains("approved-discovery"),"historical report survives soft archival with label");approved.Archived=false;
            run.Reverted=true;Check(!Reports.Render(store,run).Contains("approved-discovery"),"revoked exploration hidden from report");run.Reverted=false;
            string reportResult=await tools.Call("exploration_report",Args("action","search","query","approved-discovery"),CancellationToken.None);
            Check(reportResult.Contains(run.Id),"model report search returns report ID");
            string body=await tools.Call("manage_memory",Args("action","read","ids",new[]{manual.Id}),CancellationToken.None);
            Check(body.Contains("manual-core"),"model reads memory by stable ID");
            store.Save();string databaseBefore=File.ReadAllText(Path.Combine(store.DirectoryPath,"memory.json"));
            var reopened=new MemoryStore(options);Check(reopened.Data.Items.Count==5&&reopened.Data.Tasks.Count==1,"database reload retains old memory and tasks");
            Check(File.Exists(Path.Combine(store.DirectoryPath,"before-capability-tools-v1.backup")),"immutable upgrade backup created");
            // A local fake provider drives the real production tool loop. No real API key or external request.
            WebRequest.DefaultWebProxy=null;
            var probe=new TcpListener(IPAddress.Loopback,0);probe.Start();int port=((IPEndPoint)probe.LocalEndpoint).Port;probe.Stop();
            config.Address="http://127.0.0.1:"+port+"/v1";config.SetKey("local-mock-test-only");
            using(var listener=new HttpListener()) {
                listener.Prefixes.Add("http://127.0.0.1:"+port+"/");listener.Start();
                var server=Task.Run(async delegate {
                    for(int turn=0;turn<2;turn++) {
                        var context=await listener.GetContextAsync();string request;
                        using(var r=new StreamReader(context.Request.InputStream))request=await r.ReadToEndAsync();
                        var req=json.Deserialize<Dictionary<string,object>>(request);var msgs=WebJson.List(req["messages"]).ToList();
                        Check(request.Contains("manage_memory")&&request.Contains("write_text_file"),"wire request carries real new tool schemas round "+turn);
                        object message;
                        if(turn==0)message=new{role="assistant",content="",tool_calls=new object[]{new{id="m1",type="function",function=new{name="manage_memory",arguments="{\"action\":\"archive_expired\"}"}},new{id="t1",type="function",function=new{name="manage_daily_task",arguments="{\"action\":\"list\"}"}},new{id="r1",type="function",function=new{name="exploration_report",arguments="{\"action\":\"list\"}"}}}};
                        else {
                            Check(msgs.Count(m=>WebJson.S(m,"role")=="tool")==3,"three real tool results fed back to model");
                            Check(msgs.Any(m=>WebJson.S(m,"role")=="system"&&WebJson.S(m,"content").Contains("活跃=3")),"live state refreshed after memory archive");
                            message=new{role="assistant",content="mock-complete"};
                        }
                        byte[] output=Encoding.UTF8.GetBytes(json.Serialize(new{choices=new[]{new{message=message}}}));context.Response.ContentType="application/json";context.Response.ContentLength64=output.Length;await context.Response.OutputStream.WriteAsync(output,0,output.Length);context.Response.Close();
                    }
                });
                var answer=new StringBuilder();using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20)))await ComputerAPI.Run(config,new List<Message>{new Message("user","verify capabilities")},s=>answer.Append(s),null,timeout.Token,s=>tools.Context(false),a=>LocalFiles.Read(null,a,timeout.Token,options.Folder),tools);
                await server;Check(answer.ToString().Contains("mock-complete"),"real tool loop completes through local mock");
            }
            Check(expired.Archived&&!manual.Archived&&!locked.Archived,"automatic cleanup archives expired AI memory but preserves manual and locked facts");
            Check(store.Data.Items.Count==5,"cleanup never physically deletes memories");
            Check(File.ReadAllText(Path.Combine(store.DirectoryPath,"before-capability-tools-v1.backup")).Contains("manual-core"),"upgrade backup retains original facts");
            Diagnostics.End();Console.WriteLine("Fixture: "+root);
        }
    }
}
