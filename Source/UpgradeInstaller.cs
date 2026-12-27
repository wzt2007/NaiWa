using Naiwa;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
static class UpgradeInstaller {
    public sealed class Request {public string target="",candidate="",oldHash="",newHash="",source="",excludedDataRoot="",acceptance="",acceptanceHash="";public string[] dataRoots;public int pid;public bool rollback;}
    public sealed class Journal {public string target,backup,phase,oldHash,newHash;public string[] originalFiles;public bool hadSource;}
    static readonly JavaScriptSerializer Json=new JavaScriptSerializer{MaxJsonLength=32000000};
    static readonly string[] Files={"NaiwaPet.exe","NaiwaPet.exe.config","奶蛙-Windows-完整使用手册.md","NaiwaPet.zip","奶蛙-Windows-成品与源码.zip"};
    static string Hash(string file){using(var sha=SHA256.Create())using(var s=File.OpenRead(file))return BitConverter.ToString(sha.ComputeHash(s)).Replace("-","").ToLowerInvariant();}
    static bool Within(string child,string parent){return Path.GetFullPath(child).TrimEnd('\\').StartsWith(Path.GetFullPath(parent).TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase);}
    static void Plain(string path){string cursor=Path.GetFullPath(path);while(!String.IsNullOrEmpty(cursor)){if((File.Exists(cursor)||Directory.Exists(cursor))&&(File.GetAttributes(cursor)&FileAttributes.ReparsePoint)!=0)throw new Exception("不允许链接路径："+cursor);cursor=Path.GetDirectoryName(cursor);}}
    static void AtomicCopy(string source,string target){string tmp=target+".upgrade-"+Guid.NewGuid().ToString("N");File.Copy(source,tmp);try{if(File.Exists(target))File.Replace(tmp,target,null);else File.Move(tmp,target);}finally{if(File.Exists(tmp))File.Delete(tmp);}}
    static void Save(Journal j,string phase){j.phase=phase;string path=Path.Combine(j.backup,"transaction.json"),tmp=path+".tmp";File.WriteAllText(tmp,Json.Serialize(j),Encoding.UTF8);if(File.Exists(path))File.Replace(tmp,path,path+".bak");else File.Move(tmp,path);}
    static void Extract(string zipPath,string folder){using(var zip=ZipFile.OpenRead(zipPath))UpgradeSourceTree.Extract(zip,folder);}
    static void Embedded(Assembly assembly,string name,string path){using(var input=assembly.GetManifestResourceStream(name)){if(input==null||input.Length==0)throw new Exception("候选缺少资源："+name);using(var output=File.Create(path))input.CopyTo(output);}}
    static IEnumerable<string> DataFiles(string path,string excluded){Plain(path);if(!Directory.Exists(path))yield break;foreach(var file in Directory.GetFiles(path)){Plain(file);yield return file;}foreach(var dir in Directory.GetDirectories(path)){if(!String.IsNullOrEmpty(excluded)&&(dir.Equals(excluded,StringComparison.OrdinalIgnoreCase)||Within(dir,excluded)))continue;foreach(var file in DataFiles(dir,excluded))yield return file;}}
    static Dictionary<string,string> Snapshot(Request r,string backup){var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);int index=0;
        foreach(var input in r.dataRoots??new string[0]){if(String.IsNullOrWhiteSpace(input))continue;string root=Path.GetFullPath(input);if(!Directory.Exists(root))continue;if(Within(backup,root)||root.Equals(backup,StringComparison.OrdinalIgnoreCase))throw new Exception("数据目录与安装备份重叠");
            foreach(var file in DataFiles(root,r.excludedDataRoot)){if(result.ContainsKey(file))continue;string dest=Path.Combine(backup,"personal-data",index.ToString("D2"),file.Substring(root.TrimEnd('\\').Length+1));Directory.CreateDirectory(Path.GetDirectoryName(dest));File.Copy(file,dest);string hash=Hash(dest);if(hash!=Hash(file))throw new Exception("个人文件仍在变化，停止安装："+file);result.Add(file,hash);}index++;}
        File.WriteAllText(Path.Combine(backup,"personal-data-hashes.json"),Json.Serialize(result),Encoding.UTF8);return result;
    }
    static void VerifyData(Request r,Dictionary<string,string> before){var current=new HashSet<string>(StringComparer.OrdinalIgnoreCase);foreach(var root in r.dataRoots??new string[0])if(!String.IsNullOrWhiteSpace(root)&&Directory.Exists(root))foreach(var file in DataFiles(Path.GetFullPath(root),r.excludedDataRoot))current.Add(file);
        if(current.Count!=before.Count||current.Any(x=>!before.ContainsKey(x)))throw new Exception("安装期间个人文件清单变化，暂停启动候选");foreach(var item in before)if(!File.Exists(item.Key)||Hash(item.Key)!=item.Value)throw new Exception("安装期间个人文件变化，原始副本已保留："+item.Key);
    }
    static readonly string[] Areas={"启动与界面","本次修改目标","原有功能回归","个人数据与记忆兼容","能力自检与对话调用","日志与手册分享","API与MCP"};
    static string ValidAcceptance(Request r){
        if(String.IsNullOrEmpty(r.acceptance)||Hash(r.acceptance)!=r.acceptanceHash)throw new Exception("验收证据改变或缺失");
        var accepted=Json.Deserialize<Dictionary<string,object>>(File.ReadAllText(r.acceptance,Encoding.UTF8));
        if(Convert.ToString(accepted["CandidateHash"])!=r.newHash||!Convert.ToBoolean(accepted["DiffReviewed"]))throw new Exception("验收候选不匹配");
        var checks=((System.Collections.IEnumerable)accepted["Checks"]).Cast<Dictionary<string,object>>().ToArray();
        foreach(var area in Areas){var rows=checks.Where(x=>Convert.ToString(x["Area"])==area).ToArray();if(rows.Length!=1)throw new Exception("验收项缺失或重复："+area);string value=Convert.ToString(rows[0]["Result"]);if(String.IsNullOrWhiteSpace(Convert.ToString(rows[0]["Evidence"]))||!(value=="通过"||(area=="API与MCP"&&value=="不适用")))throw new Exception("安装器拒绝未通过验收项："+area);}
        return Convert.ToString(accepted["SourceHash"]);
    }
    static string SourceHash(string root){return UpgradeSourceTree.Seal(root);}
    static void WaitExit(int pid,string target){try{var old=Process.GetProcessById(pid);if(old.MainModule.FileName.Equals(target,StringComparison.OrdinalIgnoreCase)&&!old.WaitForExit(30000))throw new Exception("奶蛙仍在运行，请正常退出后再安装");}catch(ArgumentException){}}
    static void EnsureStopped(string target){foreach(var process in Process.GetProcessesByName("NaiwaPet"))using(process){try{if(process.MainModule.FileName.Equals(target,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("目标奶蛙仍在运行，请先正常退出。不会强制结束进程。");}catch(System.ComponentModel.Win32Exception){throw new Exception("无法确认奶蛙进程状态，请先退出后重试");}}}
    static void Package(string stage,string source){foreach(bool includeSource in new[]{false,true}){string zip=Path.Combine(stage,includeSource?Files[4]:Files[3]);using(var archive=ZipFile.Open(zip,ZipArchiveMode.Create)){foreach(string name in Files.Take(3))archive.CreateEntryFromFile(Path.Combine(stage,name),includeSource?"NaiwaPetWindows/"+name:name);if(includeSource)foreach(var file in UpgradeSourceTree.Files(source))archive.CreateEntryFromFile(file,"NaiwaPetWindows/Source/"+UpgradeSourceTree.Relative(source,file));}}}
    static void Restore(Journal j){string folder=Path.GetDirectoryName(j.target);Plain(j.backup);Plain(folder);
        if(!Within(j.backup,Path.Combine(folder,"Backup"))||Path.GetFileName(j.target)!="NaiwaPet.exe")throw new Exception("回退目录验证失败");EnsureStopped(j.target);
        foreach(string name in Files){string target=Path.Combine(folder,name),old=Path.Combine(j.backup,name);if(j.originalFiles.Contains(name)){if(!File.Exists(old))throw new Exception("备份缺失："+name);AtomicCopy(old,target);}else if(File.Exists(target))File.Move(target,Path.Combine(j.backup,"uncommitted-"+Guid.NewGuid().ToString("N")+"-"+name));}
        string source=Path.Combine(folder,"Source"),oldSource=Path.Combine(j.backup,"original-source");Plain(source);
        if(Directory.Exists(oldSource)){if(Directory.Exists(source))Directory.Move(source,Path.Combine(j.backup,"uncommitted-source-"+Guid.NewGuid().ToString("N")));Directory.Move(oldSource,source);}
        else if(j.hadSource){string copy=Path.Combine(j.backup,"source-copy");if(!Directory.Exists(copy))throw new Exception("源码备份缺失，需手动恢复");UpgradeSourceTree.Files(copy);if(Directory.Exists(source))Directory.Move(source,Path.Combine(j.backup,"uncommitted-source-"+Guid.NewGuid().ToString("N")));UpgradeSourceTree.Copy(copy,source);}
        else if(Directory.Exists(source))Directory.Move(source,Path.Combine(j.backup,"uncommitted-source-"+Guid.NewGuid().ToString("N")));
        Save(j,"rolled_back");
    }
    [STAThread] static void Main(string[] args){Application.EnableVisualStyles();Journal journal=null;bool touched=false;Process launched=null;
        try{
            if(args.Length==3&&args[0]=="--recover"){
                string path=Path.GetFullPath(args[1]);Plain(path);var old=Json.Deserialize<Journal>(File.ReadAllText(path,Encoding.UTF8));if(!Path.GetFullPath(old.backup).Equals(Path.GetDirectoryName(path),StringComparison.OrdinalIgnoreCase))throw new Exception("恢复记录路径不符");
                if(!new[]{"applying","installed","recovery_required"}.Contains(old.phase))throw new Exception("该事务无需恢复");int pid;if(!Int32.TryParse(args[2],out pid))throw new Exception("进程参数错误");WaitExit(pid,old.target);Restore(old);Process.Start(new ProcessStartInfo(old.target){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(old.target)});MessageBox.Show("已恢复中断安装前的程序和源码。个人数据未回退。");return;
            }
            if(args.Length!=1)throw new Exception("缺少安装请求");var r=Json.Deserialize<Request>(File.ReadAllText(args[0],Encoding.UTF8));r.target=Path.GetFullPath(r.target);r.candidate=Path.GetFullPath(r.candidate);Plain(r.target);Plain(r.candidate);
            string folder=Path.GetDirectoryName(r.target);if(Path.GetFileName(r.target)!="NaiwaPet.exe"||Path.GetFileName(r.candidate)!="NaiwaPet.exe"||r.target.Equals(r.candidate,StringComparison.OrdinalIgnoreCase))throw new Exception("安装路径无效");
            if(Hash(r.target)!=r.oldHash||Hash(r.candidate)!=r.newHash)throw new Exception("程序版本已改变，审批失效");
            string acceptedSource=r.rollback?null:ValidAcceptance(r);
            if(MessageBox.Show("候选 SHA256：\n"+r.newHash+"\n目标："+r.target+"\n\n将备份程序、源码、分享包及个人数据，安装前后核对个人数据。候选启动后的兼容性仍取决于逐项验收；进程存活不代表功能通过。确认？","奶蛙安装确认",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
            WaitExit(r.pid,r.target);EnsureStopped(r.target);if(Hash(r.target)!=r.oldHash||Hash(r.candidate)!=r.newHash)throw new Exception("等待期间程序变化");
            string backup=Path.Combine(folder,"Backup","controlled-upgrade-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8));Directory.CreateDirectory(backup);Plain(backup);
            journal=new Journal{target=r.target,backup=backup,oldHash=r.oldHash,newHash=r.newHash,originalFiles=Files.Where(x=>File.Exists(Path.Combine(folder,x))).ToArray(),hadSource=Directory.Exists(Path.Combine(folder,"Source"))};
            foreach(string name in journal.originalFiles)File.Copy(Path.Combine(folder,name),Path.Combine(backup,name));
            string source=Path.Combine(folder,"Source");Plain(source);if(journal.hadSource){UpgradeSourceTree.Copy(source,Path.Combine(backup,"source-copy"));}
            var before=Snapshot(r,backup);Save(journal,"prepared");
            string stage=Path.Combine(backup,"approved");Directory.CreateDirectory(stage);File.Copy(r.candidate,Path.Combine(stage,"NaiwaPet.exe"));var assembly=Assembly.ReflectionOnlyLoad(File.ReadAllBytes(Path.Combine(stage,"NaiwaPet.exe")));
            Embedded(assembly,"release.config",Path.Combine(stage,Files[1]));Embedded(assembly,"release.manual",Path.Combine(stage,Files[2]));string zip=Path.Combine(stage,"source.zip");Embedded(assembly,"release.source",zip);
            string nextSource=Path.Combine(backup,"next-source");Extract(zip,nextSource);if(!r.rollback&&SourceHash(nextSource)!=acceptedSource)throw new Exception("候选内置源码与验收源码不一致");Package(stage,nextSource);if(Hash(Path.Combine(stage,Files[0]))!=r.newHash)throw new Exception("候选内容发生变化");
            VerifyData(r,before);if(!r.rollback)ValidAcceptance(r);EnsureStopped(r.target);Save(journal,"applying");touched=true;
            if(journal.hadSource)Directory.Move(source,Path.Combine(backup,"original-source"));Directory.Move(nextSource,source);
            foreach(string name in Files)AtomicCopy(Path.Combine(stage,name),Path.Combine(folder,name));VerifyData(r,before);Save(journal,"installed");
            string rollback=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[0])),"rollback.json");File.WriteAllText(rollback,Json.Serialize(new Request{target=r.target,candidate=Path.Combine(backup,"NaiwaPet.exe"),oldHash=r.newHash,newHash=r.oldHash,pid=0,rollback=true,dataRoots=r.dataRoots,excludedDataRoot=r.excludedDataRoot}),Encoding.UTF8);
            launched=Process.Start(new ProcessStartInfo(r.target){UseShellExecute=true,WorkingDirectory=folder});if(launched==null||launched.WaitForExit(15000))throw new Exception("候选在15秒启动观察期退出");
            Save(journal,"completed");File.WriteAllText(Path.Combine(backup,"result.txt"),"安装完成；程序/源码/手册/分享包同步。启动前核对 "+before.Count+" 个个人文件未变。15秒进程观察不能代替功能验收。\n个人数据快照仅供人工恢复，回滚程序不会覆盖新记忆。",Encoding.UTF8);
            MessageBox.Show("安装完成，已同步程序、源码、手册和分享包。\n启动前核对个人数据未变；启动观察15秒仍在运行。\n备份："+backup+"\n可从主界面的改造预案回滚。","奶蛙安装结果");
        }catch(Exception error){string message=error.Message;if(touched&&journal!=null){try{if(launched!=null&&!launched.HasExited){Save(journal,"recovery_required");message+="\n候选仍在运行，未强制终止。请正常退出后，从改造预案恢复中断安装。";}else{Restore(journal);Process.Start(new ProcessStartInfo(journal.target){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(journal.target)});message+="\n已恢复安装前程序和源码；个人数据未回退。";}}catch(Exception recovery){try{Save(journal,"recovery_required");}catch{}message+="\n需要恢复中断安装："+recovery.Message;}}
            if(journal!=null){message+="\n备份："+journal.backup;try{File.WriteAllText(Path.Combine(journal.backup,"result.txt"),message,Encoding.UTF8);}catch{}}MessageBox.Show(message,"安装未完成");}
    }
}
