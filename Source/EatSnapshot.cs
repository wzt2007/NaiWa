using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;
namespace Naiwa {
    sealed class EatSnapshot {
        internal bool Directory;internal int Files,Folders;internal long Bytes;internal string Hash;
        internal static EatSnapshot Capture(string path,Config config){PetInteractions.ValidatePath(path,config);var result=new EatSnapshot{Directory=System.IO.Directory.Exists(path)};var watch=Stopwatch.StartNew();
            using(var hash=SHA256.Create()){var pending=new Stack<string>();pending.Push(path);int count=0;while(pending.Count>0){if(++count>50000||watch.Elapsed.TotalSeconds>12)throw new IOException("这个目录内容太多，暂时无法完成确认检查；没有回收任何内容。");string current=pending.Pop();var attributes=File.GetAttributes(current);if((attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("目录里有链接或云占位内容，暂时不能整包吃掉。");bool directory=(attributes&FileAttributes.Directory)!=0;
                    FileSystemInfo info=directory?(FileSystemInfo)new DirectoryInfo(current):new FileInfo(current);long length=directory?0:((FileInfo)info).Length;
                    if(directory){result.Folders++;var children=System.IO.Directory.GetFileSystemEntries(current);Array.Sort(children,StringComparer.Ordinal);for(int i=children.Length-1;i>=0;i--)pending.Push(children[i]);}else{result.Files++;result.Bytes+=length;}
                    byte[] metadata=Encoding.UTF8.GetBytes(current.Substring(path.Length)+"|"+(int)attributes+"|"+length+"|"+info.CreationTimeUtc.Ticks+"|"+info.LastWriteTimeUtc.Ticks+"\n");hash.TransformBlock(metadata,0,metadata.Length,metadata,0);
                }hash.TransformFinalBlock(new byte[0],0,0);result.Hash=BitConverter.ToString(hash.Hash).Replace("-","");}
            return result;
        }
    }
}
