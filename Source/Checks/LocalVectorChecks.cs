using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
namespace Naiwa {
 static class LocalVectorChecks {
  static int count;
  static readonly BindingFlags Private=BindingFlags.Static|BindingFlags.NonPublic;
  static void Check(bool ok,string name){if(!ok)throw new Exception("FAIL: "+name);count++;Console.WriteLine("PASS: "+name);}
  static int Main(string[] args){try{string root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);typeof(PetData).GetField("Root").SetValue(null,root);typeof(Diagnostics).GetField("Folder").SetValue(null,Path.Combine(root,"Logs"));typeof(LocalEmbedding).GetField("installed",Private).SetValue(null,Path.GetFullPath(args[1]));Run(root).GetAwaiter().GetResult();Console.WriteLine("TOTAL PASS: "+count);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}finally{typeof(LocalEmbedding).GetMethod("Stop",Private).Invoke(null,null);}}
  static async Task<LocalVector[]> EncodeBatches(string[] texts){var values=new System.Collections.Generic.List<LocalVector>();for(int i=0;i<texts.Length;i+=8)values.AddRange(await LocalEmbedding.Encode(texts.Skip(i).Take(8).ToArray(),true,CancellationToken.None));return values.ToArray();}
  static async Task Run(string root){
   var watch=Stopwatch.StartNew();
   var texts=new[]{"用户更喜欢用中文解释代码，先讲结论再讲原因。","讲解程序时应该使用什么语言和顺序？","这份菜谱介绍了番茄炒蛋的烹饪方法。","The user prefers explanations in Chinese, with the conclusion before the reasoning."};
   var vectors=await LocalEmbedding.Encode(texts,true,CancellationToken.None);
   Console.WriteLine("METRIC cold batch milliseconds="+watch.ElapsedMilliseconds);
   Check(vectors.Length==texts.Length&&vectors.All(x=>x.Vectors.Length==1&&x.Vectors[0].Length==1024),"real bundled runtime returns 1024 dimensional vectors");
   Check(vectors.All(x=>Math.Abs(x.Vectors[0].Sum(v=>v*v)-1)<0.001),"real vectors are finite normalized values");
   Check(vectors.Select((x,i)=>x.Passages[0]==texts[i]).All(x=>x),"Unicode passages preserve input text");
   double related=VectorIndex.Cosine(vectors[0].Vectors[0],vectors[1].Vectors[0]), unrelated=VectorIndex.Cosine(vectors[2].Vectors[0],vectors[1].Vectors[0]);
   Console.WriteLine("METRIC semantic related="+related+" unrelated="+unrelated);
   Check(related>unrelated+0.05,"Chinese semantic paraphrase ranks above unrelated topic");
   Check(VectorIndex.Cosine(vectors[0].Vectors[0],vectors[3].Vectors[0])>VectorIndex.Cosine(vectors[2].Vectors[0],vectors[3].Vectors[0])+0.05,"cross language paraphrase ranks above unrelated topic");
   var originalWorker=(Process)typeof(LocalEmbedding).GetField("worker",Private).GetValue(null);
   watch.Restart();var again=await LocalEmbedding.Encode(new[]{texts[0]},true,CancellationToken.None);
   Console.WriteLine("METRIC warm single milliseconds="+watch.ElapsedMilliseconds);
   Check(VectorIndex.Cosine(vectors[0].Vectors[0],again[0].Vectors[0])>0.9999,"repeated embedding is stable");
   Check(Object.ReferenceEquals(originalWorker,typeof(LocalEmbedding).GetField("worker",Private).GetValue(null)),"warm calls reuse the private worker");
   string longText=String.Join("",Enumerable.Repeat("开头是工作记录，今天讨论了代码和文档。",90))+"结尾标记：用户不要丢失这里的约定。";
   var longer=await LocalEmbedding.Encode(new[]{longText},true,CancellationToken.None);
   Check(longer[0].Vectors.Length>1&&longer[0].Passages.Length==longer[0].Vectors.Length,"long text produces multiple paired segments");
   Check(longer[0].Passages[0].StartsWith("开头")&&longer[0].Passages.Last().EndsWith("约定。"),"long text keeps beginning and final passage");
   using(var cancelled=new CancellationTokenSource()){cancelled.Cancel();bool stopped=false;try{await LocalEmbedding.Encode(new[]{"cancelled"},true,cancelled.Token);}catch(OperationCanceledException){stopped=true;}Check(stopped&&!LocalEmbedding.ForegroundWaiting,"pre-cancelled request exits and clears foreground count");}
   var afterCancelled=await LocalEmbedding.Encode(new[]{"仍可继续"},true,CancellationToken.None);Check(afterCancelled.Length==1,"pre-cancellation leaves encoder usable");
   using(var cancel=new CancellationTokenSource()){cancel.CancelAfter(100);bool stopped=false;watch.Restart();try{await LocalEmbedding.Encode(new[]{new string('中',20000)},true,cancel.Token);}catch(OperationCanceledException){stopped=true;}Check(stopped&&watch.Elapsed.TotalSeconds<10&&!LocalEmbedding.ForegroundWaiting,"in-flight cancellation terminates private inference promptly");}
   var recovered=await LocalEmbedding.Encode(new[]{"取消后恢复"},true,CancellationToken.None);Check(recovered.Length==1,"new request restarts worker after cancellation");

   var facts=new[]{"用户不能吃花生，吃了会出现过敏反应。","用户出差希望坐靠过道的座位，不喜欢靠窗。","讲解代码先给能运行的例子，再逐行解释。","用户的猫叫雪球，今年三岁。","重要文档每次修改前都需要保留一份旧版本。","工作日晚上十点以后不要主动弹出提醒。","用户偏爱无糖饮料，不喜欢甜的。","每周六早晨去游泳，星期日留在家休息。","文件整理按项目内容归类，不要仅根据扩展名。","学习英语时先练听力，再做阅读。","界面喜欢深色背景配浅色文字。","每月十五日检查订阅服务是否还需要续费。"};
   var questions=new[]{"给我买零食，有什么食物要避开？","订机票应该选哪一侧座位？","教我编程应该按什么顺序讲？","我养的小动物叫什么名字？","编辑重要资料前该做什么保护？","平时夜里什么时候应该保持安静？","买饮品需要注意甜度吗？","周末哪天有运动安排？","归档资料时如何划分文件夹？","外语练习从哪个项目开始？","应用的配色怎样更合我的习惯？","什么时候核对自动扣费项目？"};
   var corpus=facts.Concat(Enumerable.Range(0,36).Select(i=>"公共资料：第"+i+"份城市天气观测记录，气温和降雨量用于统计分析。")).ToArray();
   watch.Restart();var embedded=await EncodeBatches(corpus);var inquiries=await EncodeBatches(questions);int top1=0,top3=0;
   for(int i=0;i<questions.Length;i++){int expected=i;var order=embedded.Select((v,n)=>new{Index=n,Score=VectorIndex.Cosine(v.Vectors[0],inquiries[expected].Vectors[0])}).OrderByDescending(x=>x.Score).Select(x=>x.Index).ToArray();int rank=Array.IndexOf(order,i)+1;if(rank==1)top1++;if(rank<=3)top3++;Console.WriteLine("METRIC semantic case="+i+" expectedRank="+rank);}
   Console.WriteLine("METRIC semantic paraphrase top1="+top1+"/12 top3="+top3+"/12 milliseconds="+watch.ElapsedMilliseconds);
   Check(top3>=10,"diverse paraphrase corpus retrieves at least ten of twelve expected facts in top three");
   var hybrid=new MemoryStore(new MemoryOptions{Folder=Path.Combine(root,"hybrid"),RecallTokens=1200});
   hybrid.Data.Items.AddRange(facts.Select((t,i)=>new MemoryItem{Id="fact"+i,Key="偏好"+i,Text=t}));
   hybrid.Data.Items.AddRange(Enumerable.Range(0,72).Select(i=>new MemoryItem{Id="noise"+i,Text="公共工作资料第"+i+"条："+new[]{"服务器维护需要定期检查硬盘和网络。","食谱包含番茄、鸡蛋和白菜。","天气观测包括温度湿度风速。","会议安排需要协调时间地点和参会人员。"}[i%4]}));
   hybrid.Data.Items.Add(new MemoryItem{Id="obsolete",Text="用户喜欢非常甜的饮料。",Archived=true});hybrid.Data.Items.Add(new MemoryItem{Id="unconfirmed",Text="用户现在喜欢非常甜的饮料。",PendingReview=true});
   var hybridIndex=VectorIndex.For(hybrid.DirectoryPath);hybridIndex.Schedule(hybrid.Data.Items);watch.Restart();while(hybridIndex.Notice().Length>0&&watch.Elapsed.TotalSeconds<90)await Task.Delay(100);Check(hybridIndex.Notice()=="","mixed corpus finishes actual background indexing");
   string sourceBefore=MemoryFiles.Json().Serialize(hybrid.Data);int hybridHits=0;
   for(int i=0;i<questions.Length;i++){var q=await hybrid.Embed(new Config(),questions[i],CancellationToken.None);var ranking=hybrid.Ranked(questions[i],q,LocalEmbedding.Signature).ToArray();int rank=Array.FindIndex(ranking,x=>x.Id=="fact"+i)+1;if(i==7){foreach(var item in ranking.Take(3).Concat(hybrid.Data.Items.Where(x=>x.Id=="fact7")))Console.WriteLine("RANKDETAIL "+item.Id+" semantic="+hybridIndex.Similarity(q,item));}if(rank>0&&rank<=3)hybridHits++;Console.WriteLine("METRIC actual hybrid case="+i+" rank="+rank);Check(!ranking.Any(x=>x.Archived||x.PendingReview),"hybrid excludes obsolete and unconfirmed "+i);string recalled=hybrid.Recall(questions[i],q,LocalEmbedding.Signature,"");Check(MemoryBudget.Cost(recalled)<=1200,"hybrid recall stays bounded "+i);}
   Check(hybridHits==12,"actual hybrid pipeline retrieves all twelve paraphrases in top three");Check(sourceBefore==MemoryFiles.Json().Serialize(hybrid.Data),"repeated hybrid recall preserves original facts and metadata");
   var index=new VectorIndex(Path.Combine(root,"index"));
   var memories=new[]{new MemoryItem{Subject="偏好",Key="讲解",Text=texts[0]},new MemoryItem{Subject="食谱",Key="菜谱",Text=texts[2]},new MemoryItem{Text="不应被索引",Archived=true},new MemoryItem{Text="待确认",PendingReview=true}};
   index.Schedule(memories);watch.Restart();while(index.Notice().Length>0&&watch.Elapsed.TotalSeconds<90)await Task.Delay(100);
   Check(index.Notice()==""&&Directory.GetFiles(Path.Combine(root,"index","local-vector-index"),"*.json").Length==2,"background index excludes archived and pending memories");
   var query=await index.Prepare(new Config(),new MemoryOptions(),texts[1],memories,CancellationToken.None);
   Check(index.Similarity(query,memories[0])>index.Similarity(query,memories[1]),"persisted index ranks relevant memory first");
   var reload=new VectorIndex(Path.Combine(root,"index"));Check(Math.Abs(reload.Similarity(query,memories[0])-index.Similarity(query,memories[0]))<0.000001,"index reload preserves similarity");
   Check(reload.Excerpt(query,memories[0]).Contains("先讲结论"),"retrieval returns source passage");
   var rebuilt=new VectorIndex(Path.Combine(root,"reset-index"));var gate=(SemaphoreSlim)typeof(LocalEmbedding).GetField("gate",Private).GetValue(null);
   await gate.WaitAsync();try{rebuilt.Schedule(new[]{memories[0]});await Task.Delay(100);rebuilt.Reset();rebuilt.Schedule(new[]{memories[1]});}finally{gate.Release();}
   watch.Restart();while(rebuilt.Notice().Length>0&&watch.Elapsed.TotalSeconds<10)await Task.Delay(100);
   Check(rebuilt.Notice()==""&&rebuilt.Similarity(query,memories[1])>0,"reset during indexing automatically resumes newest snapshot");
   using(var cancel=new CancellationTokenSource()){cancel.Cancel();bool stopped=false;try{await index.Prepare(new Config(),new MemoryOptions(),texts[1],memories,cancel.Token);}catch(OperationCanceledException){stopped=true;}Check(stopped,"cancelled cached query does not return success");}
   var tools=new AgentTools(null,()=>null,()=>new Config());try{var state=MemoryFiles.Json().Deserialize<System.Collections.Generic.Dictionary<string,object>>(MemoryFiles.Json().Serialize(tools.State(false)));Check((bool)state["petOrganizeUsesConfiguredModel"]&&(int)state["petEatApiCalls"]==0&&(int)state["petPackApiCalls"]==0&&!state.ContainsKey("petInteractionApiCalls"),"self inspection distinguishes model-assisted organization from local interactions");}finally{tools.Mcp.Dispose();}
  }
 }
}
