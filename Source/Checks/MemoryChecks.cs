using System;
using System.IO;
using System.Linq;
using System.Text;
namespace Naiwa {
 static class MemoryChecks {
  static int count;static void Check(bool ok,string name){if(!ok)throw new Exception("FAIL: "+name);count++;Console.WriteLine("PASS: "+name);}
  static int Main(string[] args){try{string root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);typeof(PetData).GetField("Root").SetValue(null,root);typeof(Diagnostics).GetField("Folder").SetValue(null,Path.Combine(root,"Logs"));Run(root);Console.WriteLine("TOTAL PASS: "+count);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
  static void Run(string root){
   var store=new MemoryStorage(Path.Combine(root,"storage"));var original=new MemoryData();original.Items.Add(new MemoryItem{Text="remember",Locked=true});store.Save(original);var loaded=new MemoryStorage(Path.Combine(root,"storage")).Load("absent");Check(loaded.Items.Count==1&&loaded.Items[0].Text=="remember"&&loaded.Items[0].Locked,"sharded memory roundtrip");
   var stale=new MemoryStorage(Path.Combine(root,"storage"));stale.Load("absent");store.Save(original);bool rejected=false;try{stale.Save(original);}catch(IOException){rejected=true;}Check(rejected,"stale memory revision denied");
   string manifest=Path.Combine(root,"storage","memory-v2","manifest.json");string saved=File.ReadAllText(manifest);File.WriteAllText(manifest,"broken");rejected=false;try{new MemoryStorage(Path.Combine(root,"storage")).Load("absent");}catch{rejected=true;}Check(rejected&&File.ReadAllText(manifest)=="broken","corrupt manifest preserved");File.WriteAllText(manifest,saved);
   var manifestData=MemoryFiles.Json().Deserialize<MemoryManifest>(saved);string shard=Path.Combine(root,"storage","memory-v2",manifestData.Parts.First(x=>x.Key.StartsWith("items-")).Value);File.WriteAllText(shard,"broken shard");rejected=false;try{store.Save(original);}catch{rejected=true;}Check(rejected&&File.ReadAllText(manifest)==saved,"corrupt existing shard prevents publishing new manifest");
   var m=new MemoryStore(new MemoryOptions{Folder=Path.Combine(root,"memory")});var c=new ConversationContinuity(m);c.Begin("我的目标", "s", "summary");c.Update("部分回答","summary","生成中",false,true);var resumed=new ConversationContinuity(m).Restore();Check(resumed.Any(x=>Convert.ToString(x.content).Contains("不代表任务完成")),"interrupted reply explicitly marked");
   c.Update("完整回答","summary","完成",true,true);resumed=new ConversationContinuity(m).Restore();Check(resumed.Count==2&&Convert.ToString(resumed[0].content).Contains("历史消息")&&Convert.ToString(resumed[1].content)=="完整回答","completed turn restores with historical instruction marker");
   c.Begin("最近问题必须留下","s","summary");c.Update(new string('中',40000),"summary","完成",true,true);resumed=new ConversationContinuity(m).Restore();Check(resumed.Any(x=>x.role=="user"&&Convert.ToString(x.content).Contains("最近问题必须留下")),"long answer retains latest user question");Check(resumed.Any(x=>x.role=="assistant"),"long answer retains bounded reply");
   c.Begin("大文本问题"+new string('字',400000),"s","summary");c.Update("短回答","summary","完成",true,true);Check(c.Error=="","large input bounded before serialization");resumed=new ConversationContinuity(m).Restore();Check(resumed.Any(x=>Convert.ToString(x.content)=="短回答"),"large turn remains restorable");
   string file=Path.Combine(m.DirectoryPath,"continuity.json");string last=File.ReadAllText(file);using(var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){c.Begin("写入失败后的问题","s","");c.Update("必须重试保存的回答","","完成",true,true);Check(c.Error.Length>0&&File.ReadAllText(file)==last,"failed atomic replacement preserves prior continuity");}c.Update("必须重试保存的回答","","完成",true,true);resumed=new ConversationContinuity(m).Restore();Check(c.Error==""&&resumed.Any(x=>Convert.ToString(x.content)=="必须重试保存的回答"),"retry saves live response after IO failure");
   File.WriteAllText(file,"broken");var broken=new ConversationContinuity(m);broken.Begin("new","s","");Check(broken.Error.Length>0&&File.ReadAllText(file)=="broken","corrupt continuity not overwritten");
   bool all=true;for(int i=0;i<100;i++){string text=MemoryBudget.Clip("😀你好abc😀你好",i);all&=MemoryBudget.Cost(text)<=i&&!text.Any(ch=>ch=='\ufffd');}Check(all,"unicode byte budget 100 boundary cases");
  }
 }
}
