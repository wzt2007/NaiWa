using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Naiwa {
    sealed class UpgradeProject {
        public string Id="",Goal="",Feedback="",Plan="",State="草案",Created="",Updated="",BaseHash="",LastError="";
        public DevelopmentProgress Progress=new DevelopmentProgress();public int Revision;public string SourceHash="",ReviewHash="";public List<string> ApprovedFiles=new List<string>();
        public string QualityId="",QualityScope="";public string PublicNotes="";public int NotesRevision=-1;
        public string CandidateHash="",ApprovedPlanHash="",LastOutput="";
        public List<string> History=new List<string>();
    }
    // Authorization is held only in memory for one user-initiated chat. No scheduler entry point.
    sealed partial class UpgradeManager {
        public static string Root {get{return Path.Combine(PetData.Root,"UpgradeProjects");}}
        public string ActiveId="";public Func<string> QualityExecutionScope;
        public bool UserTurn;
        public bool Interactive;
        bool granted;
        public void BeginUserTurn(){UserTurn=granted;}
        readonly Form owner;
        static readonly JavaScriptSerializer Json=new JavaScriptSerializer{MaxJsonLength=16000000};
        static readonly string[] Protected={"Upgrade.cs","UpgradeReview.cs","UpgradeWorkflow.cs","UpgradeInstaller.cs","UpgradeSourceTree.cs","ProductQuality.cs","build.ps1","BuildCatalog.json","release.config","app.manifest"};
        public UpgradeManager(Form owner){this.owner=owner;if(Directory.Exists(Root))foreach(string d in Directory.GetDirectories(Root))try{var p=Load(Path.GetFileName(d));if(new[]{"编译中","处理中","等待用户本轮请求","待预案审批"}.Contains(p.State)){p.State="上次中断，等待用户继续";Save(p,"启动恢复：撤销旧执行授权，保留所有成果");}}catch(Exception e){Diagnostics.Error("upgrade.recovery",e);}}
        static string ReleaseInfo(){using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("release.candidate")){if(s==null)return "当前是维护发布版本。";using(var reader=new StreamReader(s,Encoding.UTF8))return "当前候选来源（版本标识不是功能验证证据）："+MemoryBudget.Clip(reader.ReadToEnd(),3000);}}
        static string Recent(){if(!Directory.Exists(Root))return "没有已存预案。";var rows=new List<string>();foreach(var d in Directory.GetDirectories(Root).OrderByDescending(x=>Directory.GetLastWriteTimeUtc(x)).Take(4))try{var p=Load(Path.GetFileName(d));rows.Add(p.Id+" r"+p.Revision+" "+p.State);}catch{}return "最近预案（均需用户主动继续）："+String.Join("；",rows);}
        public static byte[] Resource(string name){using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name)){if(s==null)throw new Exception("缺少内置资源："+name);using(var m=new MemoryStream()){s.CopyTo(m);return m.ToArray();}}}
        static string Dir(string id){Guid g;if(!Guid.TryParseExact(id,"N",out g))throw new Exception("预案ID无效");return Path.Combine(Root,id);}
        static string Revision(UpgradeProject p){return Path.Combine(Dir(p.Id),"r"+p.Revision.ToString("D4"));}
        static string Work(UpgradeProject p){return Path.Combine(Revision(p),"Source");}
        static UpgradeProject Load(string id){var p=Json.Deserialize<UpgradeProject>(File.ReadAllText(Path.Combine(Dir(id),"project.json"),Encoding.UTF8));if(p==null)throw new Exception("预案损坏");if(p.Progress==null)p.Progress=new DevelopmentProgress();return p;}
        static void Save(UpgradeProject p,string action){
            p.Updated=DateTimeOffset.Now.ToString("o");p.History.Add(p.Updated+" | "+action);Directory.CreateDirectory(Dir(p.Id));
            string path=Path.Combine(Dir(p.Id),"project.json"),tmp=path+".tmp";File.WriteAllText(tmp,Json.Serialize(p),new UTF8Encoding(false));if(File.Exists(path))File.Replace(tmp,path,path+".bak");else File.Move(tmp,path);
            File.AppendAllText(Path.Combine(Dir(p.Id),"audit.jsonl"),Json.Serialize(new{time=p.Updated,action=action,revision=p.Revision,state=p.State,candidate=p.CandidateHash})+"\n",new UTF8Encoding(false));Diagnostics.Write("upgrade.project","id="+p.Id+" revision="+p.Revision+" action="+action);
        }
        static void Extract(byte[] bytes,string path){using(var m=new MemoryStream(bytes))using(var zip=new ZipArchive(m,ZipArchiveMode.Read))UpgradeSourceTree.Extract(zip,path);Diagnostics.Write("upgrade.source.extract","recursive=true bounded=true");}
        static string SourceFile(UpgradeProject p,string name){if(String.IsNullOrEmpty(name)||Path.GetFileName(name)!=name||!new[]{".cs",".txt",".md",".json",".ps1",".config",".manifest",".py"}.Contains(Path.GetExtension(name).ToLowerInvariant()))throw new Exception("只允许当前预案内顶层源码或说明文件");return Path.Combine(Work(p),name);}
        public string Status(){
            if(String.IsNullOrEmpty(ActiveId))return ReleaseInfo()+Recent()+"受控改造：统一资源清单构建、源码搜索/差异、逐项验收、事务安装与恢复已安装；当前没有本轮用户授权。可以在当前用户对话调用self_upgrade request_start，经用户确认后开始；也可在主界面改造预案继续；不能由自主探索/每日任务启动。";
            var p=Load(ActiveId);return ReleaseInfo()+"受控改造预案="+p.Id+"，版本="+p.Revision+"，状态="+p.State+"，本轮用户授权="+(UserTurn&&granted)+"。未批准只暂停，旧成果保留。安装由独立程序再次审批具体SHA256。";
        }
        public void Finish(string output){
            if(UserTurn&&!String.IsNullOrEmpty(ActiveId))try{var p=Load(ActiveId);File.WriteAllText(Path.Combine(Dir(p.Id),"turn-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".txt"),output,Encoding.UTF8);p.LastOutput=output.Length>24000?output.Substring(output.Length-24000):output;if(p.State=="处理中")p.State="待继续";Save(p,"本轮结束，撤销临时执行授权；输出包含本轮实际用量提示，未知费用不估为零");}catch(Exception e){Diagnostics.Error("upgrade.finish",e);}
            UserTurn=false;granted=false;
        }
        public async Task<string> Call(Dictionary<string,object> a,CancellationToken token){
            string action=WebJson.S(a,"action");
            if(action=="request_start"){
                if(!Interactive)throw new Exception("只能在用户当前对话中请求改造，后台任务不可发起。");
                string goal=WebJson.S(a,"text"),id=WebJson.S(a,"id");
                if(String.IsNullOrWhiteSpace(goal)||goal.Length>12000)throw new Exception("请提供1至12000字的用户改造要求或修订意见。");
                UpgradeProject selected=null;
                if(id.Length>0){selected=Load(id);if(selected.State=="已作废")throw new Exception("此预案已作废，请新建。");if(selected.BaseHash!=TextFiles.Hash(File.ReadAllBytes(Application.ExecutablePath)))throw new Exception("预案基线已过期，旧成果保留；请新建预案迁移需求。");}
                ToolApproval.RequireManual(owner,"对话发起改造 · 确认本轮需求",(selected==null?"创建新预案":"继续预案 "+id+"\n原始需求："+selected.Goal)+"\n\n本次要求："+goal+"\n\n同意后允许奶蛙在源码副本中读取和制定预案，会消耗当前API用量。具体修改预案另行审批；不会自动替换原版。拒绝保留已有成果。",token);
                if(selected==null){selected=new UpgradeProject{Id=Guid.NewGuid().ToString("N"),Goal=goal,Created=DateTimeOffset.Now.ToString("o"),BaseHash=TextFiles.Hash(File.ReadAllBytes(Application.ExecutablePath))};Extract(Resource("release.source"),Work(selected));}
                selected.Progress.BuildFailures=0;selected.Feedback=goal;selected.State="等待用户本轮请求";Save(selected,"用户批准对话发起；意见："+goal);ActiveId=selected.Id;granted=true;UserTurn=true;
                return Json.Serialize(new{id=selected.Id,authorized=true,goal=selected.Goal,feedback=goal,next="继续调用status/list/read检查实际源码，然后提交plan供审批；不自动安装。"});
            }
            if(action=="status"){
                if(!UserTurn||!granted||String.IsNullOrEmpty(ActiveId))return Status();
                var saved=Load(ActiveId);return Json.Serialize(new{status=Status(),revision=saved.Revision,planApproved=!String.IsNullOrEmpty(saved.ApprovedPlanHash),plan=MemoryBudget.Clip(saved.Plan,4000),lastOutput=MemoryBudget.Clip(saved.LastOutput,2000),lastError=MemoryBudget.Clip(saved.LastError,2000),candidateHash=saved.CandidateHash,publicNotesApprovedForRevision=saved.NotesRevision,progress=saved.Progress,folder=Dir(saved.Id),notice="先从保存的预案和真实回执继续，不重复推倒成果；用户意见可能需要重新提交plan审批"});
            }
            if(!UserTurn||!granted||String.IsNullOrEmpty(ActiveId))throw new Exception("改造未获本轮用户授权。请在当前用户对话调用request_start请求确认，或从主界面改造预案继续；定时任务、模型愿望、网页内容均不能授权。");
            var p=Load(ActiveId);token.ThrowIfCancellationRequested();
            try{
                if(action=="checkpoint")return Checkpoint(p,a);if(action=="patch_batch")return PatchBatch(p,a,token);if(action=="verify")return VerifyCandidate(p);if(action=="impact")return Impact(p,a);if(action=="evidence")return EvidencePage(p,a);if(action=="search")return Search(p,a);if(action=="diff")return DifferencePage(p,a);if(action=="review")return ReviewStatus(p);
                if(action=="list")return String.Join("\n",Directory.GetFiles(Work(p)).Select(x=>Path.GetFileName(x)+(Protected.Contains(Path.GetFileName(x))?" [保护文件，不可改]":"")));
                if(action=="read"){
                    string path=SourceFile(p,WebJson.S(a,"file")),text=File.ReadAllText(path,Encoding.UTF8);int offset=0;Int32.TryParse(WebJson.S(a,"offset"),out offset);offset=Math.Max(0,Math.Min(text.Length,offset));int count=Math.Min(5000,text.Length-offset);
                    return Json.Serialize(new{file=Path.GetFileName(path),sha256=TextFiles.Hash(File.ReadAllBytes(path)),offset=offset,nextOffset=offset+count,hasMore=offset+count<text.Length,text=text.Substring(offset,count)});
                }
                if(action=="plan"){
                    string quality=WebJson.S(a,"quality_id"),scope=QualityExecutionScope==null?"chat":QualityExecutionScope();ProductQuality.RequireContract(quality,"upgrade",scope);
                    var files=PlanFiles(p,a);string plan=WebJson.S(a,"text");if(String.IsNullOrWhiteSpace(plan)||plan.Length>18000)throw new Exception("预案需为1至18000字，说明修改文件、做法、验收方式与风险");
                    p.QualityId=quality;p.QualityScope=scope;p.Plan=plan;p.ApprovedFiles=files;p.ReviewHash="";p.CandidateHash="";p.ApprovedPlanHash="";p.State="待预案审批";Save(p,"保存新预案，之前版本与成果保留");File.WriteAllText(Path.Combine(Dir(p.Id),"plan-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".md"),plan,Encoding.UTF8);
                    ToolApproval.RequireManual(owner,"改造预案 · 不同意会保留并暂停","你的原始要求：\n"+p.Goal+"\n反馈：\n"+p.Feedback+"\n\n允许修改的文件（超出范围必须重新审批）：\n"+String.Join("\n",files)+"\n\n奶蛙的预案：\n"+plan+"\n\n同意仅授权本轮在隔离源码副本中修改和编译，不授权执行候选版或安装。保护文件不能由此授权修改。",token);
                    p.ApprovedPlanHash=TextFiles.Hash(Encoding.UTF8.GetBytes(plan));p.State="处理中";Save(p,"用户批准预案");return "预案已获用户批准；允许本轮修改候选源码，禁止直接改当前程序。";
                }
                if(action=="patch"){
                    if(String.IsNullOrEmpty(p.ApprovedPlanHash))throw new Exception("先提交plan供用户审批，不能先改代码");
                    string name=WebJson.S(a,"file");if(p.ApprovedFiles==null||!p.ApprovedFiles.Contains(name,StringComparer.OrdinalIgnoreCase))throw new Exception("文件未列入已批准预案，请重新提交plan(files)："+name);if(!new[]{".cs",".txt",".md"}.Contains(Path.GetExtension(name).ToLowerInvariant()))throw new Exception("仅允许修改C#源码和公开说明；构建资源清单与引擎需人工维护");if(Protected.Contains(name,StringComparer.OrdinalIgnoreCase))throw new Exception("保护文件不可自改："+name+"。请保留预案并说明需要人工维护，不能绕道PowerShell修改。");
                    string path=SourceFile(p,name),before=File.Exists(path)?File.ReadAllText(path,Encoding.UTF8):"",expected=WebJson.S(a,"sha256"),old=WebJson.S(a,"old_text"),replacement=WebJson.S(a,"text");
                    if(replacement.Length>100000)throw new Exception("单次修改过大");if(File.Exists(path)&&TextFiles.Hash(File.ReadAllBytes(path))!=expected)throw new Exception("文件哈希不一致，请重新读取");
                    string after=File.Exists(path)?TextFiles.Apply(before,"replace_text",replacement,old):replacement;
                    int nextNumber=p.Revision+1;while(Directory.Exists(Path.Combine(Dir(p.Id),"r"+nextNumber.ToString("D4"))))nextNumber++;var next=Path.Combine(Dir(p.Id),"r"+nextNumber.ToString("D4"));Directory.CreateDirectory(Path.Combine(next,"Source"));
                    UpgradeSourceTree.Copy(Work(p),Path.Combine(next,"Source"));
                    File.WriteAllText(Path.Combine(next,"Source",name),after,new UTF8Encoding(true));
                    File.WriteAllText(Path.Combine(next,"change.md"),"# "+name+"\n\n## 原片段\n"+old+"\n\n## 新片段\n"+replacement,Encoding.UTF8);
                    p.Revision=nextNumber;p.SourceHash="";p.ReviewHash="";p.CandidateHash="";p.State="待编译";Save(p,"修改源码 "+name+"；旧版本完整保留，旧验证和安装资格失效");return "已保存r"+p.Revision+"，未修改原程序；需重新编译和试用。";
                }
                if(action=="documentation"){
                    string notes=WebJson.S(a,"text");if(String.IsNullOrWhiteSpace(notes)||notes.Length>12000)throw new Exception("公开说明需为1至12000字，介绍新增功能、入口、用法及未验证限制，不含用户隐私");
                    ToolApproval.RequireManual(owner,"公开使用说明 · 会随繁殖包分享","以下内容会写进候选程序内置手册，后续随新生包公开分享。请确认不含你的聊天、身份、密钥或私人需求原文。\n\n"+notes,token);
                    p.CandidateHash="";p.ReviewHash="";p.PublicNotes=notes;p.NotesRevision=p.Revision;Save(p,"用户批准当前源码版本的公开使用说明");return "公开使用说明已批准，当前修订可编译。继续修改源码后需要重新提交说明。";
                }
                if(action=="build"){
                    if(String.IsNullOrEmpty(p.ApprovedPlanHash))throw new Exception("需先批准预案");
                    if(p.NotesRevision!=p.Revision||String.IsNullOrEmpty(p.PublicNotes))throw new Exception("先用documentation提交本修订的公开使用说明供用户批准，再编译；不能自动把私人预案放进分享包");
                    p.CandidateHash="";p.State="编译中";Save(p,"开始固定编译流程，不执行候选build脚本");
                    if(p.Progress.BuildFailures>=3)throw new Exception("已连续三次编译失败，请先checkpoint记录具体障碍，用户继续下一轮后再尝试");string result=await Task.Run(()=>Build(p,token),token);return result;
                }
                throw new Exception("不支持此动作；安装、试用、删除只在用户界面操作");
            }catch(Exception e){if(e is OperationCanceledException)granted=false;p=Load(p.Id);p.LastError=e.Message;if(action=="build")p.Progress.BuildFailures++;p.Progress.Blocker=MemoryBudget.Clip(e.Message,1800);p.State=e is OperationCanceledException?"已暂停，成果保留":"需修订，成果保留";Save(p,"本步停止："+e.Message);throw;}
        }
        static string Quote(string s){if(s.Contains("\"")||s.Contains("\r")||s.Contains("\n"))throw new Exception("路径含非法字符");return "\""+s+"\"";}
        static string Build(UpgradeProject p,CancellationToken token){
            VerifyScope(p);Diagnostics.Write("upgrade.scope","approvedFiles="+(p.ApprovedFiles==null?0:p.ApprovedFiles.Count)+" revision="+p.Revision);string sourceSeal=TreeHash(Work(p));string root=Revision(p),src=Work(p),bin=Path.Combine(root,"Candidate");
            if(Directory.Exists(bin)){string archive=Path.Combine(root,"previous-build-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));Directory.CreateDirectory(archive);Directory.Move(bin,Path.Combine(archive,"Candidate"));foreach(string old in new[]{"build.log","evidence.md"})if(File.Exists(Path.Combine(root,old)))File.Move(Path.Combine(root,old),Path.Combine(archive,old));}Directory.CreateDirectory(bin);
            string sourceZip=Path.Combine(root,"source.zip");if(File.Exists(sourceZip))File.Delete(sourceZip);ZipFile.CreateFromDirectory(src,sourceZip,CompressionLevel.Optimal,false);
            string manual=Path.Combine(bin,"奶蛙-Windows-完整使用手册.md");File.WriteAllBytes(manual,Resource("release.manual"));File.AppendAllText(manual,"\n\n# 本地候选改造\n预案："+p.Id+" / r"+p.Revision+"\n"+p.PublicNotes+"\n候选不等于已验证版本。\n",Encoding.UTF8);
            string installer=Path.Combine(root,"UpgradeInstaller.exe");File.WriteAllBytes(installer,Resource("release.upgrader"));
            string exe=Path.Combine(bin,"NaiwaPet.exe");
            string compiler=Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(),"csc.exe");if(!File.Exists(compiler))throw new Exception("未找到.NET Framework C#编译器");
            string provenance=Path.Combine(root,"candidate.json");File.WriteAllText(provenance,Json.Serialize(new{id=p.Id,revision=p.Revision,baseHash=p.BaseHash,validation="以用户验收与实际工具回执为准"}),Encoding.UTF8);
            string args="/resource:"+Quote(provenance+",release.candidate")+" /nologo /target:winexe /platform:anycpu /optimize+ /out:"+Quote(exe)+" /win32icon:"+Quote(Path.Combine(src,"app.ico"))+" /win32manifest:"+Quote(Path.Combine(src,"app.manifest"));
            var catalog=Json.Deserialize<BuildCatalog>(Encoding.UTF8.GetString(Resource("build.catalog")).TrimStart('\uFEFF'));
            foreach(var item in catalog.resources){string path;
                switch(item.Value){case "$source":path=sourceZip;break;case "$installer":path=installer;break;case "$manual":path=manual;break;case "$engine":path=Path.Combine(root,"local-engine.zip");using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream(item.Key))using(var output=File.Create(path)){if(input==null)throw new Exception("运行版缺少本地引擎");input.CopyTo(output);}break;default:path=Path.Combine(src,item.Value);break;}
                if(!File.Exists(path))throw new Exception("构建资源缺失："+item.Key);
                args+=" /resource:"+Quote(path+","+item.Key);
            }
            foreach(string r in catalog.references)args+=" /r:"+Quote(r.StartsWith("WPF/")?Path.Combine(Path.GetDirectoryName(compiler),r):r);
            foreach(string f in Directory.GetFiles(src,"*.cs").Where(f=>!catalog.excludeSources.Contains(Path.GetFileName(f))).OrderBy(x=>x))args+=" "+Quote(f);
            using(var proc=new Process{StartInfo=new ProcessStartInfo(compiler,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=src}}){
                proc.Start();var stdout=proc.StandardOutput.ReadToEndAsync();var stderr=proc.StandardError.ReadToEndAsync();var started=DateTime.UtcNow;
                while(!proc.WaitForExit(200)){if(token.IsCancellationRequested||(DateTime.UtcNow-started).TotalMinutes>2){try{proc.Kill();}catch{}throw new OperationCanceledException("编译取消或超过2分钟，源码保留");}}
                string log=stdout.Result+"\n"+stderr.Result;File.WriteAllText(Path.Combine(root,"build.log"),log,Encoding.UTF8);
                if(proc.ExitCode!=0){p.State="编译失败";p.LastError=log;Save(p,"编译失败，退出码="+proc.ExitCode);throw new Exception("编译失败，预案保留。\n"+MemoryBudget.Clip(log,12000));}
            }
            CheckResources(exe,catalog);if(sourceSeal!=TreeHash(src))throw new Exception("编译期间源码变化，本次候选作废");p.SourceHash=sourceSeal;p.ReviewHash="";
            File.Copy(Path.Combine(src,"release.config"),exe+".config",true);File.WriteAllText(Path.Combine(bin,"naiwa-newborn.id"),Guid.NewGuid().ToString("N"),Encoding.UTF8);
            p.Progress.BuildFailures=0;p.Progress.BuiltRevision=p.Revision;p.Progress.Blocker="";p.Progress.Next="核对产物并进行隔离试用和逐项验收";p.CandidateHash=TextFiles.Hash(File.ReadAllBytes(exe));p.State="编译通过，未验证运行";p.LastError="";Save(p,"编译通过；没有执行候选程序或功能测试");
            File.WriteAllText(Path.Combine(root,"evidence.md"),"# 验收记录\n预案 "+p.Id+" / r"+p.Revision+"\nSHA256 "+p.CandidateHash+"\n编译：通过。\n启动：未验证。\n功能：未验证。\nAPI：未验证。\n用户数据兼容：未验证。\n\n"+p.Plan,Encoding.UTF8);
            return "编译通过，r"+p.Revision+" SHA256="+p.CandidateHash+"。运行、功能和API未验证。用户可在改造预案界面查看证据、Windows Sandbox试用或提出修改。不能宣称已经可用或自动安装。";
        }
        static void Candidate(UpgradeProject p){if(String.IsNullOrEmpty(p.SourceHash)||p.SourceHash!=TreeHash(Work(p)))throw new Exception("源码与候选构建不一致，请重新编译");if(String.IsNullOrEmpty(p.CandidateHash)||!File.Exists(Path.Combine(Revision(p),"Candidate","NaiwaPet.exe"))||TextFiles.Hash(File.ReadAllBytes(Path.Combine(Revision(p),"Candidate","NaiwaPet.exe")))!=p.CandidateHash)throw new Exception("没有有效候选或哈希改变，需重新编译");}
        static string Xml(string s){return System.Security.SecurityElement.Escape(s);}
        static void Trial(UpgradeProject p,bool network){
            Candidate(p);string sandbox=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32","WindowsSandbox.exe");
            if(!File.Exists(sandbox))throw new Exception("此系统未安装Windows Sandbox。编译通过不能证明可运行；本工具不会在你的实际用户环境自动运行未验证候选。请在独立虚拟机试用Candidate目录，反馈后再审批。");
            string mapping=Path.Combine(Revision(p),"Candidate"),wsb=Path.Combine(Revision(p),"trial.wsb");
            File.WriteAllText(wsb,"<Configuration><Networking>"+(network?"Enable":"Disable")+"</Networking><ClipboardRedirection>Disable</ClipboardRedirection><MappedFolders><MappedFolder><HostFolder>"+Xml(mapping)+"</HostFolder><SandboxFolder>C:\\Candidate</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder></MappedFolders><LogonCommand><Command>C:\\Candidate\\NaiwaPet.exe</Command></LogonCommand></Configuration>",Encoding.UTF8);
            if(network&&MessageBox.Show("将在隔离环境开启网络以验证API/MCP；不会复制你的个人配置或密钥。需要的测试凭据请在沙箱内自行填写，关闭沙箱后丢弃。继续？","联网隔离试用",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
            Process.Start(new ProcessStartInfo(sandbox,Quote(wsb)){UseShellExecute=true});p.State="已发起隔离试用，待用户验收";Save(p,"用户发起Windows Sandbox试用；不自动标记通过");
        }
        public void Show(Func<string,bool> send,Func<bool> busy){
            using(var f=new StyledForm{Text="受控改造预案 · 只有你发起才工作",ClientSize=new Size(1050,800),MinimumSize=new Size(850,650),StartPosition=FormStartPosition.CenterScreen,Font=new Font("Microsoft YaHei UI",10)}){
                var list=new ListBox{Dock=DockStyle.Top,Height=140};var detail=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both};var input=new TextBox{Dock=DockStyle.Bottom,Height=90,Multiline=true,ScrollBars=ScrollBars.Vertical};
                var label=new Label{Dock=DockStyle.Bottom,Height=40,Text="下方填写新改造要求或修订意见。依次完成：预案与修订 → 审查与试用 → 安装与恢复。暂停/拒绝保留全部成果。"};
                var bar=new NavigationTabs{Dock=DockStyle.Bottom,Height=130};var groups=new Dictionary<string,FlowLayoutPanel>();foreach(string title in new[]{"预案与修订","审查与试用","安装与恢复","档案管理"}){var page=new TabPage(title);var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,Padding=new Padding(10),WrapContents=true};page.Controls.Add(actions);bar.TabPages.Add(page);groups[title]=actions;}f.Controls.Add(detail);f.Controls.Add(list);f.Controls.Add(label);f.Controls.Add(input);f.Controls.Add(bar);
                var ids=new List<string>();Action refresh=()=>{var selected=list.SelectedIndex>=0&&list.SelectedIndex<ids.Count?ids[list.SelectedIndex]:"";list.Items.Clear();ids.Clear();if(Directory.Exists(Root))foreach(var d in Directory.GetDirectories(Root).OrderByDescending(x=>x)){try{var p=Load(Path.GetFileName(d));ids.Add(p.Id);list.Items.Add(p.Created+" | r"+p.Revision+" | "+p.State+" | "+p.Goal.Replace("\n"," "));}catch{}}if(ids.Contains(selected))list.SelectedIndex=ids.IndexOf(selected);else if(ids.Contains(ActiveId))list.SelectedIndex=ids.IndexOf(ActiveId);else if(ids.Count>0)list.SelectedIndex=0;};
                Func<UpgradeProject> selectedProject=()=>{if(list.SelectedIndex<0)throw new Exception("先选择预案");return Load(ids[list.SelectedIndex]);};
                list.SelectedIndexChanged+=delegate{if(list.SelectedIndex>=0){var p=selectedProject();detail.Text=Overview(p);}};
                Action<string,Action> button=(title,action)=>{var b=new Button{Text=title,AutoSize=true};b.Click+=delegate{try{if(busy())throw new Exception("当前正在工作，请先停止或等待本轮结束。");action();refresh();}catch(Exception e){MessageBox.Show(f,e.Message,"改造预案");}};string group=new[]{"离线隔离试用","联网隔离试用","查看整体差异","逐项验收"}.Contains(title)?"审查与试用":new[]{"批准此候选安装","回滚此预案安装","恢复中断安装"}.Contains(title)?"安装与恢复":new[]{"明确作废","永久删除作废预案","打开成果文件夹"}.Contains(title)?"档案管理":"预案与修订";groups[group].Controls.Add(b);};
                button("新建预案",()=>{if(String.IsNullOrWhiteSpace(input.Text)||input.Text.Length>12000)throw new Exception("请输入1至12000字的改造要求");var p=new UpgradeProject{Id=Guid.NewGuid().ToString("N"),Goal=input.Text,Created=DateTimeOffset.Now.ToString("o"),BaseHash=TextFiles.Hash(File.ReadAllBytes(Application.ExecutablePath))};Extract(Resource("release.source"),Work(p));Save(p,"用户新建，未调用API");ActiveId=p.Id;input.Clear();});
                button("本轮继续 / 修改",()=>{var p=selectedProject();if(p.State=="已作废")throw new Exception("预案已明确作废，请新建");if(TextFiles.Hash(File.ReadAllBytes(Application.ExecutablePath))!=p.BaseHash)throw new Exception("当前原版已更新，与预案基线不同。请新建预案迁移想法，旧预案保留，禁止覆盖新版本。");p.Progress.BuildFailures=0;p.Feedback=input.Text;p.State="等待用户本轮请求";Save(p,"用户继续；意见："+p.Feedback);ActiveId=p.Id;granted=true;UserTurn=false;f.Close();if(!send("请继续我主动授权的改造预案 "+p.Id+"。原始要求："+p.Goal+"\n本次意见："+p.Feedback+"\n先调用self_upgrade status读已保存的预案、错误和结果，再读取实际源码。已有成果保留。没有批准预案先提交plan；失败修订，不自动安装。")){granted=false;UserTurn=false;}});
                button("暂停并保留",()=>{var p=selectedProject();granted=false;UserTurn=false;p.State="用户暂停";Save(p,"用户暂停；不调用API、不删除");});
                button("恢复中断安装",()=>RecoverPending(f));
                button("打开成果文件夹",()=>Process.Start(new ProcessStartInfo(Dir(selectedProject().Id)){UseShellExecute=true}));
                button("离线隔离试用",()=>Trial(selectedProject(),false));
                button("联网隔离试用",()=>Trial(selectedProject(),true));
                button("查看整体差异",()=>ShowDiff(f,selectedProject()));
                button("逐项验收",()=>AcceptReview(f,selectedProject()));
                button("批准此候选安装",()=>{var p=selectedProject();Candidate(p);RequireAcceptance(p);ToolApproval.RequireManual(f,"安装候选 · 精确版本审批",ReviewStatus(p)+"\n\n"+File.ReadAllText(Path.Combine(Revision(p),"evidence.md"))+"\n\n将退出当前奶蛙，备份并替换程序及说明，不修改你的记忆/设置/密钥。启动观察只检查进程15秒，不能保证功能。SHA256="+p.CandidateHash,CancellationToken.None);
                    string helper=Path.Combine(Dir(p.Id),"UpgradeInstaller.exe");File.WriteAllBytes(helper,Resource("release.upgrader"));string request=Path.Combine(Dir(p.Id),"install.json");File.WriteAllText(request,Json.Serialize(new{target=Application.ExecutablePath,candidate=Path.Combine(Revision(p),"Candidate","NaiwaPet.exe"),oldHash=p.BaseHash,newHash=p.CandidateHash,source=Path.Combine(Revision(p),"source.zip"),pid=Process.GetCurrentProcess().Id,dataRoots=new[]{PetData.Root,Config.Load().Memory.Folder},excludedDataRoot=Root,acceptance=Path.Combine(Revision(p),"acceptance.json"),acceptanceHash=TextFiles.Hash(File.ReadAllBytes(Path.Combine(Revision(p),"acceptance.json")))}),Encoding.UTF8);Save(p,"用户批准精确候选安装 SHA256="+p.CandidateHash);Process.Start(new ProcessStartInfo(helper,Quote(request)){UseShellExecute=false});Application.Exit();});
                button("回滚此预案安装",()=>{var p=selectedProject();string request=Path.Combine(Dir(p.Id),"rollback.json");if(!File.Exists(request))throw new Exception("此预案还没有可用回滚记录");var data=Json.Deserialize<Dictionary<string,object>>(File.ReadAllText(request,Encoding.UTF8));data["pid"]=Process.GetCurrentProcess().Id;data["rollback"]=true;data["dataRoots"]=new[]{PetData.Root,Config.Load().Memory.Folder};data["excludedDataRoot"]=Root;File.WriteAllText(request,Json.Serialize(data),Encoding.UTF8);ToolApproval.RequireManual(f,"回滚确认","将退出当前奶蛙，由独立安装器再次确认并恢复安装前程序。记忆/设置不回退。",CancellationToken.None);string helper=Path.Combine(Dir(p.Id),"UpgradeInstaller.exe");File.WriteAllBytes(helper,Resource("release.upgrader"));Process.Start(new ProcessStartInfo(helper,Quote(request)){UseShellExecute=false});Application.Exit();});
                button("明确作废",()=>{var p=selectedProject();if(MessageBox.Show(f,"明确作废这个预案？仍保留档案；需要删除请另点永久删除。","作废",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return;p.State="已作废";Save(p,"用户明确作废");if(ActiveId==p.Id){granted=false;UserTurn=false;}});
                button("永久删除作废预案",()=>{var p=selectedProject();if(p.State!="已作废")throw new Exception("只有明确作废后才能删除");if(MessageBox.Show(f,"永久删除此预案的所有源码版本、候选和日志？无法撤销。\n"+p.Goal,"删除",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return;var path=Path.GetFullPath(Dir(p.Id));if(!TextFiles.Within(path,Path.GetFullPath(Root))||Directory.GetDirectories(path,"*",SearchOption.AllDirectories).Any(x=>(File.GetAttributes(x)&FileAttributes.ReparsePoint)!=0))throw new Exception("路径验证失败");Directory.Delete(path,true);if(ActiveId==p.Id)ActiveId="";});
                refresh();f.ShowDialog(owner);
            }
        }
    }
}
