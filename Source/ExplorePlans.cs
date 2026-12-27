using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
namespace Naiwa {
    public class ExploreWish {
        public string Id=Guid.NewGuid().ToString("N"),Question="",State="待探",RunId="";
        public DateTime Created=DateTime.UtcNow;
        public override string ToString(){return "["+State+"] "+Question;}
    }
    static class ExplorePlans {
        public const string FreeFocus="自由探索：依据奶蛙当前成熟兴趣选择公开知识；没有成熟兴趣时依据固定人设选择一般公开知识。避开禁止兴趣，不把候选网络兴趣当成固定人格，不检索用户隐私。";
        public static string Direction(MemoryStore s,string topic){if(!String.IsNullOrWhiteSpace(topic))return topic.Trim();string pending=Focus(s);return String.IsNullOrWhiteSpace(pending)?FreeFocus:pending;}
        public static string Ledger(ExploreRun r){return "完整网页 "+r.Pages+"；舍弃 "+r.Discarded+"；服务商报告 "+r.ActualTokens+" Token；保守预算计量 "+r.Tokens+"；用量未知调用 "+r.UnknownCalls+"。"+(r.PricePerMillion>0?"已知Token部分费用估算约 "+(r.ActualTokens*r.PricePerMillion/1000000m).ToString("0.0000")+" "+r.Currency+"（用户设置的综合单价；不含搜索/抓取服务费、未知调用费用）":"费用未知：尚未设置综合单价；搜索/抓取另计，不能当作免费。");}
        public static object Weekly(MemoryStore store){var today=DateTime.Today;var monday=today.AddDays(-(((int)today.DayOfWeek+6)%7));var runs=store.Data.Online.Runs.Where(r=>r.Started.ToLocalTime()>=monday).ToList();return new{weekStartLocal=monday.ToString("yyyy-MM-dd"),rounds=runs.Count,reportedTokens=runs.Sum(r=>(long)r.ActualTokens),unknownCalls=runs.Sum(r=>r.UnknownCalls),unpricedRounds=runs.Count(r=>r.PricePerMillion<=0),estimates=runs.Where(r=>r.PricePerMillion>0).GroupBy(r=>r.Currency).Select(g=>new{currency=g.Key,knownTokenEstimate=g.Sum(r=>r.ActualTokens*r.PricePerMillion/1000000m)}),notice="部分估算，非账单；不含搜索/抓取服务费和未知调用。"};}
        public static string Focus(MemoryStore s){return String.Join("；",s.Data.Online.Wishes.Where(w=>w.State!="已解决").OrderByDescending(w=>w.State=="待补证").ThenBy(w=>w.Created).Take(5).Select(w=>w.Question));}
        public static string Call(MemoryStore s,Dictionary<string,object> args){
            string action=WebJson.S(args,"action"),id=WebJson.S(args,"id"),text=WebJson.S(args,"text");
            if(action=="status"){var r=String.IsNullOrEmpty(id)?s.Data.Online.Runs.OrderByDescending(x=>x.Started).FirstOrDefault():s.Data.Online.Runs.FirstOrDefault(x=>x.Id==id);if(r==null)return "暂无对应探索记录。";return WebJson.Json().Serialize(new{id=r.Id,status=r.Status,stop=r.Stop,explanation=ExploreStops.Describe(r),ledger=Ledger(r)});}
            if(action=="list")return WebJson.Json().Serialize(new{weekly=Weekly(s),wishes=s.Data.Online.Wishes.Where(w=>w.State!="已解决").OrderByDescending(w=>w.State=="待补证").Take(50)});
            if(action=="add"){
                if(String.IsNullOrWhiteSpace(text)||MemoryBudget.Cost(text)>600)throw new Exception("待探问题需1–600字节。");
                var same=s.Data.Online.Wishes.FirstOrDefault(w=>w.Question.Equals(text.Trim(),StringComparison.OrdinalIgnoreCase)&&w.State!="已解决");if(same!=null)return "已存在待探问题："+same.Id;
                if(s.Data.Online.Wishes.Count>=1000)throw new Exception("待探清单上限1000条，请先整理。");var wish=new ExploreWish{Question=text.Trim()};s.Data.Online.Wishes.Add(wish);s.Save();return "已保存待探问题，未联网："+wish.Id;
            }
            if(action=="review"){
                var run=s.Data.Online.Runs.FirstOrDefault(r=>r.Id==id);if(run==null)throw new Exception("探索编号不存在。");
                if(String.IsNullOrWhiteSpace(text)||MemoryBudget.Cost(text)>1500)throw new Exception("请填写不超过1500字节的具体疑问或冲突。");
                run.ReviewNote=text;run.NeedsFollowup=true;
                if(!s.Data.Online.Wishes.Any(w=>w.RunId==id&&w.State=="待补证"))s.Data.Online.Wishes.Add(new ExploreWish{Question=MemoryBudget.Clip(text,600),RunId=id,State="待补证"});
                s.Save();Reports.Refresh(s,run);return "已记录复盘疑问并加入优先补证清单，未启动联网。";
            }
            throw new Exception("仅支持list/add/review；开始探索必须用户确认。");
        }
        public static void Show(Form owner,MemoryStore s,Action<string> start){using(var f=new StyledForm{Text="长期待探清单 / 复盘",Size=new Size(850,650),StartPosition=FormStartPosition.CenterParent,Font=new Font("Microsoft YaHei UI",10)}){
            var list=new ListBox{Dock=DockStyle.Top,Height=230,SelectionMode=SelectionMode.MultiExtended};var text=new TextBox{Dock=DockStyle.Top,Multiline=true,Height=100};var bar=new FlowLayoutPanel{Dock=DockStyle.Top,Height=90};var status=new TextBox{Dock=DockStyle.Fill,ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical};
            Action refresh=()=>{list.Items.Clear();foreach(var w in s.Data.Online.Wishes.Where(w=>w.State!="已解决").OrderByDescending(w=>w.State=="待补证"))list.Items.Add(w);status.Text=WebJson.Json().Serialize(Weekly(s));};
            Action<string,Action> button=(name,action)=>{var b=new Button{Text=name,AutoSize=true};b.Click+=delegate{try{action();refresh();}catch(Exception e){MessageBox.Show(f,e.Message);}};bar.Controls.Add(b);};
            button("加入待探",()=>Call(s,new Dictionary<string,object>{{"action","add"},{"text",text.Text}}));
            button("探索选中问题",()=>{var selected=list.SelectedItems.Cast<ExploreWish>().ToList();if(selected.Count==0)throw new Exception("请选择问题，可按Ctrl多选。");start(String.Join("；",selected.Select(w=>w.Question)));f.Close();});
            button("标记已解决",()=>{var selected=list.SelectedItems.Cast<ExploreWish>().ToList();if(selected.Count==0)return;if(MessageBox.Show(f,"确认这些问题已解决？不会删除原始资料。","确认复盘",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;foreach(var w in selected)w.State="已解决";s.Save();});
            button("确认最近一轮已复盘",()=>{var r=s.Data.Online.Runs.OrderByDescending(x=>x.Started).FirstOrDefault();if(r==null)return;if(MessageBox.Show(f,"确认已经读懂并核对本轮资料？此操作不批准待批记忆。","复盘确认",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;r.NeedsFollowup=false;r.ReviewNote="用户确认已复盘："+DateTimeOffset.Now.ToString("o")+"；"+r.ReviewNote;s.Save();Reports.Refresh(s,r);});
            button("将最近一轮标记有疑问",()=>{var r=s.Data.Online.Runs.OrderByDescending(x=>x.Started).FirstOrDefault();if(r==null)throw new Exception("暂无探索记录。");Call(s,new Dictionary<string,object>{{"action","review"},{"id",r.Id},{"text",text.Text}});});
            f.Controls.Add(status);f.Controls.Add(bar);f.Controls.Add(text);f.Controls.Add(list);refresh();f.ShowDialog(owner);
        }}
    }
}
