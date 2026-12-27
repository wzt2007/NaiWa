using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Naiwa {
    sealed class ChatOptions {
        public bool Memory,Web,PowerShell,AllApproved;
        public bool Mcp=true;
        public ChatOptions ForNew(){return new ChatOptions{Memory=Memory,Web=Web,PowerShell=PowerShell,Mcp=Mcp,AllApproved=false};}
    }
    sealed class ChatSavedMessage {
        public string Id=Guid.NewGuid().ToString("N"),Role="",Text="",Process="";
        public List<List<ChatPart>> VersionParts=new List<List<ChatPart>>();public List<ChatPart> Parts=new List<ChatPart>();
        public List<string> Versions=new List<string>();public List<string> VersionProcesses=new List<string>();public int SelectedVersion;
        public List<Attachment> Attachments=new List<Attachment>();
    }
    sealed class ChatRecord {
        public int Format=1;public long Revision;
        public string Id=Guid.NewGuid().ToString("N"),Title="新聊天",Draft="",State="空闲",ParentId="",BranchMessageId="";
        public bool Named,Pinned,Archived,Temporary,Unread,Placeholder;
        public DateTime Created=DateTime.UtcNow,Updated=DateTime.UtcNow;public DateTime? Deleted;
        public ChatOptions Options=new ChatOptions();
        public List<ChatSavedMessage> Messages=new List<ChatSavedMessage>();
        public List<Attachment> DraftAttachments=new List<Attachment>();
    }
    sealed class ChatHeader {
        public string Id="",Title="",State="";public bool Pinned,Archived,Unread;public DateTime Updated;public DateTime? Deleted;
        public static ChatHeader From(ChatRecord record){return new ChatHeader{Id=record.Id,Title=record.Title,State=record.State,Pinned=record.Pinned,Archived=record.Archived,Unread=record.Unread,Updated=record.Updated,Deleted=record.Deleted};}
        public override string ToString(){return (Pinned?"★ ":"")+(Unread?"● ":"")+Title+(State=="空闲"||State=="完成"?"":"  · "+State);}
    }
    // One independently recoverable document per conversation; the small header is only a listing cache.
    // Never enumerate or rewrite the user's legacy memory/archive in this store.
    sealed class ChatRepository {
        readonly string root;readonly object gate=new object();
        public ChatRepository(string root){this.root=Path.GetFullPath(root);Directory.CreateDirectory(this.root);}
        static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=64000000,RecursionLimit=100};}
        static void Id(string id){if(!Regex.IsMatch(id??"","^[a-f0-9]{32}$"))throw new InvalidDataException("聊天标识无效。");}
        string FileFor(string id,string name){Id(id);return Path.Combine(root,id,name);}
        static void Atomic(string path,string value){
            Directory.CreateDirectory(Path.GetDirectoryName(path));string temp=Path.Combine(Path.GetDirectoryName(path),".w-"+Guid.NewGuid().ToString("N")+".tmp");
            try{byte[] bytes=new UTF8Encoding(false,true).GetBytes(value);using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){stream.Write(bytes,0,bytes.Length);stream.Flush(true);}if(File.Exists(path))File.Replace(temp,path,path+".bak");else File.Move(temp,path);}
            finally{if(File.Exists(temp))File.Delete(temp);}
        }
        static T Read<T>(string path){if(new FileInfo(path).Length>64000000)throw new InvalidDataException("聊天文件超过读取上限，原文件保留。");return Json().Deserialize<T>(File.ReadAllText(path,new UTF8Encoding(false,true)));}
        static ChatRecord Validate(ChatRecord r,string id){
            if(r==null||r.Id!=id||r.Format!=1||r.Title==null||r.Draft==null||r.State==null||r.Messages==null||r.Options==null||r.DraftAttachments==null||r.Messages.Any(m=>m==null||m.Text==null||m.Process==null||!new[]{"user","assistant","notice"}.Contains(m.Role)))throw new InvalidDataException("聊天记录格式无效，原文件保留。");
            foreach(var m in r.Messages){if(m.VersionParts==null)m.VersionParts=new List<List<ChatPart>>();if(m.VersionParts.Any(v=>v==null||v.Any(p=>p==null||p.Text==null||!(p.Kind=="answer"||p.Kind=="process"))))throw new InvalidDataException("聊天版本分段格式无效，原件保留。");if(m.Parts==null)m.Parts=new List<ChatPart>();if(m.Parts.Any(p=>p==null||p.Text==null||!(p.Kind=="answer"||p.Kind=="process")))throw new InvalidDataException("聊天分段格式无效，原件保留。");if(m.Versions==null)m.Versions=new List<string>();if(m.VersionProcesses==null)m.VersionProcesses=new List<string>();if(m.Attachments==null)m.Attachments=new List<Attachment>();}
            return r;
        }
        string Blob(string id,string hash){if(!Regex.IsMatch(hash??"","^[a-f0-9]{64}$"))throw new InvalidDataException("附件标识无效。");return FileFor(id,Path.Combine("attachments",hash+".json"));}
        Attachment PersistAttachment(string id,Attachment attachment){
            if(attachment==null)throw new InvalidDataException("附件无效。");
            if(!String.IsNullOrEmpty(attachment.StorageId)){if(!File.Exists(Blob(id,attachment.StorageId)))throw new IOException("聊天附件副本缺失，未覆盖聊天。");return new Attachment{Name=attachment.Name,Kind=attachment.Kind,Data="",StorageId=attachment.StorageId};}
            string data=attachment.Data??"";if(data.Length>8000000)throw new InvalidDataException("附件内容过大。");string hash=MemoryFiles.Hash(data),file=Blob(id,hash);if(!File.Exists(file))Atomic(file,Json().Serialize(data));
            attachment.StorageId=hash;return new Attachment{Name=attachment.Name,Kind=attachment.Kind,Data="",StorageId=hash};
        }
        void RestoreDrafts(ChatRecord record){foreach(var attachment in record.DraftAttachments){if(String.IsNullOrEmpty(attachment.StorageId))continue;string data=Read<string>(Blob(record.Id,attachment.StorageId));if(data==null||data.Length>8000000||MemoryFiles.Hash(data)!=attachment.StorageId)throw new InvalidDataException("草稿附件副本校验失败，原记录保留。");attachment.Data=data;}}
        string SerializeRecord(ChatRecord record){
            var drafts=record.DraftAttachments;var originals=record.Messages.Select(x=>x.Attachments).ToArray();
            try{record.DraftAttachments=drafts.Select(x=>PersistAttachment(record.Id,x)).ToList();for(int i=0;i<record.Messages.Count;i++)record.Messages[i].Attachments=originals[i].Select(x=>PersistAttachment(record.Id,x)).ToList();return Json().Serialize(record);}
            finally{record.DraftAttachments=drafts;for(int i=0;i<record.Messages.Count;i++)record.Messages[i].Attachments=originals[i];}
        }

        string PurgeMarker(string id){Id(id);return Path.Combine(root,".deleted-"+id);}
        public bool IsPurged(string id){return File.Exists(PurgeMarker(id));}
        void RequirePresent(string id){if(IsPurged(id))throw new IOException("该聊天已请求彻底删除，禁止恢复或重新保存。若删除未完成，请在已删除列表中重试彻底删除。");}
        static void NoLinks(string path){for(var dir=new DirectoryInfo(path);dir!=null;dir=dir.Parent)if(dir.Exists&&(dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("聊天目录包含链接，停止删除以保护其他文件。");}
        static void CheckTree(string directory){NoLinks(directory);foreach(string path in Directory.GetFileSystemEntries(directory)){var attr=File.GetAttributes(path);if((attr&FileAttributes.ReparsePoint)!=0)throw new IOException("聊天目录包含链接，未删除。");if((attr&FileAttributes.Directory)!=0)CheckTree(path);}}
        public void Purge(string id){lock(gate){
            Id(id);string directory=Path.GetDirectoryName(FileFor(id,"thread.json"));NoLinks(root);
            if(!Directory.Exists(directory)){if(IsPurged(id))return;throw new IOException("聊天目录不存在。");}
            CheckTree(directory);
            if(!IsPurged(id)){var current=Validate(Read<ChatRecord>(FileFor(id,"thread.json")),id);if(!current.Deleted.HasValue)throw new InvalidOperationException("请先将聊天移到已删除，再彻底删除。");
                using(var marker=new FileStream(PurgeMarker(id),FileMode.CreateNew,FileAccess.Write,FileShare.None)){marker.Flush(true);}}
            // The empty marker prevents stale runtimes from recreating content after a crash.
            Directory.Delete(directory,true);
            Diagnostics.Write("chat.purge.completed","id="+id+" scope=conversation attachmentsAndBackups=true sharedMemoryPreserved=true");
        }}
        public ChatRecord Load(string id){lock(gate){RequirePresent(id);var record=Validate(Read<ChatRecord>(FileFor(id,"thread.json")),id);RestoreDrafts(record);return record;}}
        public ChatRecord RecoverBackup(string id){lock(gate){RequirePresent(id);var path=FileFor(id,"thread.json");var restored=Validate(Read<ChatRecord>(path+".bak"),id);if(File.Exists(path))File.Copy(path,path+".damaged-"+DateTime.UtcNow.ToString("yyyyMMddHHmmss"),false);RestoreDrafts(restored);restored.State="从备份恢复；请核对最近消息";Atomic(path,SerializeRecord(restored));Atomic(FileFor(id,"header.json"),Json().Serialize(ChatHeader.From(restored)));return restored;}}
        public List<ChatHeader> List(){lock(gate){var result=new List<ChatHeader>();foreach(string dir in Directory.GetDirectories(root)){string id=Path.GetFileName(dir);if(!Regex.IsMatch(id,"^[a-f0-9]{32}$"))continue;try{if(IsPurged(id)){result.Add(new ChatHeader{Id=id,Title="删除未完成",State="右键重试彻底删除",Deleted=DateTime.UtcNow,Updated=Directory.GetLastWriteTimeUtc(dir)});continue;}string h=Path.Combine(dir,"header.json");ChatHeader row=null;try{if(File.Exists(h)&&File.GetLastWriteTimeUtc(h)>=File.GetLastWriteTimeUtc(Path.Combine(dir,"thread.json")))row=Read<ChatHeader>(h);}catch{}if(row==null||row.Id!=id||row.Title==null||row.State==null){row=ChatHeader.From(Validate(Read<ChatRecord>(Path.Combine(dir,"thread.json")),id));}result.Add(row);}catch{result.Add(new ChatHeader{Id=id,Title="记录需要恢复",State="读取失败",Updated=Directory.GetLastWriteTimeUtc(dir)});}}return result.OrderByDescending(x=>x.Pinned).ThenByDescending(x=>x.Updated).ToList();}}
        public void Save(ChatRecord record){if(record.Temporary||record.Placeholder)return;lock(gate){
            RequirePresent(record.Id);Validate(record,record.Id);string path=FileFor(record.Id,"thread.json");
            if(File.Exists(path)){var current=Validate(Read<ChatRecord>(path),record.Id);if(current.Revision!=record.Revision)throw new IOException("聊天已被其他窗口更新，停止覆盖；请重新打开。");}
            else if(record.Revision!=0)throw new IOException("聊天原文件缺失，停止覆盖；请检查备份。");
            long before=record.Revision;record.Revision++;record.Updated=DateTime.UtcNow;
            try{Atomic(path,SerializeRecord(record));}catch{record.Revision=before;throw;}
            // A missing/stale header can be rebuilt; it never authorizes overwriting conversation content.
            Atomic(FileFor(record.Id,"header.json"),Json().Serialize(ChatHeader.From(record)));
        }}
        public ChatRecord New(bool temporary,ChatOptions inherit=null){var record=new ChatRecord{Temporary=temporary,Options=inherit==null?new ChatOptions():inherit.ForNew()};if(temporary){record.Title="临时聊天";record.Options.Memory=false;}Save(record);return record;}
        public ChatRecord Branch(ChatRecord source,string messageId){int index=source.Messages.FindIndex(x=>x.Id==messageId);if(index<0)throw new InvalidOperationException("分支起点不存在。");var next=new ChatRecord{Title=source.Title+" · 分支",ParentId=source.Id,BranchMessageId=messageId,Options=source.Options.ForNew()};foreach(var m in source.Messages.Take(index+1).Where(m=>m.Role=="user"||m.Role=="assistant"))next.Messages.Add(new ChatSavedMessage{Role=m.Role,Text=m.Text});Save(next);return next;}
        public static string Export(ChatRecord record){var text=new StringBuilder("# "+record.Title+"\n\n");foreach(var m in record.Messages){text.Append("## ").Append(m.Role=="user"?"你":m.Role=="assistant"?"奶蛙":"提示").Append("\n\n").Append(m.Text).Append("\n\n");if(m.Attachments.Count>0)text.Append("附件：").Append(String.Join("、",m.Attachments.Select(a=>a.Name))).Append("\n\n");}return text.ToString();}
        public static bool WasRunning(string state){return new[]{"回答中","操作中","等待批准","排队中","停止中","后台命令运行中"}.Contains(state)||(state??"").StartsWith("等待资源");}
        public static void MarkInterrupted(ChatRecord r){if(!WasRunning(r.State))return;r.State="上次中断，未自动重试";r.Unread=true;r.Options.AllApproved=false;}
    }
    sealed class ChatRunScope:IDisposable {
        static readonly AsyncLocal<ChatRunScope> local=new AsyncLocal<ChatRunScope>();
        readonly ChatRunScope previous;
        public readonly string Id,Title;public readonly bool Temporary;public readonly Action<string> State;
        public static ChatRunScope Current{get{return local.Value;}}
        public ChatRunScope(string id,string title,bool temporary,Action<string> state){previous=local.Value;Id=id;Title=title;Temporary=temporary;State=state;local.Value=this;}
        public void Dispose(){local.Value=previous;}
    }
    // Resource locks are held by executions, not by whichever chat happens to be displayed.
    sealed class ChatResourceRequest {
        public string Key="*";public bool Write=true;
        public bool Conflicts(ChatResourceRequest other){return (Write||other.Write)&&(Key=="*"||other.Key=="*"||String.Equals(Key,other.Key,StringComparison.OrdinalIgnoreCase)||(Key.StartsWith("file:")&&other.Key.StartsWith("file:")&&(Key.StartsWith(other.Key.TrimEnd('\\','/')+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||other.Key.StartsWith(Key.TrimEnd('\\','/')+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))));}
    }
    static class ChatExecutionCoordinator {
        sealed class Held:IDisposable {public string Owner,Title;public ChatResourceRequest Resource;public void Dispose(){lock(gate){held.Remove(this);Pulse();}}}
        static readonly object gate=new object();static readonly List<Held> held=new List<Held>();
        static TaskCompletionSource<bool> changed=Signal();static readonly SemaphoreSlim generations=new SemaphoreSlim(2,2);
        static TaskCompletionSource<bool> Signal(){return new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);}
        static void Pulse(){var prior=changed;changed=Signal();prior.TrySetResult(true);}
        sealed class Slot:IDisposable{public void Dispose(){generations.Release();}}
        public static async Task<IDisposable> Generation(CancellationToken token){await generations.WaitAsync(token);return new Slot();}
        static async Task Wait(Task pending,CancellationToken token){var cancelled=Signal();using(token.Register(()=>cancelled.TrySetCanceled())){await await Task.WhenAny(pending,cancelled.Task);}token.ThrowIfCancellationRequested();}
        public static async Task<IDisposable> Acquire(string owner,string title,ChatResourceRequest resource,CancellationToken token,Action<string> progress){
            while(true){token.ThrowIfCancellationRequested();Task pending;string blocker;lock(gate){var conflict=held.FirstOrDefault(h=>resource.Conflicts(h.Resource));if(conflict==null){var item=new Held{Owner=owner,Title=title,Resource=resource};held.Add(item);return item;}blocker=conflict.Title;pending=changed.Task;}if(progress!=null)progress("等待资源："+blocker);await Wait(pending,token);}
        }
        public static ChatResourceRequest Resource(string name,Dictionary<string,object> args,bool readOnly){
            if(new[]{"inspect_self","read_context","describe_tool","read_web_page","day_history","operation_control"}.Contains(name))return null;
            if(name=="command_session")return null;
            if(new[]{"read_local_file","write_text_file","edit_text_file","workspace_file"}.Contains(name)){
                string path=WebJson.S(args,"path");if(path.Length>0)try{return new ChatResourceRequest{Key="file:"+Path.GetFullPath(path),Write=name!="read_local_file"&&!readOnly};}catch{}
            }
            if(readOnly)return new ChatResourceRequest{Key="*",Write=false};
            return new ChatResourceRequest{Key="*",Write=true};
        }
        public static async Task<IDisposable> Tool(string name,Dictionary<string,object> args,bool readOnly,CancellationToken token){var scope=ChatRunScope.Current;var resource=Resource(name,args,readOnly);if(scope==null||resource==null)return null;var lease=await Acquire(scope.Id,scope.Title,resource,token,scope.State);if(scope.State!=null)scope.State("操作中");return lease;}
    }
}
