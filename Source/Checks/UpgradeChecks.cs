using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
namespace Naiwa {
 static class UpgradeChecks {
  static int count;static string root;
  static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+(++count)+" "+label);}
  static object Invoke(Type type,string method,params object[] args){try{return type.GetMethod(method,BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,args);}catch(TargetInvocationException e){throw e.InnerException;}}
  static void Reject(Action action,string label){try{action();}catch(IOException){Check(true,label);return;}throw new Exception("Not rejected: "+label);}
  static void ScopeReject(UpgradeProject p,string label){try{Invoke(typeof(UpgradeManager),"VerifyScope",p);}catch(Exception e){if(e.Message.Contains("批准")||e.Message.Contains("删除")){Check(true,label);return;}throw;}throw new Exception("Not rejected: "+label);}
  static string New(string name){return Path.Combine(root,name);}
  static void Write(string path,string text){Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllText(path,text);}
  static byte[] Zip(params string[] names){using(var data=new MemoryStream()){using(var zip=new ZipArchive(data,ZipArchiveMode.Create,true))foreach(var name in names){var e=zip.CreateEntry(name);if(!name.EndsWith("/"))using(var w=new StreamWriter(e.Open()))w.Write("sample");}return data.ToArray();}}
  static void Extract(byte[] bytes,string path){using(var data=new MemoryStream(bytes))using(var zip=new ZipArchive(data,ZipArchiveMode.Read))UpgradeSourceTree.Extract(zip,path);}
  static string Hash(byte[] data){using(var s=SHA256.Create())return BitConverter.ToString(s.ComputeHash(data)).Replace("-","").ToLowerInvariant();}
  [STAThread] static int Main(string[] args){try{root=args[0];Directory.CreateDirectory(root);typeof(PetData).GetField("Root").SetValue(null,root);typeof(Diagnostics).GetField("Folder").SetValue(null,New("Logs"));
   string source=New("source");Write(Path.Combine(source,"A.cs"),"old");Write(Path.Combine(source,"Checks","nested","证据.md"),"evidence");
   string seal=UpgradeSourceTree.Seal(source);Check(UpgradeSourceTree.Files(source).Length==2,"recursive inventory");
   string copy=New("copy");UpgradeSourceTree.Copy(source,copy);Check(UpgradeSourceTree.Seal(copy)==seal,"recursive revision copy");
   Write(Path.Combine(copy,"Checks","nested","证据.md"),"changed");Check(UpgradeSourceTree.Seal(copy)!=seal,"nested tamper changes seal");
   Check((string)Invoke(typeof(UpgradeManager),"TreeHash",source)==(string)Invoke(typeof(UpgradeInstaller),"SourceHash",source),"application and installer agree");
   string flat=New("flat");Write(Path.Combine(flat,"A.cs"),"old");Check(UpgradeSourceTree.Seal(flat)==Hash(Encoding.UTF8.GetBytes("A.cs:"+Hash(File.ReadAllBytes(Path.Combine(flat,"A.cs"))))),"old flat seal compatible");
   byte[] nested=Zip("A.cs","Checks/","Checks/test.cs");Extract(nested,New("extracted"));Check(File.Exists(New("extracted/Checks/test.cs")),"nested extraction");
   Invoke(typeof(UpgradeManager),"Extract",nested,New("manager"));Check(File.Exists(New("manager/Checks/test.cs")),"manager creates nested proposal");
   File.WriteAllBytes(New("source.zip"),nested);Invoke(typeof(UpgradeInstaller),"Extract",New("source.zip"),New("installer"));Check(File.Exists(New("installer/Checks/test.cs")),"installer extracts nested source");
   foreach(string name in new[]{"../escape.cs","/absolute.cs","C:/drive.cs","Checks/../escape.cs","Checks\\..\\escape.cs","file:stream","NUL.cs","A./file.cs","A /file.cs","A//file.cs"})Reject(()=>Extract(Zip(name),New("invalid")),"reject "+name);
   Reject(()=>Extract(Zip("A.cs","a.cs"),New("duplicate")),"case duplicate rejected");
   Reject(()=>Extract(Zip("A","A/child.cs"),New("collision")),"file parent collision rejected");
   Reject(()=>Extract(nested,New("extracted")),"nonempty destination rejected");
   string stage=New("package");foreach(string name in new[]{"NaiwaPet.exe","NaiwaPet.exe.config","奶蛙-Windows-完整使用手册.md"})Write(Path.Combine(stage,name),"stub");
   Invoke(typeof(UpgradeInstaller),"Package",stage,source);using(var zip=ZipFile.OpenRead(Path.Combine(stage,"奶蛙-Windows-成品与源码.zip")))Check(zip.GetEntry("NaiwaPetWindows/Source/Checks/nested/证据.md")!=null,"share contains nested source");
   foreach(bool renamed in new[]{true,false}){
    string install=New("restore-"+renamed),backup=Path.Combine(install,"Backup","controlled-upgrade-test"),live=Path.Combine(install,"Source");Directory.CreateDirectory(backup);
    Write(Path.Combine(backup,"NaiwaPet.exe"),"old executable");Write(Path.Combine(install,"NaiwaPet.exe"),"candidate executable");UpgradeSourceTree.Copy(source,Path.Combine(backup,"source-copy"));if(renamed)UpgradeSourceTree.Copy(source,Path.Combine(backup,"original-source"));Write(Path.Combine(live,"Checks","candidate-only.cs"),"new");
    var j=new UpgradeInstaller.Journal{target=Path.Combine(install,"NaiwaPet.exe"),backup=backup,originalFiles=new[]{"NaiwaPet.exe"},hadSource=true};Invoke(typeof(UpgradeInstaller),"Restore",j);
    Check(File.ReadAllText(j.target)=="old executable"&&UpgradeSourceTree.Seal(live)==seal,"restore old binary and entire source "+renamed);
    Check(!File.Exists(Path.Combine(live,"Checks","candidate-only.cs"))&&Directory.GetDirectories(backup,"uncommitted-source-*").Length==1,"candidate retained outside restored source "+renamed);
    Check(File.ReadAllText(Path.Combine(backup,"transaction.json")).Contains("rolled_back"),"recovery journal "+renamed);
   }
   string data=New("personal");Write(Path.Combine(data,"memory.json"),"private test memory");string snapshots=New("snapshots");Directory.CreateDirectory(snapshots);
   var request=new UpgradeInstaller.Request{dataRoots=new[]{data}};var before=Invoke(typeof(UpgradeInstaller),"Snapshot",request,snapshots);Invoke(typeof(UpgradeInstaller),"VerifyData",request,before);Check(File.ReadAllText(Path.Combine(data,"memory.json"))=="private test memory","personal snapshot unchanged");
   if(args.Length>1){using(var zip=ZipFile.OpenRead(args[1]))UpgradeSourceTree.Extract(zip,New("actual-release"));Check(File.Exists(New("actual-release/Checks/UpgradeChecks.cs")),"actual release-source archive accepted");Check(UpgradeSourceTree.Seal(New("actual-release"))==UpgradeSourceTree.Seal(Path.Combine(Path.GetDirectoryName(args[1]),"Source")),"actual release-source seal matches full source");
    var p=new UpgradeProject{Id=Guid.NewGuid().ToString("N"),BaseHash=Hash(File.ReadAllBytes(System.Windows.Forms.Application.ExecutablePath))};string work=(string)Invoke(typeof(UpgradeManager),"Work",p);UpgradeSourceTree.Copy(New("actual-release"),work);Invoke(typeof(UpgradeManager),"VerifyScope",p);Check(true,"nested baseline scope accepted");
    string nestedFile=Path.Combine(work,"Checks","UpgradeChecks.cs"),original=File.ReadAllText(nestedFile);File.AppendAllText(nestedFile,"tamper");p.ApprovedFiles.Add("Checks/UpgradeChecks.cs");ScopeReject(p,"nested edits remain forbidden even with fabricated approval");File.WriteAllText(nestedFile,original,new UTF8Encoding(false));
    File.Copy(New("actual-release/Checks/UpgradeChecks.cs"),nestedFile,true);File.Delete(nestedFile);ScopeReject(p,"nested deletion detected");File.Copy(New("actual-release/Checks/UpgradeChecks.cs"),nestedFile);string added=Path.Combine(work,"Checks","extra.cs");Write(added,"extra");ScopeReject(p,"unapproved nested addition detected");File.Delete(added);
    p.ApprovedFiles.Add("AgentTools.cs");File.AppendAllText(Path.Combine(work,"AgentTools.cs"),"\n// approved test change");Invoke(typeof(UpgradeManager),"VerifyScope",p);Check(true,"approved top-level edit still accepted");p.ApprovedFiles.Add("UpgradeSourceTree.cs");File.AppendAllText(Path.Combine(work,"UpgradeSourceTree.cs"),"tamper");ScopeReject(p,"shared verifier protected");
   }
   Console.WriteLine("TOTAL "+count+" PASS; isolated local checks; no paid API");return 0;
  }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
 }
}
