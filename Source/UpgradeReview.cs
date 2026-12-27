using System;
using System.Collections.Generic;
using System.Drawing;
using System.Diagnostics;
using System.Threading;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
namespace Naiwa {
    sealed class BuildCatalog {public int version=1;public Dictionary<string,string> resources=new Dictionary<string,string>();public string[] references=new string[0],excludeSources=new string[0];}
    sealed class UpgradeCheck {public string Area="",Result="未验证",Evidence="";}
    sealed class UpgradeAcceptance {public string CandidateHash="",SourceHash="",Time="";public int Revision;public bool DiffReviewed;public List<UpgradeCheck> Checks=new List<UpgradeCheck>();}
    sealed partial class UpgradeManager {
        static readonly string[] CheckAreas={"启动与界面","本次修改目标","原有功能回归","个人数据与记忆兼容","能力自检与对话调用","日志与手册分享","API与MCP"};
        static string FileHash(string path){using(var sha=SHA256.Create())using(var stream=File.OpenRead(path))return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();}
        static string TreeHash(string path){return UpgradeSourceTree.Seal(path);}
        static List<string> PlanFiles(UpgradeProject p,Dictionary<string,object> args){object value;
            if(!args.TryGetValue("files",out value)||!(value is System.Collections.IEnumerable)||value is string)throw new Exception("plan必须提供files数组，列明这次允许修改的文件；包括自检、日志、手册涉及的文件。");
            var files=((System.Collections.IEnumerable)value).Cast<object>().Select(Convert.ToString).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if(files.Count<1||files.Count>40)throw new Exception("一次预案需列出1至40个文件；大改造应拆分为可验收阶段");
            foreach(var file in files){SourceFile(p,file);if(Protected.Contains(file,StringComparer.OrdinalIgnoreCase)||!new[]{".cs",".txt",".md"}.Contains(Path.GetExtension(file).ToLowerInvariant()))throw new Exception("文件需要人工维护，不能由候选修改："+file);}
            return files;
        }
        static void VerifyScope(UpgradeProject p){
            if(p.BaseHash!=FileHash(Application.ExecutablePath))throw new Exception("运行版已变化，需重新建立预案基线");
            TreeHash(Work(p));var remaining=new HashSet<string>(UpgradeSourceTree.Files(Work(p)).Select(x=>UpgradeSourceTree.Relative(Work(p),x)),StringComparer.OrdinalIgnoreCase);
            using(var stream=new MemoryStream(Resource("release.source")))using(var zip=new ZipArchive(stream,ZipArchiveMode.Read))foreach(var entry in zip.Entries){
                if(entry.FullName.Replace('\\','/').EndsWith("/"))continue;string name=UpgradeSourceTree.Name(entry.FullName);string path=Path.Combine(Work(p),name);remaining.Remove(name);
                if(!File.Exists(path))throw new Exception("不支持删除源码："+name);
                string original;using(var data=entry.Open())using(var sha=SHA256.Create())original=BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant();
                if(original!=FileHash(path)&&(name.Contains("/")||Protected.Contains(name,StringComparer.OrdinalIgnoreCase)||p.ApprovedFiles==null||!p.ApprovedFiles.Contains(name,StringComparer.OrdinalIgnoreCase)))throw new Exception("发现未获批准或受保护的修改："+name);
            }
            foreach(var name in remaining)if(name.Contains("/")||p.ApprovedFiles==null||!p.ApprovedFiles.Contains(name,StringComparer.OrdinalIgnoreCase)||!new[]{".cs",".txt",".md"}.Contains(Path.GetExtension(name).ToLowerInvariant()))throw new Exception("发现未批准的新文件："+name);
        }
        static void CheckResources(string exe,BuildCatalog catalog){
            var assembly=Assembly.ReflectionOnlyLoad(File.ReadAllBytes(exe));var names=assembly.GetManifestResourceNames();
            foreach(var name in catalog.resources.Keys){if(!names.Contains(name))throw new Exception("候选缺少必需资源："+name);using(var stream=assembly.GetManifestResourceStream(name))if(stream==null||stream.Length==0)throw new Exception("候选资源为空："+name);}
            Diagnostics.Write("upgrade.resources","required="+catalog.resources.Count+" complete=true runtimeVerified=false");
        }
        static int Offset(Dictionary<string,object> args){int n;Int32.TryParse(WebJson.S(args,"offset"),out n);return Math.Max(0,n);}
        static string Search(UpgradeProject p,Dictionary<string,object> args){string query=WebJson.S(args,"text");if(String.IsNullOrWhiteSpace(query)||query.Length>200)throw new Exception("搜索词长度1至200字符；按字面匹配，不执行正则");
            var matches=new List<object>();int found=0,offset=Offset(args);bool more=false;
            foreach(var file in Directory.GetFiles(Work(p)).OrderBy(x=>x)){
                if(!new[]{".cs",".md",".txt",".json",".ps1",".py"}.Contains(Path.GetExtension(file).ToLowerInvariant()))continue;
                string filter=WebJson.S(args,"file");if(filter.Length>0&&!Path.GetFileName(file).Equals(filter,StringComparison.OrdinalIgnoreCase))continue;
                int line=0;foreach(string content in File.ReadLines(file,Encoding.UTF8)){line++;if(content.IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)continue;
                    if(found++<offset)continue;if(matches.Count>=12){more=true;break;}matches.Add(new{file=Path.GetFileName(file),line=line,text=MemoryBudget.Clip(content,300)});
                }if(more)break;
            }
            return Json.Serialize(new{matches=matches,nextOffset=offset+matches.Count,hasMore=more,notice="字面搜索；命中行可能截短，用read读取完整上下文。"});
        }
        static string Difference(UpgradeProject p){
            string baseline=Path.Combine(Dir(p.Id),"r0000","Source");var result=new StringBuilder();
            foreach(string file in Directory.GetFiles(Work(p)).OrderBy(x=>x)){
                string name=Path.GetFileName(file),old=Path.Combine(baseline,name);if(File.Exists(old)&&FileHash(old)==FileHash(file))continue;
                result.AppendLine("\n=== "+name+" ===").AppendLine("基线："+(File.Exists(old)?FileHash(old):"新增")).AppendLine("当前："+FileHash(file));
                if(!new[]{".cs",".txt",".md"}.Contains(Path.GetExtension(file).ToLowerInvariant())){result.AppendLine("资源内容变化，不能以文本显示。");continue;}
                var before=File.Exists(old)?File.ReadAllLines(old,Encoding.UTF8):new string[0];var after=File.ReadAllLines(file,Encoding.UTF8);int prefix=0,suffix=0;
                while(prefix<before.Length&&prefix<after.Length&&before[prefix]==after[prefix])prefix++;
                while(suffix<before.Length-prefix&&suffix<after.Length-prefix&&before[before.Length-suffix-1]==after[after.Length-suffix-1])suffix++;
                result.AppendLine("共同前缀 "+prefix+" 行，共同后缀 "+suffix+" 行；以下为中间完整变更范围（包含未改上下文）。");
                for(int i=prefix;i<before.Length-suffix;i++)result.AppendLine("- "+(i+1)+": "+before[i]);
                for(int i=prefix;i<after.Length-suffix;i++)result.AppendLine("+ "+(i+1)+": "+after[i]);
            }
            return result.Length==0?"与基线相同，没有源码修改。":result.ToString();
        }
        static string DifferencePage(UpgradeProject p,Dictionary<string,object> args){string all=Difference(p);int offset=Math.Min(Offset(args),all.Length),n=Math.Min(5000,all.Length-offset);return Json.Serialize(new{revision=p.Revision,sourceHash=TreeHash(Work(p)),text=all.Substring(offset,n),nextOffset=offset+n,hasMore=offset+n<all.Length});}
        static void ShowDiff(Form owner,UpgradeProject p){using(var view=new StyledForm{Text="整体差异 · r"+p.Revision,Size=new Size(1000,750),MinimumSize=new Size(700,500),StartPosition=FormStartPosition.CenterParent}){view.Controls.Add(new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,WordWrap=false,ScrollBars=ScrollBars.Both,Text=Difference(p).Replace("\n","\r\n")});view.ShowDialog(owner);}}
        static string EvidencePage(UpgradeProject p,Dictionary<string,object> args){string name=WebJson.S(args,"file");if(!new[]{"build.log","evidence.md","acceptance.json"}.Contains(name))throw new Exception("证据文件只支持build.log/evidence.md/acceptance.json");string path=Path.Combine(Revision(p),name);if(!File.Exists(path))return "该修订尚无此证据";string text=File.ReadAllText(path,Encoding.UTF8);int start=Math.Min(Offset(args),text.Length),count=Math.Min(5000,text.Length-start);return Json.Serialize(new{text=text.Substring(start,count),nextOffset=start+count,hasMore=start+count<text.Length});}
        static void RecoverPending(Form owner){string root=Path.Combine(Path.GetDirectoryName(Application.ExecutablePath),"Backup");if(!Directory.Exists(root))throw new Exception("没有安装备份");string record=null;
            foreach(var dir in Directory.GetDirectories(root,"controlled-upgrade-*").OrderByDescending(x=>x)){string path=Path.Combine(dir,"transaction.json");if(!File.Exists(path))continue;var data=Json.Deserialize<Dictionary<string,object>>(File.ReadAllText(path,Encoding.UTF8));if(new[]{"applying","installed","recovery_required"}.Contains(WebJson.S(data,"phase"))){record=path;break;}}
            if(record==null)throw new Exception("没有待恢复的中断安装");
            ToolApproval.RequireManual(owner,"恢复中断安装","将正常退出奶蛙并恢复该事务之前的程序、源码与分享包。个人记忆不会自动回退。\n"+record,CancellationToken.None);
            string helper=Path.Combine(Root,"RecoveryInstaller.exe");Directory.CreateDirectory(Root);File.WriteAllBytes(helper,Resource("release.upgrader"));Process.Start(new ProcessStartInfo(helper,"--recover "+Quote(record)+" "+System.Diagnostics.Process.GetCurrentProcess().Id){UseShellExecute=false});Application.Exit();
        }
        static string Impact(UpgradeProject p,Dictionary<string,object> args){string file=WebJson.S(args,"file");SourceFile(p,file);string query=WebJson.S(args,"text");if(String.IsNullOrWhiteSpace(query))query=Path.GetFileNameWithoutExtension(file);var searchArgs=new Dictionary<string,object>{{"text",query},{"offset",Offset(args)}};return Json.Serialize(new{file=file,symbol=query,references=Search(p,searchArgs),requiredReview=new[]{"调用方与配置兼容","对话工具与inspect_self","日志与错误处理","公开手册及分享资源","个人数据读写与回退"},notice="字面引用检索，不是完整C#语义分析；反射、动态调用和字符串拼接需另外核查。"});}
        static string Overview(UpgradeProject p){return "目标\r\n"+p.Goal+"\r\n\r\n状态："+p.State+"  修订："+p.Revision+"\r\n允许修改："+String.Join("、",p.ApprovedFiles??new List<string>())+"\r\n\r\n预案\r\n"+p.Plan+"\r\n\r\n最近错误\r\n"+p.LastError+"\r\n\r\n开发进度（跨接口）\r\n下一步："+p.Progress.Next+"\r\n阻碍："+p.Progress.Blocker+"\r\n"+String.Join("\r\n",p.Progress.Steps.Select(x=>x.State+" · "+x.Task))+"\r\n\r\n验收\r\n"+ReviewStatus(p)+"\r\n\r\n目录："+Dir(p.Id);}
        static string ReviewStatus(UpgradeProject p){string path=Path.Combine(Revision(p),"acceptance.json");if(!File.Exists(path))return "未验收：编译不代表功能通过。";try{var review=Json.Deserialize<UpgradeAcceptance>(File.ReadAllText(path,Encoding.UTF8));return "验收与当前候选匹配："+(review.CandidateHash==p.CandidateHash&&review.SourceHash==p.SourceHash)+"\n"+String.Join("\n",review.Checks.Select(x=>x.Area+"："+x.Result+"；"+x.Evidence));}catch{return "验收记录不可读，不能安装";}}
        static void RequireAcceptance(UpgradeProject p){Candidate(p);ProductQuality.RequireUpgrade(p.QualityId,Path.Combine(Revision(p),"Candidate","NaiwaPet.exe"),p.SourceHash);string path=Path.Combine(Revision(p),"acceptance.json");if(!File.Exists(path)||String.IsNullOrEmpty(p.ReviewHash)||FileHash(path)!=p.ReviewHash)throw new Exception("请先完成当前候选的逐项验收");
            var review=Json.Deserialize<UpgradeAcceptance>(File.ReadAllText(path,Encoding.UTF8));
            if(review.Revision!=p.Revision||review.CandidateHash!=p.CandidateHash||review.SourceHash!=p.SourceHash||!review.DiffReviewed)throw new Exception("验收版本不匹配或整体差异未确认");
            foreach(string area in CheckAreas){var checks=review.Checks.Where(x=>x.Area==area).ToArray();if(checks.Length!=1||String.IsNullOrWhiteSpace(checks[0].Evidence)||!(checks[0].Result=="通过"||(area=="API与MCP"&&checks[0].Result=="不适用")))throw new Exception("尚未通过："+area+"。失败或未验证不能安装；API不适用需说明理由。");}
        }
        static void AcceptReview(Form owner,UpgradeProject p){Candidate(p);if(String.IsNullOrEmpty(p.QualityId))throw new Exception("旧预案需先补充product_quality质量约定并重新提交plan");ProductQuality.BindUpgrade(p.QualityId,p.QualityScope,Path.Combine(Revision(p),"Candidate","NaiwaPet.exe"),p.SourceHash,Difference(p));ProductQuality.Review(owner,p.QualityId,p.QualityScope,null,CancellationToken.None);
            using(var form=new StyledForm{Text="当前候选逐项验收 · r"+p.Revision,ClientSize=new Size(900,740),MinimumSize=new Size(760,600),StartPosition=FormStartPosition.CenterParent}){
                var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(16)};root.RowStyles.Add(new RowStyle(SizeType.AutoSize));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                root.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(820,0),Text="请记录实际观察结果。默认全部未验证；失败不会被当作通过。数据兼容请在独立副本中检查，不能用原始记忆试错。\n候选 SHA256："+p.CandidateHash},0,0);
                var rows=new TableLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,ColumnCount=3};rows.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,155));rows.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,125));rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));var states=new List<ComboBox>();var notes=new List<TextBox>();
                for(int i=0;i<CheckAreas.Length;i++){rows.RowStyles.Add(new RowStyle(SizeType.Absolute,72));rows.Controls.Add(new Label{Text=CheckAreas[i],AutoSize=true,Margin=new Padding(3,12,3,3)},0,i);var choice=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Top};choice.Items.AddRange(new object[]{"未验证","通过","失败","不适用"});choice.SelectedIndex=0;var note=new TextBox{Multiline=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical};rows.Controls.Add(choice,1,i);rows.Controls.Add(note,2,i);states.Add(choice);notes.Add(note);}
                string prior=Path.Combine(Revision(p),"acceptance.json");if(File.Exists(prior))try{var r=Json.Deserialize<UpgradeAcceptance>(File.ReadAllText(prior,Encoding.UTF8));if(r.CandidateHash==p.CandidateHash&&r.SourceHash==p.SourceHash)for(int i=0;i<CheckAreas.Length;i++){var item=r.Checks.FirstOrDefault(x=>x.Area==CheckAreas[i]);if(item!=null){states[i].SelectedItem=item.Result;notes[i].Text=item.Evidence;}}}catch{}
                root.Controls.Add(rows,0,1);var footer=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill};var checkedDiff=new CheckBox{Text="已查看当前整体差异并确认修改范围",AutoSize=true};if(File.Exists(prior))try{var priorReview=Json.Deserialize<UpgradeAcceptance>(File.ReadAllText(prior,Encoding.UTF8));checkedDiff.Checked=priorReview.CandidateHash==p.CandidateHash&&priorReview.SourceHash==p.SourceHash&&priorReview.DiffReviewed;}catch{}var show=new Button{Text="查看差异",AutoSize=true};show.Click+=delegate{ShowDiff(form,p);};var save=new Button{Text="保存验收",AutoSize=true};save.Click+=delegate{try{Candidate(p);var r=new UpgradeAcceptance{Revision=p.Revision,CandidateHash=p.CandidateHash,SourceHash=p.SourceHash,DiffReviewed=checkedDiff.Checked,Time=DateTimeOffset.Now.ToString("o")};for(int i=0;i<CheckAreas.Length;i++){if(notes[i].Text.Length>4000)throw new Exception("单项说明最多4000字");r.Checks.Add(new UpgradeCheck{Area=CheckAreas[i],Result=Convert.ToString(states[i].SelectedItem),Evidence=notes[i].Text.Trim()});}string tmp=prior+".tmp";File.WriteAllText(tmp,Json.Serialize(r),new UTF8Encoding(false));if(File.Exists(prior))File.Replace(tmp,prior,prior+".bak");else File.Move(tmp,prior);p.ReviewHash=FileHash(prior);Save(p,"用户保存逐项验收（不自动视为通过）");form.Close();}catch(Exception e){MessageBox.Show(form,e.Message);}};footer.Controls.AddRange(new Control[]{checkedDiff,show,save});root.Controls.Add(footer,0,2);form.Controls.Add(root);form.ShowDialog(owner);
            }
        }
    }
}
