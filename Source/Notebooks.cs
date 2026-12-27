using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
namespace Naiwa {
    public class NotebookAnalysis {public string Id=Guid.NewGuid().ToString("N"),Topic="",Text="",Time=DateTimeOffset.Now.ToString("o");public List<string> RunIds=new List<string>();}
    static class Notebooks {
        static string Normalize(string s){return Regex.Replace((s??"").Trim(),@"\s+"," ").ToLowerInvariant();}
        static string Folder(MemoryStore s){return LocalFiles.Canonical(Path.Combine(s.DirectoryPath,"Notebooks"));}
        static string Id(string topic){return WebJson.Hash(Normalize(topic));}
        static string FileFor(MemoryStore s,string topic){return LocalFiles.Canonical(Path.Combine(Folder(s),"topic-"+Id(topic)+".md"));}
        static List<string> Topics(MemoryStore s){return s.Data.Online.Runs.Select(r=>r.Topic).Concat(s.Data.Online.Analyses.Select(a=>a.Topic)).GroupBy(Normalize).Select(g=>g.First()).ToList();}
        static List<ExploreRun> Runs(MemoryStore s,string topic){var ids=s.Data.Online.Analyses.Where(a=>Normalize(a.Topic)==Normalize(topic)).SelectMany(a=>a.RunIds);return s.Data.Online.Runs.Where(r=>!r.Reverted&&(Normalize(r.Topic)==Normalize(topic)||ids.Contains(r.Id))).OrderBy(r=>r.Started).ToList();}
        public static string Render(MemoryStore s,string topic){var text=new StringBuilder("# 主题笔记："+topic+"\n\n> 本地资料汇编与分析，不是用户事实或核心人设；待批内容不自动进入长期记忆。\n");
            var runs=Runs(s,topic);if(runs.Count==0)text.AppendLine("当前没有可用的未撤销来源；历史正文不再展示。");var valid=new HashSet<string>(runs.Select(r=>r.Id));
            foreach(var analysis in s.Data.Online.Analyses.Where(a=>Normalize(a.Topic)==Normalize(topic))){if(analysis.RunIds.Any(id=>!valid.Contains(id))){text.AppendLine("\n分析 "+analysis.Id+" 的来源已撤销，正文已隔离。");continue;}text.AppendLine("\n## 经用户批准保存的分析 "+analysis.Time+"\n"+analysis.Text+"\n来源报告："+String.Join(", ",analysis.RunIds));}
            var seen=new HashSet<string>();foreach(var run in runs){text.AppendLine("\n## "+run.Started.ToLocalTime().ToString("yyyy-MM-dd HH:mm")+" · "+run.Topic+"\n[原报告](../Reports/explore-"+run.Id+".md) · 编号 "+run.Id+"\n状态："+run.Status+"\n复盘："+run.ReviewNote+"\n"+ExploreStops.Describe(run));
                foreach(var m in s.Data.Items.Where(m=>m.ExploreRunId==run.Id&&m.Source=="web"&&!m.Archived).OrderByDescending(m=>m.Layer=="L2")){if(!seen.Add(m.SourceUrl+"|"+m.Text))continue;text.AppendLine("\n### "+(m.PendingReview?"待批准网络资料":"已批准网络资料")+"\n"+m.Text+"\n来源："+m.SourceUrl+"\n记忆ID："+m.Id);}
            }return text.ToString();}
        static void Write(string path,string text){Directory.CreateDirectory(Path.GetDirectoryName(path));string temp=path+".tmp";File.WriteAllText(temp,text,new UTF8Encoding(false));if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);}
        public static void Refresh(MemoryStore s,string topic){Write(FileFor(s,topic),Render(s,topic));var index=new StringBuilder("# 奶蛙主题笔记索引\n\n自动生成；分析请用 exploration_notebook append_analysis 保存，避免手工编辑被重建覆盖。\n");foreach(var t in Topics(s))index.AppendLine("- ["+t+"](topic-"+Id(t)+".md)");Write(LocalFiles.Canonical(Path.Combine(Folder(s),"index.md")),index.ToString());}
        public static void RefreshAll(MemoryStore s){foreach(var topic in Topics(s))Refresh(s,topic);}
        public static string Query(Form owner,MemoryStore s,Dictionary<string,object> args,CancellationToken token){string action=WebJson.S(args,"action"),topic=WebJson.S(args,"topic"),query=WebJson.S(args,"query");int offset=Math.Max(0,Convert.ToInt32(WebJson.G(args,"offset")??0));
            if(action=="append_analysis"){
                string body=WebJson.S(args,"text");var ids=WebJson.G(args,"run_ids") as System.Collections.IEnumerable;var refs=ids==null?new List<string>():ids.Cast<object>().Select(Convert.ToString).Distinct().ToList();
                if(String.IsNullOrWhiteSpace(topic)||MemoryBudget.Cost(topic)>300||String.IsNullOrWhiteSpace(body)||MemoryBudget.Cost(body)>6000||refs.Count<1||refs.Count>8||refs.Any(id=>!s.Data.Online.Runs.Any(r=>r.Id==id&&!r.Reverted)))throw new Exception("分析需主题、正文（最多6000字节）及1–8个有效未撤销报告ID。");
                ToolApproval.Require(owner,"保存主题分析", "主题："+topic+"\n来源报告："+String.Join(",",refs)+"\n以下是模型分析，需核实，不自动变为长期记忆。\n\n"+body,token);
                var entry=new NotebookAnalysis{Topic=topic,Text=body,RunIds=refs};s.Data.Online.Analyses.Add(entry);try{s.Save();}catch{s.Data.Online.Analyses.Remove(entry);throw;}try{Refresh(s,topic);}catch(Exception e){return "分析已存入记忆库，Markdown导出失败可rebuild重试："+e.Message;}return "已保存分析 "+entry.Id+"；笔记："+FileFor(s,topic);
            }
            var topics=Topics(s);if(action=="rebuild"){RefreshAll(s);return "主题笔记已重建："+Folder(s);}
            if(action=="read"){string id=WebJson.S(args,"id");topic=topics.FirstOrDefault(t=>Id(t)==id||Normalize(t)==Normalize(topic));if(topic==null)throw new Exception("主题笔记不存在。");Refresh(s,topic);string body=Render(s,topic);offset=Math.Min(offset,body.Length);string part=MemoryBudget.Clip(body.Substring(offset),6000);int used=part.EndsWith("…")?part.Length-1:part.Length;return WebJson.Json().Serialize(new{id=Id(topic),topic=topic,path=FileFor(s,topic),content=part,offset=offset,nextOffset=offset+used,totalChars=body.Length});}
            if(action!="list"&&action!="search")throw new Exception("未知笔记操作。");var matched=topics.Where(t=>query.Length==0||Render(s,t).IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0).ToList();return WebJson.Json().Serialize(new{total=matched.Count,offset=offset,nextOffset=Math.Min(matched.Count,offset+8),notes=matched.Skip(offset).Take(8).Select(t=>new{id=Id(t),topic=t,runs=Runs(s,t).Count,path=FileFor(s,t)})});
        }
        public static void Clear(MemoryStore s){string folder=Folder(s);if(!Directory.Exists(folder))return;foreach(var f in Directory.GetFiles(folder))if(Regex.IsMatch(Path.GetFileName(f),@"^(index|topic-[a-f0-9]{20})\.md(\.tmp)?$")){LocalFiles.Canonical(f);File.Delete(f);}}
    }
}
