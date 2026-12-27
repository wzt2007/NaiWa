using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Diagnostics;
namespace Naiwa {
 static class MemoryScaleChecks {
  static int passed; static void Check(bool value,string label){if(!value)throw new Exception("FAIL: "+label);Console.WriteLine("PASS: "+label);passed++;}
  static Dictionary<string,object> O(params object[] pairs){var d=new Dictionary<string,object>();for(int i=0;i<pairs.Length;i+=2)d[(string)pairs[i]]=pairs[i+1];return d;}
  static object Fit(string method,params object[] args){try{return typeof(Providers).GetMethod(method,BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,args);}catch(TargetInvocationException e){throw e.InnerException;}}
  static int Main(string[] args){try{Directory.CreateDirectory(args[0]);typeof(PetData).GetField("Root").SetValue(null,args[0]);typeof(Diagnostics).GetField("Folder").SetValue(null,Path.Combine(args[0],"Logs"));Run(args[0]);Console.WriteLine("TOTAL PASS: "+passed);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
  static void Run(string root){
   var store=new MemoryStore(new MemoryOptions{Folder=Path.Combine(root,"memory"),RecallTokens=1200});
   for(int i=0;i<10000;i++)store.Data.Items.Add(new MemoryItem{Id="noise"+i,Text="日常记录：散步、午饭和天气。项目编号 "+i,Key="记录"+i});
   var target=new MemoryItem{Id="target",Text="部署火星探测器前必须备份星图数据库。",Key="火星探测器",Locked=true};store.Data.Items.Add(target);
   store.Data.Items.Add(new MemoryItem{Id="archived",Text=target.Text,Archived=true});store.Data.Items.Add(new MemoryItem{Id="pending",Text=target.Text,PendingReview=true});
   var timer=Stopwatch.StartNew();var ranked=store.Ranked("火星探测器星图数据库",null,"").ToArray();Console.WriteLine("METRIC 10003 memories cold ranking milliseconds="+timer.ElapsedMilliseconds);
   Check(ranked.Length>0&&ranked[0].Id=="target","ten thousand distractors preserve exact topic ranking");Check(!ranked.Any(x=>x.Archived||x.PendingReview),"archived and pending excluded at scale");
   string before=MemoryFiles.Json().Serialize(store.Data);string recalled=store.Recall("火星探测器星图数据库",null,"","");Check(recalled.Contains("星图数据库"),"bounded recall contains target");Check(MemoryBudget.Cost(recalled)<=1200,"recall remains within byte budget");Check(before==MemoryFiles.Json().Serialize(store.Data),"recall does not rewrite source memories");Check(!store.Recall("火星探测器星图数据库",null,"",target.Text).Contains(target.Text),"existing context avoids duplicate recall");
   var storage=new MemoryStorage(Path.Combine(root,"storage"));timer.Restart();storage.Save(store.Data);var loaded=new MemoryStorage(Path.Combine(root,"storage")).Load("absent");Console.WriteLine("METRIC save and reload milliseconds="+timer.ElapsedMilliseconds);Check(loaded.Items.Count==10003&&loaded.Items.Single(x=>x.Id=="target").Locked,"large sharded roundtrip preserves count and locked item");
   foreach(int window in new[]{32768,65536,131072}){
    var config=new Config();config.Memory.ContextTokens=window;config.Memory.OutputReserveTokens=4096;
    var messages=new List<Dictionary<string,object>>{O("role","system","content","系统规则保持完整")};
    for(int i=0;i<80;i++){messages.Add(O("role","user","content","问题"+i));messages.Add(O("role","assistant","content",new string('中',1500)));}
    messages.Add(O("role","user","content","当前请求😀"));var payload=O("messages",messages);
    Fit("FitContext",config,payload);var remaining=(IEnumerable<Dictionary<string,object>>)payload["messages"];
    Check(remaining.Any(x=>Equals(x["content"],"问题78"))&&remaining.Any(x=>Equals(x["content"],"问题79"))&&remaining.Any(x=>Equals(x["content"],"当前请求😀")),"recent two turns and current input preserved "+window);
    Check((long)Fit("TextBytes",payload)<=Providers.ContextTextLimit(config,0,0),"final text fits budget "+window);
    var huge=O("messages",new[]{O("role","user","content",new string('中',200000))});bool rejected=false;try{Fit("FitContext",config,huge);}catch(Exception e){rejected=e.Message.Contains("上下文预算不足");}Check(rejected,"oversized current request rejected without silent truncation "+window);
   }
   var small=new MemoryStore(new MemoryOptions{Folder=Path.Combine(root,"small"),RecallTokens=200});small.Data.Items.Add(new MemoryItem{Key="星图",Text="星图备份约定："+new string('中',400)});string limited=small.Recall("星图",null,"","");Check(limited.Length>0&&MemoryBudget.Cost(limited)<=200,"minimum valid recall budget still includes relevant excerpt");
   var c=new Config();c.Memory.ContextTokens=32768;
   var call=O("id","call1","type","function","function",O("name","read_local_file","arguments","{\"path\":\"unchanged\"}"));
   var chain=O("messages",new[]{O("role","user","content","读取后总结"),O("role","assistant","content","","tool_calls",new[]{call}),O("role","tool","tool_call_id","call1","content",new string('字',50000))});Fit("FitContext",c,chain);
   Check((string)((Dictionary<string,object>)call["function"])["arguments"]=="{\"path\":\"unchanged\"}","tool arguments preserved during result compaction");Check(MemoryFiles.Json().Serialize(chain).Contains("call1"),"tool association preserved");Check((long)Fit("TextBytes",chain)<=Providers.ContextTextLimit(c,0,0),"large tool result compacted within budget");
  }
 }
}
