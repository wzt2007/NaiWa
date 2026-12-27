using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Drawing;
namespace Naiwa {
    static class MemoryFiles {
        internal static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=64000000};}
        internal static string Hash(string text){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","").ToLowerInvariant();}
        internal static void Write(string path,string text){Directory.CreateDirectory(Path.GetDirectoryName(path));string tmp=path+".tmp";byte[] bytes=Encoding.UTF8.GetBytes(text);using(var f=new FileStream(tmp,FileMode.Create,FileAccess.Write,FileShare.None)){f.Write(bytes,0,bytes.Length);f.Flush(true);}if(File.Exists(path))File.Replace(tmp,path,path+".bak");else File.Move(tmp,path);}
    }
    public class MemoryManifest {public int Version=2;public string Revision="";public Dictionary<string,string> Parts=new Dictionary<string,string>();}
    // Immutable, content-addressed chunks + an atomic manifest. Legacy memory.json is never rewritten.
    sealed class MemoryStorage {
        readonly string root,manifest;string revision="";static readonly object gate=new object();
        public MemoryStorage(string scope){root=Path.Combine(scope,"memory-v2");manifest=Path.Combine(root,"manifest.json");}
        public void Reset(){revision="";}
        string Chunk(string name){if(!Regex.IsMatch(name??"","^[a-f0-9]{64}\\.json$"))throw new InvalidDataException("记忆分片路径无效");return Path.Combine(root,name);}
        string ReadPart(string name){string text=File.ReadAllText(Chunk(name),Encoding.UTF8);if(MemoryFiles.Hash(text)+".json"!=name)throw new InvalidDataException("记忆分片校验失败，保留文件待恢复");return text;}
        public MemoryData Load(string legacy){lock(gate){
            if(!File.Exists(manifest)){if(File.Exists(manifest+".bak"))throw new InvalidDataException("记忆索引缺失但存在备份，停止读取旧版以免回退数据");return File.Exists(legacy)?MemoryFiles.Json().Deserialize<MemoryData>(File.ReadAllText(legacy,Encoding.UTF8)):new MemoryData();}
            var m=MemoryFiles.Json().Deserialize<MemoryManifest>(File.ReadAllText(manifest,Encoding.UTF8));if(m==null||m.Version!=2||m.Parts==null||!m.Parts.ContainsKey("state"))throw new InvalidDataException("记忆索引无效，原文件未覆盖");
            var data=MemoryFiles.Json().Deserialize<MemoryData>(ReadPart(m.Parts["state"]));data.Items=new List<MemoryItem>();data.Changes=new List<MemoryChange>();
            foreach(var part in m.Parts.OrderBy(x=>x.Key)){if(part.Key.StartsWith("items-"))data.Items.AddRange(MemoryFiles.Json().Deserialize<List<MemoryItem>>(ReadPart(part.Value)));else if(part.Key.StartsWith("audit-"))data.Changes.AddRange(MemoryFiles.Json().Deserialize<List<MemoryChange>>(ReadPart(part.Value)));else if(part.Key=="online")data.Online=MemoryFiles.Json().Deserialize<OnlineMemory>(ReadPart(part.Value));else if(part.Key=="tasks")data.Tasks=MemoryFiles.Json().Deserialize<List<DailyTaskItem>>(ReadPart(part.Value));}
            if(data.Items.Any(x=>x==null||String.IsNullOrEmpty(x.Id))||data.Items.Select(x=>x.Id).Distinct().Count()!=data.Items.Count)throw new InvalidDataException("记忆条目ID异常，原文件未覆盖");revision=m.Revision;return data;
        }}
        public void Save(MemoryData data){lock(gate){
            if(File.Exists(manifest)){var current=MemoryFiles.Json().Deserialize<MemoryManifest>(File.ReadAllText(manifest,Encoding.UTF8));if(current.Revision!=revision)throw new IOException("另一窗口已更新记忆，请重新加载后再保存；未覆盖新记录。");}else if(revision.Length>0)throw new IOException("记忆索引已变化，请重新加载。");
            Directory.CreateDirectory(root);var next=new MemoryManifest{Revision=Guid.NewGuid().ToString("N")};
            Action<string,object> add=(key,value)=>{string text=MemoryFiles.Json().Serialize(value),name=MemoryFiles.Hash(text)+".json",path=Chunk(name);if(File.Exists(path)){ReadPart(name);}else MemoryFiles.Write(path,text);next.Parts[key]=name;};
            add("state",new MemoryData());add("online",data.Online);add("tasks",data.Tasks);
            foreach(var group in data.Items.GroupBy(x=>(x.Archived?"archive-":"active-")+MemoryFiles.Hash(x.Id).Substring(0,2)))add("items-"+group.Key,group.OrderBy(x=>x.Id).ToArray());
            for(int i=0;i<data.Changes.Count;i+=128)add("audit-"+(i/128).ToString("D8"),data.Changes.Skip(i).Take(128).ToArray());
            MemoryFiles.Write(manifest,MemoryFiles.Json().Serialize(next));revision=next.Revision;
            // Keep current and previous complete generations. Only remove unreferenced generated chunks.
            try{var keep=new HashSet<string>(next.Parts.Values);if(File.Exists(manifest+".bak")){var old=MemoryFiles.Json().Deserialize<MemoryManifest>(File.ReadAllText(manifest+".bak",Encoding.UTF8));foreach(string value in old.Parts.Values)keep.Add(value);}foreach(string file in Directory.GetFiles(root,"*.json")){string name=Path.GetFileName(file);if(Regex.IsMatch(name,"^[a-f0-9]{64}\\.json$")&&!keep.Contains(name))File.Delete(file);}}catch(Exception e){Diagnostics.Write("memory.storage_cleanup","type="+e.GetType().Name);}
            Diagnostics.Write("memory.storage","version=2 items="+data.Items.Count+" chunks="+next.Parts.Count+" legacyPreserved=true");
        }}
    }
    sealed class MemoryIndex {
        readonly Dictionary<string,Dictionary<string,int>> terms=new Dictionary<string,Dictionary<string,int>>();
        readonly Dictionary<string,int> lengths=new Dictionary<string,int>();readonly double average;
        internal static IEnumerable<string> Terms(string text){string s=(text??"").ToLowerInvariant();foreach(Match m in Regex.Matches(s,@"[a-z0-9_]+|[\u4e00-\u9fff]+")){if(m.Value[0]<0x4e00||m.Length==1)yield return m.Value;else for(int i=0;i<m.Length-1;i++)yield return m.Value.Substring(i,2);}}
        public MemoryIndex(IEnumerable<MemoryItem> source){foreach(var m in source.Where(x=>!x.Archived&&!x.PendingReview)){var tokens=Terms(m.Subject+" "+m.Key+" "+m.Subject+" "+m.Key+" "+m.Text).ToArray();lengths[m.Id]=tokens.Length;foreach(var group in tokens.GroupBy(x=>x)){Dictionary<string,int> ids;if(!terms.TryGetValue(group.Key,out ids))terms[group.Key]=ids=new Dictionary<string,int>();ids[m.Id]=group.Count();}}average=lengths.Count==0?1:Math.Max(1,lengths.Values.Average());}
        public Dictionary<string,double> Scores(string query){var scores=new Dictionary<string,double>();foreach(string t in Terms(query).Distinct().Take(256)){Dictionary<string,int> ids;if(!terms.TryGetValue(t,out ids))continue;double idf=Math.Log(1+(lengths.Count-ids.Count+.5)/(ids.Count+.5));foreach(var pair in ids){double prior;scores.TryGetValue(pair.Key,out prior);double tf=pair.Value; scores[pair.Key]=prior+idf*(tf*2.2)/(tf+1.2*(.25+.75*lengths[pair.Key]/average));}}return scores;}
    }
    public class VectorRecord {public string Fingerprint="";public double[][] Segments;public string[] Passages;}
    sealed class VectorIndex {
        static readonly Dictionary<string,VectorIndex> scopes=new Dictionary<string,VectorIndex>(StringComparer.OrdinalIgnoreCase);
        public static VectorIndex For(string scope){lock(scopes){VectorIndex index;if(!scopes.TryGetValue(scope,out index))scopes[scope]=index=new VectorIndex(scope);return index;}}
        public string Notice(){lock(sync)return error.Length>0?error:complete<total?"本地记忆索引正在建立（"+complete+"/"+total+"），本轮混合检索尚未覆盖全部记忆。":"";}
        readonly string root;readonly object sync=new object();readonly Dictionary<string,VectorRecord> loaded=new Dictionary<string,VectorRecord>();
        readonly Dictionary<string,double[]> queries=new Dictionary<string,double[]>();readonly Queue<string> queryOrder=new Queue<string>();
        string[] desired=new string[0];bool running;int generation,complete,total;string error="";DateTime retryAfter=DateTime.MinValue;CancellationTokenSource lifetime=new CancellationTokenSource();
        public VectorIndex(string scope){root=Path.Combine(scope,"local-vector-index");}
        public void Reset(){lock(sync){lifetime.Cancel();lifetime=new CancellationTokenSource();generation++;loaded.Clear();queries.Clear();queryOrder.Clear();desired=new string[0];complete=total=0;error="";}}
        public static string Signature(Config c,MemoryOptions o){return LocalEmbedding.Signature;}
        string Fingerprint(string text){return MemoryFiles.Hash(LocalEmbedding.Signature+"\n"+text);}
        double[][] Get(string text){lock(sync){string hash=Fingerprint(text);VectorRecord record;if(loaded.TryGetValue(hash,out record))return record.Segments;string file=Path.Combine(root,hash+".json");try{if(File.Exists(file)){record=MemoryFiles.Json().Deserialize<VectorRecord>(File.ReadAllText(file,Encoding.UTF8));if(record!=null&&record.Fingerprint==hash&&record.Segments!=null&&record.Segments.Length>0&&record.Segments.All(Valid)&&record.Passages!=null&&record.Passages.Length==record.Segments.Length){loaded[hash]=record;return record.Segments;}}}catch(Exception e){Diagnostics.Write("memory.local_cache","type="+e.GetType().Name);}return null;}}
        void Put(string text,LocalVector vectors,int epoch){lock(sync){if(epoch!=generation)return;string hash=Fingerprint(text);var record=new VectorRecord{Fingerprint=hash,Segments=vectors.Vectors,Passages=vectors.Passages};MemoryFiles.Write(Path.Combine(root,hash+".json"),MemoryFiles.Json().Serialize(record));loaded[hash]=record;}}
        static bool Valid(double[] a){return a!=null&&a.Length==1024&&a.All(x=>!Double.IsNaN(x)&&!Double.IsInfinity(x))&&a.Any(x=>x!=0);}
        internal static string Text(MemoryItem m){return m.Subject+" "+m.Key+" "+m.Text;}
        internal static double Cosine(double[] a,double[] b){if(a==null||b==null||a.Length!=b.Length)return 0;double dot=0,aa=0,bb=0;for(int i=0;i<a.Length;i++){dot+=a[i]*b[i];aa+=a[i]*a[i];bb+=b[i]*b[i];}return aa==0||bb==0?0:dot/Math.Sqrt(aa*bb);}
        public double Similarity(double[] query,MemoryItem m){var parts=Get(Text(m));return query==null||parts==null?0:parts.Max(x=>Cosine(query,x));}
        public string Excerpt(double[] query,MemoryItem m){if(query==null)return m.Text;string text=Text(m);var parts=Get(text);if(parts==null)return m.Text;int best=0;for(int i=1;i<parts.Length;i++)if(Cosine(query,parts[i])>Cosine(query,parts[best]))best=i;lock(sync){VectorRecord record;if(loaded.TryGetValue(Fingerprint(text),out record)&&record.Passages!=null&&record.Passages.Length>best)return record.Passages[best];}return m.Text;}
        public string Description(){lock(sync)return "本地模型：BGE-M3 · CPU\n检索方式：向量 + BM25 关键词（固定共用）\n索引："+complete+" / "+total+(running?" · 后台处理中":"")+(error.Length>0?"\n"+error:"");}
        public object Status(){lock(sync)return new{model="BGE-M3 / ONNX INT8",mode="local_vector_and_bm25",required=true,network=false,indexing=running,indexed=complete,total=total,error=error,complete=complete==total&&error.Length==0};}
        // Snapshot strings on the UI thread: the background worker never holds mutable memory objects.
        public void Schedule(IEnumerable<MemoryItem> source){var snapshot=source.Where(x=>!x.Archived&&!x.PendingReview).Select(Text).Distinct().ToArray();lock(sync){if(!desired.SequenceEqual(snapshot)){desired=snapshot;complete=0;}total=snapshot.Length;if(running||DateTime.UtcNow<retryAfter)return;running=true;}Task.Run(async()=>{try{while(true){string[] texts;int epoch;CancellationToken token;lock(sync){texts=desired;epoch=generation;token=lifetime.Token;}
                    int done=0;foreach(string text in texts){token.ThrowIfCancellationRequested();if(Get(text)==null){while(LocalEmbedding.ForegroundWaiting)await Task.Delay(100,token);var vector=await LocalEmbedding.Encode(new[]{text},false,token);Put(text,vector[0],epoch);await Task.Delay(80,token);}done++;lock(sync){if(epoch==generation&&Object.ReferenceEquals(texts,desired))complete=done;}}
                    lock(sync){if(Object.ReferenceEquals(texts,desired)){error="";retryAfter=DateTime.MinValue;break;}}
                }Diagnostics.Write("memory.local_index","complete=true items="+complete+" contentsLogged=false");
            }catch(OperationCanceledException){}catch(Exception e){lock(sync){error="本地索引暂停："+e.Message;retryAfter=DateTime.UtcNow.AddMinutes(1);}Diagnostics.Write("memory.local_index","failed="+e.GetType().Name);}finally{lock(sync){running=false;}}});}
        public async Task<double[]> Prepare(Config config,MemoryOptions options,string query,IEnumerable<MemoryItem> candidates,CancellationToken token){
            token.ThrowIfCancellationRequested();Schedule(candidates);string text=MemoryBudget.Clip(query,4000),key=Fingerprint(text);lock(sync){token.ThrowIfCancellationRequested();double[] value;if(queries.TryGetValue(key,out value)){Diagnostics.Write("memory.local_query","network=false cacheHit=true contentsLogged=false");return value;}}
            var values=await LocalEmbedding.Encode(new[]{text},true,token);var parts=values[0].Vectors;var result=(double[])parts[0].Clone();if(parts.Length>1){Array.Clear(result,0,result.Length);double weight=0;for(int n=0;n<parts.Length;n++){double w=n==parts.Length-1?2:1;weight+=w;for(int d=0;d<result.Length;d++)result[d]+=parts[n][d]*w;}double norm=Math.Sqrt(result.Sum(x=>x*x));if(norm>0)for(int d=0;d<result.Length;d++)result[d]/=norm;}lock(sync){token.ThrowIfCancellationRequested();queries[key]=result;queryOrder.Enqueue(key);while(queryOrder.Count>64)queries.Remove(queryOrder.Dequeue());}Diagnostics.Write("memory.local_query","network=false contentsLogged=false");return result;
        }
    }
    public class WorkingNote {public string Kind="",Text="",Hash="";}
    public class WorkingData {public string PreviousSummary="";public Dictionary<string,string> TaskState=new Dictionary<string,string>();public List<string> Seen=new List<string>();public List<WorkingNote> Notes=new List<WorkingNote>();}
    sealed class WorkingContext {
        readonly string path;WorkingData data;bool healthy=true;
        public WorkingContext(string scope,string previous){path=Path.Combine(scope,"working-context.json");try{data=File.Exists(path)?MemoryFiles.Json().Deserialize<WorkingData>(File.ReadAllText(path,Encoding.UTF8)):new WorkingData{PreviousSummary=MemoryBudget.Clip(previous,1800)};if(data==null||data.Notes==null)throw new Exception("工作摘要格式无效");}catch(Exception e){healthy=false;data=new WorkingData{PreviousSummary=MemoryBudget.Clip(previous,1800)};Diagnostics.Write("memory.working_load","type="+e.GetType().Name);}}
        public void Accept(Dictionary<string,object> output,IEnumerable<Message> messages){
            Update(messages);object value;var state=output.TryGetValue("task_state",out value)?value as Dictionary<string,object>:null;
            if(state!=null){if(data.TaskState==null)data.TaskState=new Dictionary<string,string>();foreach(string key in new[]{"goal","constraints","reported_progress","pending"}){object text;if(state.TryGetValue(key,out text)&&text is string)data.TaskState[key]=MemoryBudget.Clip((string)text,1000);}if(healthy)MemoryFiles.Write(path,MemoryFiles.Json().Serialize(data));}
        }
        public string Update(IEnumerable<Message> messages){bool changed=false;foreach(var message in messages){string text=MemoryBudget.Plain(message.content);if(String.IsNullOrWhiteSpace(text))continue;string hash=MemoryFiles.Hash(message.role+"\n"+text);if(data.Seen==null)data.Seen=new List<string>();if(data.Seen.Contains(hash))continue;data.Seen.Add(hash);if(data.Seen.Count>512)data.Seen.RemoveRange(0,data.Seen.Count-512);
                string kind=message.role=="assistant"?"助手历史陈述（非执行证据）":Regex.IsMatch(text,"不是|不要|不对|改成|应该|纠正|以后|必须")?"用户纠正与约束":"用户目标与要求";
                string excerpt=MemoryBudget.Clip(text,800);if(excerpt!=text)excerpt+=" [原文节选，不能代替全文]";data.Notes.Add(new WorkingNote{Kind=kind,Text=excerpt,Hash=hash});changed=true;}
            foreach(string kind in data.Notes.Select(x=>x.Kind).Distinct().ToArray()){var old=data.Notes.Where(x=>x.Kind==kind).Reverse().Skip(kind.StartsWith("助手")?3:6).ToArray();foreach(var note in old)data.Notes.Remove(note);}
            if(changed&&healthy){try{MemoryFiles.Write(path,MemoryFiles.Json().Serialize(data));}catch(Exception e){Diagnostics.Write("memory.working_save","type="+e.GetType().Name);}}
            var parts=new List<string>();if(data.TaskState!=null&&data.TaskState.Count>0)parts.Add("【持续任务摘要：模型整理，非执行回执】\n"+MemoryBudget.Clip(MemoryFiles.Json().Serialize(data.TaskState),2400));else if(data.PreviousSummary.Length>0)parts.Add("【继承的摘要，可能过时】\n"+MemoryBudget.Clip(data.PreviousSummary,800));
            foreach(string kind in new[]{"用户纠正与约束","用户目标与要求","助手历史陈述（非执行证据）"})parts.Add("【"+kind+"，新的明确要求优先】\n"+MemoryBudget.Clip(String.Join("\n",data.Notes.Where(x=>x.Kind==kind).Reverse().Select(x=>x.Text)),kind.StartsWith("助手")?800:1800));
            return String.Join("\n",parts)+"\n【待办与完成状态】以上仅为历史证据；实际完成状态请读任务记录和工具结果，不得从助手承诺推断已完成。";
        }
    }
    static class MemoryAdvanced {
        public static bool Show(Form owner,MemoryOptions options,Func<string> progress){using(var form=new StyledForm{Text="本地检索与上下文预算",ClientSize=new Size(680,710),MinimumSize=new Size(560,480),Font=new Font("Microsoft YaHei UI",10),StartPosition=FormStartPosition.CenterParent}){
            var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Padding=new Padding(18)};root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.AutoSize));var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true};var body=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1};body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));scroll.Controls.Add(body);root.Controls.Add(scroll,0,0);form.Controls.Add(root);
            Action<string,Control> field=(label,control)=>{body.Controls.Add(new Label{Text=label,AutoSize=true,Dock=DockStyle.Top,Margin=new Padding(0,10,0,6)});control.Dock=DockStyle.Top;body.Controls.Add(control);};
            var status=new Label{Text="本地向量 + 关键词检索 · 固定共同工作\n模型：BGE-M3，CPU 本地运行，无需接口和密钥。\n长记忆分段索引，后台增量更新；状态可在记忆自检中查看。",AutoSize=true,Dock=DockStyle.Top,Margin=new Padding(0,8,0,12)};body.Controls.Add(status);
            var context=new NumericUpDown{Minimum=8192,Maximum=2000000,Increment=4096,Value=Math.Max(8192,Math.Min(2000000,options.ContextTokens))};field("模型上下文窗口 Token 数（按服务商实际值填写）",context);
            var output=new NumericUpDown{Minimum=1024,Maximum=32768,Increment=1024,Value=Math.Max(1024,Math.Min(32768,options.OutputReserveTokens))};field("预留回复 Token 数（同时作为回复长度上限）",output);
            var note=new Label{AutoSize=true,Dock=DockStyle.Top,Text="向量与关键词两路独立召回，再按排名融合和重复内容筛选。索引未建完时仍可使用已有结果，故障会明确提示；不把降级状态当作完整混合检索。原始记忆保持不变，索引单独保存。这里的上下文预算只约束聊天 API，不限制本地模型。",Margin=new Padding(0,16,0,12)};body.Controls.Add(note);body.SizeChanged+=delegate{note.MaximumSize=status.MaximumSize=new Size(Math.Max(250,body.ClientSize.Width-10),0);};
            var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,FlowDirection=FlowDirection.RightToLeft};var ok=new Button{Text="应用到记忆设置",AutoSize=true};var cancel=new Button{Text="取消",AutoSize=true,DialogResult=DialogResult.Cancel};bar.Controls.Add(ok);bar.Controls.Add(cancel);root.Controls.Add(bar,0,1);form.CancelButton=cancel;
            ok.Click+=delegate{try{if(output.Value>=context.Value/2)throw new Exception("回复预留须小于上下文窗口的一半。");options.ContextTokens=(int)context.Value;options.OutputReserveTokens=(int)output.Value;form.DialogResult=DialogResult.OK;form.Close();}catch(Exception e){MessageBox.Show(form,e.Message,"设置未应用");}};
            using(var timer=new System.Windows.Forms.Timer{Interval=1000}){timer.Tick+=delegate{if(progress!=null)status.Text=progress();};if(progress!=null)status.Text=progress();timer.Start();return form.ShowDialog(owner)==DialogResult.OK;}
        }}
    }
}
