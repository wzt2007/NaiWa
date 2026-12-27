using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
namespace Naiwa {
 static class PluginChecks {
  static int passed,failed;
  static void Check(bool ok,string name){if(ok)passed++;else failed++;Console.WriteLine((ok?"PASS: ":"FAIL: ")+name);}
  static bool Fails(Action action){try{action();return false;}catch{return true;}}
  static async Task<bool> Cancelled(Func<Task<string>> action){try{await action();return false;}catch(OperationCanceledException){return true;}}
  static async Task<bool> Rejects(Func<Task<string>> action){try{await action();return false;}catch{return true;}}
  static Dictionary<string,object> D(params object[] pairs){var d=new Dictionary<string,object>();for(int i=0;i<pairs.Length;i+=2)d[(string)pairs[i]]=pairs[i+1];return d;}
  static PluginManifest Manifest(){return new PluginManifest{id="sample",name="隔离测试",description="仅在回环测试运行",permissions=new List<string>{"web"},tools=new List<PluginTool>{new PluginTool{name="read",description="读取测试网页",kind="web",target="read_web_page",parameters=new List<PluginParameter>{new PluginParameter{name="url",description="地址"}}}}};}
  static int Main(string[] args){try{string root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);typeof(PetData).GetField("Root").SetValue(null,root);typeof(Diagnostics).GetField("Folder").SetValue(null,Path.Combine(root,"Logs"));ToolApproval.AllOperations=true;Run(root).GetAwaiter().GetResult();Console.WriteLine("TOTAL PASS: "+passed+"; FAIL: "+failed);return failed==0?0:1;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
  static async Task Run(string root){
   var m=Manifest();var manager=new PluginManager(null){Unavailable=t=>"",CanManage=()=>true};int calls=0;
   manager.Relay=(name,args,token)=>{calls++;return Task.FromResult("mock result");};
   Check(Fails(()=>PluginManager.Parse(PluginManager.Serialize(m).TrimEnd('}')+",\"unknown\":true}")),"unknown top-level manifest fields rejected");
   var bad=Manifest();bad.id="../escape";Check(Fails(()=>PluginManager.Parse(PluginManager.Serialize(bad))),"plugin identifier cannot escape storage root");
   bad=Manifest();bad.permissions.Clear();Check(Fails(()=>PluginManager.Parse(PluginManager.Serialize(bad))),"tool requires declared permission");
   manager.Install(PluginManager.Serialize(m),CancellationToken.None);Check(calls==0&&manager.Definitions().Count==1,"installation exposes approved tool without running it");
   Check(await manager.Invoke("plugin_sample__read",D("url","https://example.invalid"),CancellationToken.None)=="mock result"&&calls==1,"declared tool arguments reach host relay once");
   Check(await Rejects(()=>manager.Invoke("plugin_sample__read",D("unknown","x"),CancellationToken.None)),"undeclared and missing required arguments rejected");
   Check(await Rejects(()=>manager.Invoke("plugin_sample__read",D("url",123),CancellationToken.None)),"nontext plugin parameter rejected");
   manager.Unavailable=t=>"本任务未启用";Check(manager.Definitions().Count==0&&await Rejects(()=>manager.Invoke("plugin_sample__read",D("url","x"),CancellationToken.None)),"host capability denial blocks exposure and invocation");manager.Unavailable=t=>"";
   manager.Change("revoke","sample","web",CancellationToken.None);Check(manager.Definitions().Count==0,"revoked permission removes tool");
   string file=Path.Combine(root,"Plugins","sample.json"),before=File.ReadAllText(file);
   using(var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){Check(Fails(()=>manager.Change("grant","sample","web",CancellationToken.None)),"locked plugin record refuses permission commit");Check(File.ReadAllText(file)==before&&manager.Definitions().Count==0,"failed permission save preserves disk and advertised capabilities");}
   manager.Refresh(true);manager.Change("grant","sample","web",CancellationToken.None);
   using(var cancel=new CancellationTokenSource()){cancel.Cancel();int start=calls;Check(await Cancelled(()=>manager.Invoke("plugin_sample__read",D("url","x"),cancel.Token))&&calls==start,"pre-cancelled plugin never invokes relay");}
   using(var cancel=new CancellationTokenSource()){manager.Relay=(name,args,token)=>{cancel.Cancel();return Task.FromResult("already returned but cancelled");};Check(await Cancelled(()=>manager.Invoke("plugin_sample__read",D("url","x"),cancel.Token)),"cancellation after relay return remains cancelled");}
   var pending=new TaskCompletionSource<string>();manager.Relay=(name,args,token)=>pending.Task;var first=manager.Invoke("plugin_sample__read",D("url","x"),CancellationToken.None);
   Check(await Rejects(()=>manager.Invoke("plugin_sample__read",D("url","x"),CancellationToken.None)),"duplicate concurrent invocation rejected");
   manager.Change("disable","sample","",CancellationToken.None);pending.SetResult("late result");Check(await Cancelled(()=>first),"disabling running plugin prevents late success status");
   manager.Change("enable","sample","",CancellationToken.None);manager.Relay=(name,args,token)=>Task.FromResult("next call");Check(await manager.Invoke("plugin_sample__read",D("url","x"),CancellationToken.None)=="next call","new call works after cancelled call cleanup");
   pending=new TaskCompletionSource<string>();CancellationToken liveToken=CancellationToken.None;manager.Relay=(name,args,token)=>{liveToken=token;return pending.Task;};first=manager.Invoke("plugin_sample__read",D("url","x"),CancellationToken.None);var blockedUpdate=Manifest();blockedUpdate.version="blocked";
   using(var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){Check(Fails(()=>manager.Install(PluginManager.Serialize(blockedUpdate),CancellationToken.None))&&!liveToken.IsCancellationRequested,"failed update does not stop the existing invocation");}
   pending.SetResult("original still running");Check(await first=="original still running"&&MemoryFiles.Json().Deserialize<PluginRecord>(File.ReadAllText(file)).Manifest.version=="1.0.0","failed update preserves existing manifest and call result");
   var update=Manifest();update.version="2";update.permissions.Add("mcp");manager.Install(PluginManager.Serialize(update),CancellationToken.None);
   var record=MemoryFiles.Json().Deserialize<PluginRecord>(File.ReadAllText(file));Check(!record.Granted.Contains("mcp")&&record.Granted.Contains("web"),"update does not automatically grant new permissions");
   manager.Change("rollback","sample","",CancellationToken.None);record=MemoryFiles.Json().Deserialize<PluginRecord>(File.ReadAllText(file));Check(record.Manifest.version=="1.0.0"&&!record.Enabled&&record.Granted.Count==0,"rollback restores previous manifest disabled and without permissions");
   record.Manifest.description="externally changed";File.WriteAllText(file,PluginManager.Serialize(record));manager.Refresh(true);Check(manager.Definitions().Count==0&&manager.Manage(D("action","list"),CancellationToken.None).Contains("loadErrors"),"tampered manifest is excluded without rewriting original");
   manager.CanManage=()=>false;Check(Fails(()=>manager.Manage(D("action","install_json","manifest_json",PluginManager.Serialize(m)),CancellationToken.None)),"background task cannot install plugin");
  }
 }
}
