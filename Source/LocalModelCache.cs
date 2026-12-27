using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
namespace Naiwa {
    static class LocalModelCache {
        static string Hash(string file,CancellationToken token){using(var input=File.OpenRead(file))using(var sha=SHA256.Create()){var buffer=new byte[81920];int count;while((count=input.Read(buffer,0,buffer.Length))>0){token.ThrowIfCancellationRequested();sha.TransformBlock(buffer,0,count,buffer,0);}sha.TransformFinalBlock(buffer,0,0);return BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant();}}
        internal static string Ensure(string root,Dictionary<string,string> manifest,Func<Stream> open,CancellationToken token,string mutexName){
            root=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);UpgradeSourceTree.Plain(root);token.ThrowIfCancellationRequested();
            if(manifest==null||manifest.Count==0||manifest.Count>10000)throw new InvalidDataException("本地模型清单无效");
            var expected=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var item in manifest){string name=UpgradeSourceTree.Name(item.Key);if(expected.ContainsKey(name)||!System.Text.RegularExpressions.Regex.IsMatch(item.Value??"","^[a-fA-F0-9]{64}$"))throw new InvalidDataException("本地模型清单无效");expected.Add(name,item.Value.ToLowerInvariant());}
            using(var mutex=new Mutex(false,mutexName)){bool locked=false;try{
                try{int selected=WaitHandle.WaitAny(new WaitHandle[]{mutex,token.WaitHandle},TimeSpan.FromMinutes(3));if(selected==1)throw new OperationCanceledException(token);locked=selected==0;}catch(AbandonedMutexException){locked=true;}if(!locked)throw new IOException("本地模型正在准备，请稍后重试。");token.ThrowIfCancellationRequested();
                var missing=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var item in expected){token.ThrowIfCancellationRequested();string dest=Path.Combine(root,item.Key);UpgradeSourceTree.Plain(dest);if(!File.Exists(dest)||Hash(dest,token)!=item.Value)missing.Add(item.Key);}
                if(missing.Count==0)return root;
                using(var stream=open())using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)){
                    var entries=new Dictionary<string,ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                    foreach(var entry in zip.Entries){token.ThrowIfCancellationRequested();string name=UpgradeSourceTree.Name(entry.FullName);if(!expected.ContainsKey(name)||entries.ContainsKey(name)||((entry.ExternalAttributes>>16)&0xF000)==0xA000)throw new InvalidDataException("本地运行包清单不匹配");entries.Add(name,entry);}
                    if(entries.Count!=expected.Count)throw new InvalidDataException("本地运行包不完整");
                    foreach(string name in missing){token.ThrowIfCancellationRequested();string dest=Path.Combine(root,name);UpgradeSourceTree.Plain(dest);Directory.CreateDirectory(Path.GetDirectoryName(dest));string temp=dest+".partial";UpgradeSourceTree.Plain(temp);
                        try{using(var input=entries[name].Open())using(var output=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None)){var buffer=new byte[81920];int count;while((count=input.Read(buffer,0,buffer.Length))>0){token.ThrowIfCancellationRequested();output.Write(buffer,0,count);}}
                            if(Hash(temp,token)!=expected[name])throw new InvalidDataException("本地模型校验失败");token.ThrowIfCancellationRequested();if(File.Exists(dest))File.Replace(temp,dest,null);else File.Move(temp,dest);
                        }finally{if(File.Exists(temp))File.Delete(temp);}
                    }
                }
                Diagnostics.Write("memory.local_model.repair","files="+missing.Count+" verified=true network=false");return root;
            }finally{if(locked)mutex.ReleaseMutex();}}
        }
    }
}
