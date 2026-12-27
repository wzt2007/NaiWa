using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
namespace Naiwa {
 static class DailyChecks {
  static int count;
  static void Check(bool value,string name){if(!value)throw new Exception("FAIL: "+name);count++;Console.WriteLine("PASS: "+name);}
  sealed class Mock:IDisposable {
   readonly TcpListener listener=new TcpListener(IPAddress.Loopback,0);public string Url;public int Status=200,Calls,DelayMs;public string FirstRequest="";bool stopped;
   public Mock(){listener.Start();Url="http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port+"/v1";Task.Run((Func<Task>)Loop);}
   async Task Loop(){while(!stopped){try{using(var client=await listener.AcceptTcpClientAsync())using(var stream=client.GetStream()){
    var header=new StringBuilder();while(!header.ToString().EndsWith("\r\n\r\n")){int v=stream.ReadByte();if(v<0)return;header.Append((char)v);if(header.Length>64000)throw new Exception("large header");}
    int length=Int32.Parse(header.ToString().Split('\n').First(x=>x.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase)).Split(':')[1]);var body=new byte[length];for(int at=0;at<length;){int n=await stream.ReadAsync(body,at,length-at);if(n==0)return;at+=n;}
    string request=Encoding.UTF8.GetString(body);if(Calls++==0)FirstRequest=request;
    var payload=MemoryFiles.Json().Deserialize<Dictionary<string,object>>(request);var messages=((IEnumerable)payload["messages"]).Cast<Dictionary<string,object>>().ToArray();bool finished=WebJson.S(messages.Last(),"role")=="tool";
    object message=finished?(object)new{role="assistant",content="隔离任务的自检已完成。"}:new{role="assistant",content="",tool_calls=new[]{new{id="inspection",type="function",function=new{name="inspect_self",arguments="{\"section\":\"status\"}"}}}};
    string result=Status==200?MemoryFiles.Json().Serialize(new{choices=new[]{new{message=message,finish_reason=finished?"stop":"tool_calls"}},usage=new{total_tokens=10}}):"{\"error\":{\"message\":\"isolated unavailable\"}}";
    if(DelayMs>0)await Task.Delay(DelayMs);byte[] bytes=Encoding.UTF8.GetBytes(result),headers=Encoding.ASCII.GetBytes("HTTP/1.1 "+Status+" Mock\r\nContent-Type: application/json\r\nContent-Length: "+bytes.Length+"\r\nConnection: close\r\n\r\n");await stream.WriteAsync(headers,0,headers.Length);await stream.WriteAsync(bytes,0,bytes.Length);
   }}catch{if(stopped)return;}}}
   public void Dispose(){stopped=true;listener.Stop();}
  }
  static MemorySession Session(string path){var memory=new MemorySession(new MemoryOptions{Folder=path});var vectors=typeof(MemoryStore).GetField("vectors",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(memory.Store);typeof(VectorIndex).GetField("retryAfter",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(vectors,DateTime.MaxValue);return memory;}
  static string[] Tools(string request){var d=MemoryFiles.Json().Deserialize<Dictionary<string,object>>(request);return ((IEnumerable)d["tools"]).Cast<Dictionary<string,object>>().Select(x=>WebJson.S((Dictionary<string,object>)x["function"],"name")).ToArray();}
  static bool SessionCanStart(string request){var d=MemoryFiles.Json().Deserialize<Dictionary<string,object>>(request);var f=((IEnumerable)d["tools"]).Cast<Dictionary<string,object>>().Select(x=>(Dictionary<string,object>)x["function"]).First(x=>WebJson.S(x,"name")=="command_session");var schema=(Dictionary<string,object>)f["parameters"];var properties=(Dictionary<string,object>)schema["properties"];var action=(Dictionary<string,object>)properties["action"];return ((IEnumerable)action["enum"]).Cast<string>().Any(x=>x=="start"||x=="input");}
  static int Main(string[] args){try{string root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);typeof(PetData).GetField("Root").SetValue(null,root);typeof(Diagnostics).GetField("Folder").SetValue(null,Path.Combine(root,"Logs"));Run(root).GetAwaiter().GetResult();Console.WriteLine("TOTAL PASS: "+count);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
  static async Task Run(string root){
   ToolApproval.AllOperations=true;using(ToolApproval.ForTask(false)){await Task.Delay(1);Check(!ToolApproval.EffectiveAll,"task ask mode overrides chat approve-all across await");}Check(ToolApproval.EffectiveAll,"leaving task restores chat approval");
   ToolApproval.AllOperations=false;using(ToolApproval.ForTask(true)){await Task.Delay(1);Check(ToolApproval.EffectiveAll,"task approve-all overrides chat ask mode");}Check(!ToolApproval.EffectiveAll,"task approve-all does not leak into chat");
   var memory=Session(Path.Combine(root,"memory"));var task=new DailyTaskItem{Title="隔离自检",Instruction="读取自身状态并简短回答",MaterialMode="none",Time="00:00",Computer=true,Mcp=false,ApprovalMode="ask"};memory.Store.Data.Tasks.Add(task);
   var config=new Config{Provider="openai",Model="isolated-model"};config.SetKey("fake-test-key");
   var agent=new AgentTools(null,()=>memory,()=>config){ChatPowerShell=()=>true};agent.Upgrade.Interactive=true;
   try{
    ToolApproval.AllOperations=true;bool inspected=false;
    using(var mock=new Mock()){config.Address=mock.Url;config.SetKey("fake-test-key");await DailyTasks.Execute(memory,config,task,CancellationToken.None,a=>{throw new Exception("Unexpected PowerShell call");},a=>Task.FromResult("read only"),section=>{inspected=true;Check(!ToolApproval.EffectiveAll&&agent.TaskPowerShellPermission==true&&agent.TaskMcpPermission==false&&agent.TaskWebPermission==false,"actual daily execution uses independent permissions");return "{}";},agent);var names=Tools(mock.FirstRequest);Check(names.Contains("computer_action")&&!names.Any(n=>n.StartsWith("mcp_")),"PowerShell-only task exposes no MCP tools");Check(mock.Calls==2&&inspected&&task.State=="completed"&&task.LastOutput.Contains("自检已完成"),"daily run stores real model output and terminal state");}
    Check(agent.TaskMcpPermission==null&&agent.TaskPowerShellPermission==null&&agent.TaskWebPermission==null&&ToolApproval.EffectiveAll,"daily completion restores outer permissions");
    Check(DailyTasks.Due(memory.Store)==null,"completed daily task is not scheduled again that day");
    task.Computer=false;task.Mcp=true;task.ApprovalMode="all";ToolApproval.AllOperations=false;
    using(var mock=new Mock()){config.Address=mock.Url;config.SetKey("fake-test-key");await DailyTasks.Execute(memory,config,task,CancellationToken.None,a=>{throw new Exception("Unexpected PowerShell");},a=>Task.FromResult("read only"),s=>{Check(ToolApproval.EffectiveAll&&agent.TaskMcpPermission==true&&agent.TaskPowerShellPermission==false,"MCP-only task keeps its own approval and tool switches");return "{}";},agent);var names=Tools(mock.FirstRequest);Check(!names.Contains("computer_action")&&!SessionCanStart(mock.FirstRequest)&&!names.Any(n=>n.StartsWith("mcp_")),"MCP-only task without a connected tool does not invent capabilities");}
    Check(!ToolApproval.EffectiveAll,"approve-all daily run leaves chat in ask mode");
    using(var mock=new Mock{Status=503}){config.Address=mock.Url;config.SetKey("fake-test-key");bool failed=false;try{await DailyTasks.Execute(memory,config,task,CancellationToken.None,null,null,s=>"{}",agent);}catch{failed=true;}Check(failed&&task.State=="failed"&&task.LastError.Length>0&&mock.Calls==1,"HTTP failure is recorded and not automatically replayed");}
    Check(agent.TaskMcpPermission==null&&agent.TaskPowerShellPermission==null&&!ToolApproval.EffectiveAll,"failed task restores outer permission scope");
    using(var mock=new Mock{DelayMs=800})using(var cancel=new CancellationTokenSource()){config.Address=mock.Url;config.SetKey("fake-test-key");var run=DailyTasks.Execute(memory,config,task,cancel.Token,null,null,s=>"{}",agent);for(int i=0;i<100&&mock.Calls==0;i++)await Task.Delay(20);cancel.Cancel();bool stopped=false;try{await run;}catch(OperationCanceledException){stopped=true;}Check(stopped&&task.State=="cancelled"&&task.EndedAt.Length>0,"cancelled daily request stores a cancelled terminal state");}
    Check(agent.TaskMcpPermission==null&&agent.TaskWebPermission==null&&!ToolApproval.EffectiveAll,"cancellation restores outer permission scope");
    var orphan=new DailyTaskItem{State="running",Status="执行中",StartedAt=DateTimeOffset.Now.ToString("o"),RunId="missing-run",LastStep="读取测试资料"};memory.Store.Data.Tasks.Add(orphan);DailyTasks.Check(memory.Store);Check(orphan.State=="interrupted"&&orphan.LastDay==DateTime.Now.ToString("yyyy-MM-dd"),"orphaned task recovered without automatic same-day replay");
    var expired=new DailyTaskItem{State="running",Status="执行中",StartedAt=DateTimeOffset.Now.AddMinutes(-5).ToString("o"),TimeoutMinutes=1};memory.Store.Data.Tasks.Add(expired);DailyTasks.Check(memory.Store);Check(expired.State=="timed_out"&&expired.LastTimeoutAt.Length>0,"expired task recovered as timed out");
    var reload=new MemoryStore(memory.Store.Options);Check(reload.Data.Tasks.Any(t=>t.Id==task.Id&&t.State=="cancelled")&&reload.Data.Tasks.Any(t=>t.Id==orphan.Id&&t.State=="interrupted"),"task terminal states survive storage reload");
   }finally{agent.Mcp.Dispose();}
  }
 }
}
