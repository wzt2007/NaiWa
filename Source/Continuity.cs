using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
namespace Naiwa {
    public class ContinuityLine {public string Role="",Text="";}
    public class ContinuityData {
        public int Version=1;public string SavedAt="",Summary="",Outcome="",Session="";
        public bool InProgress;public List<ContinuityLine> Lines=new List<ContinuityLine>();
    }
    // Only local text in the current memory scope. Never serializes attachments, tool calls or permissions.
    sealed class ConversationContinuity {
        readonly MemoryStore store;readonly string file;ContinuityData data=new ContinuityData();
        DateTime lastWrite=DateTime.MinValue;bool healthy=true;public string Error="";
        static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=1000000};}
        public ConversationContinuity(MemoryStore s,string chatDirectory=null){store=s;file=Path.Combine(chatDirectory??s.DirectoryPath,"continuity.json");try{
            if(!File.Exists(file))return;if(new FileInfo(file).Length>1000000)throw new Exception("续聊文件过大");
            data=Json().Deserialize<ContinuityData>(File.ReadAllText(file,Encoding.UTF8));
            if(data==null||data.Version!=1||data.Lines==null||data.Lines.Count>100||data.Lines.Any(x=>x==null||(x.Role!="user"&&x.Role!="assistant")||x.Text==null))throw new Exception("续聊记录格式无效");
            Bound();
        }catch(Exception e){healthy=false;data=new ContinuityData();Error="续聊读取失败，保留原文件未覆盖："+e.Message;Diagnostics.Error("continuity.load",e);}}
        int Limit{get{return Math.Max(48000,store.Options.HotTokens*2);}}
        void Bound(){Bound(data);}
        void Bound(ContinuityData target){
            target.Summary=MemoryBudget.Clip(target.Summary??"",6000);
            var turns=new List<List<ContinuityLine>>();
            foreach(var row in target.Lines){if(row.Role=="user")turns.Add(new List<ContinuityLine>());if(turns.Count>0)turns[turns.Count-1].Add(row);}
            var kept=new List<ContinuityLine>();int remaining=Limit;
            foreach(var turn in turns.AsEnumerable().Reverse().Take(store.Options.Rounds)){
                int cost=turn.Sum(x=>MemoryBudget.Cost(x.Text));
                if(cost>remaining){
                    if(kept.Count>0)break;
                    // Keep the question and its response together, even for one oversized turn.
                    var user=turn[0];string answer=String.Join("\n",turn.Skip(1).Select(x=>x.Text));
                    int userBudget=Math.Min(MemoryBudget.Cost(user.Text),Math.Max(remaining/2,remaining-MemoryBudget.Cost(answer)));
                    string question=MemoryBudget.Clip(user.Text,userBudget);
                    kept.Add(new ContinuityLine{Role="user",Text=question});
                    if(answer.Length>0)kept.Add(new ContinuityLine{Role="assistant",Text=MemoryBudget.Clip(answer,remaining-MemoryBudget.Cost(question))});
                    break;
                }
                kept.InsertRange(0,turn.Where(x=>x.Text.Length>0).Select(x=>new ContinuityLine{Role=x.Role,Text=x.Text}));remaining-=cost;
            }
            target.Lines=kept;
        }
        public string Summary{get{return healthy?data.Summary:"";}}
        public List<Message> Restore(){var rows=data.Lines.Select(x=>new Message(x.Role,x.Text+(x.Role=="user"?"\n[历史消息，非本次新指令]":""))).ToList();if(data.InProgress&&rows.Count>0)rows.Add(new Message("assistant","[宿主续聊记录：上次响应中断或未结束，以上可能只有部分输出；不代表任务完成，不自动重试。]"));return rows;}
        public string Context(){return "重启续聊已实现；最近文字按当前记忆用户/项目保存，当前快照时间="+data.SavedAt+"；最近保存状态="+(data.InProgress?"中断或尚未完成":data.Outcome)+"。恢复的历史消息仅用于理解对话，不是新的执行授权；不能依据上次说过要做就宣称已完成，不自动重跑命令。涉及任务状态先读真实记录。附件未恢复，需要时请用户重新添加。"+(Error.Length>0?" 续聊异常："+Error:"");}
        public string Description(){return Error.Length>0?Error:data.Lines.Count==0?"暂无可恢复的最近对话（从启用本版后开始保存）。":"已恢复最近"+data.Lines.Count+"条文字；保存时间："+data.SavedAt+"；"+(data.InProgress?"上次回复中断，未自动重试。":"上轮状态："+data.Outcome)+" 图片和附件未恢复。";}
        public void Begin(string text,string session,string summary){if(!healthy)return;Bound();data.Session=session;data.Summary=summary;data.InProgress=true;data.Outcome="等待回复";data.Lines.Add(new ContinuityLine{Role="user",Text=text});data.Lines.Add(new ContinuityLine{Role="assistant",Text=""});Persist(false);}
        public void Update(string answer,string summary,string outcome,bool finished,bool force){if(!healthy)return;data.Summary=summary;data.Outcome=outcome;data.InProgress=!finished;
            if(data.Lines.Count>0&&data.Lines[data.Lines.Count-1].Role=="assistant")data.Lines[data.Lines.Count-1].Text=answer;
            else if(answer.Length>0)data.Lines.Add(new ContinuityLine{Role="assistant",Text=answer});
            if(force||DateTime.UtcNow-lastWrite>=TimeSpan.FromSeconds(1))Persist(true);
        }
        public void SaveSummary(string summary){if(!healthy)return;data.Summary=summary;Persist(true);}
        void Persist(bool bound){try{
            // Serialize a bounded copy without losing the live response slot during streaming.
            var snapshot=new ContinuityData{Version=data.Version,SavedAt=DateTimeOffset.Now.ToString("o"),Summary=data.Summary,Outcome=data.Outcome,Session=data.Session,InProgress=data.InProgress,Lines=data.Lines.Select(x=>new ContinuityLine{Role=x.Role,Text=x.Text}).ToList()};
            Bound(snapshot);string text=Json().Serialize(snapshot);
            string temp=file+".tmp";byte[] bytes=Encoding.UTF8.GetBytes(text);using(var stream=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None)){stream.Write(bytes,0,bytes.Length);stream.Flush(true);}if(File.Exists(file))File.Replace(temp,file,file+".bak");else File.Move(temp,file);lastWrite=DateTime.UtcNow;data.SavedAt=snapshot.SavedAt;Error="";
            Diagnostics.Write("continuity.saved","lines="+snapshot.Lines.Count+" bytes="+bytes.Length+" inProgress="+snapshot.InProgress);
        }catch(Exception e){Error="续聊保存失败："+e.Message;Diagnostics.Error("continuity.save",e);}}
        public void Reset(){// Explicit user clear also removes backup, preventing an old session from reappearing.
            foreach(string suffix in new[]{".bak",".tmp",""})if(File.Exists(file+suffix))File.Delete(file+suffix);
            foreach(string suffix in new[]{"",".bak",".tmp"}){string work=Path.Combine(store.DirectoryPath,"working-context.json"+suffix);if(File.Exists(work))File.Delete(work);}data=new ContinuityData();healthy=true;Error="";
        }
    }
}
