using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
namespace Naiwa {
 static class PluginPowerShellChecks {
  static int count;
  static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+(++count)+" "+label);}
  static PluginManifest Manifest(string script){return new PluginManifest{id="shelltest",name="隔离执行",description="临时数据",permissions=new List<string>{"powershell"},tools=new List<PluginTool>{new PluginTool{name="run",description="临时脚本",kind="powershell",script=script,parameters=new List<PluginParameter>{new PluginParameter{name="text",description="文字"}}}}};}
  static async Task Run(string root){var manager=new PluginManager(null){CanManage=()=>true,Unavailable=t=>""};var input=new Dictionary<string,object>{{"text","中文 ' ; Write-Output injected; $变量\n第二行"}};
   manager.Install(PluginManager.Serialize(Manifest("Write-Output $PluginInput.text")),CancellationToken.None);
   string result=await manager.Invoke("plugin_shelltest__run",input,CancellationToken.None);Check(result.StartsWith("退出码：0\n")&&result.Contains((string)input["text"]),"real script preserves Unicode and quoted parameters as data");
   manager.Install(PluginManager.Serialize(Manifest("[Console]::Error.WriteLine('isolated error'); exit 7")),CancellationToken.None);
   bool rejected=false;try{await manager.Invoke("plugin_shelltest__run",input,CancellationToken.None);}catch(PluginExecutionException e){rejected=e.Receipt.StartsWith("退出码：7\n")&&e.Receipt.Contains("isolated error");}Check(rejected,"nonzero exit propagates failure with receipt");
   manager.Install(PluginManager.Serialize(Manifest("throw 'isolated terminating error'")),CancellationToken.None);rejected=false;try{await manager.Invoke("plugin_shelltest__run",input,CancellationToken.None);}catch(PluginExecutionException e){rejected=e.Receipt.StartsWith("退出码：1\n");}Check(rejected,"terminating PowerShell error propagates failure");
   string marker=Path.Combine(root,"late.txt");manager.Install(PluginManager.Serialize(Manifest("Start-Sleep -Seconds 3; [IO.File]::WriteAllText('"+marker.Replace("'","''")+"','late')")),CancellationToken.None);
   using(var cancel=new CancellationTokenSource()){cancel.CancelAfter(700);bool stopped=false;try{await manager.Invoke("plugin_shelltest__run",input,cancel.Token);}catch(OperationCanceledException){stopped=true;}Check(stopped,"real worker cancellation propagated");}
   await Task.Delay(3500);Check(!File.Exists(marker),"cancelled worker cannot write delayed file");
   manager.Install(PluginManager.Serialize(Manifest("Write-Output 'after cancel'")),CancellationToken.None);Check((await manager.Invoke("plugin_shelltest__run",input,CancellationToken.None)).Contains("after cancel"),"plugin can run again after cleanup");
   manager.Change("revoke","shelltest","powershell",CancellationToken.None);Check(manager.Definitions().Count==0,"revocation removes actual PowerShell tool");
  }
  static int Main(string[] args){try{Directory.CreateDirectory(args[0]);typeof(PetData).GetField("Root").SetValue(null,args[0]);typeof(Diagnostics).GetField("Folder").SetValue(null,Path.Combine(args[0],"Logs"));ToolApproval.AllOperations=true;Run(args[0]).GetAwaiter().GetResult();Console.WriteLine("TOTAL PASS: "+count);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
 }
}
