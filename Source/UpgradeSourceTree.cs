using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
namespace Naiwa {
    // Shared by the application and the independent installer. Nested files are
    // preserved and sealed, while the proposal editor retains its existing scope.
    internal static class UpgradeSourceTree {
        const long MaxFile = 30000000, MaxTotal = 300000000;
        internal static void Plain(string path) {
            for(string p=Path.GetFullPath(path); !String.IsNullOrEmpty(p); p=Path.GetDirectoryName(p))
                if((File.Exists(p)||Directory.Exists(p)) && (File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0) throw new IOException("源码路径不允许链接");
        }
        internal static string Name(string name) {
            if(name!=null)name=name.Replace('\\','/');
            if(String.IsNullOrEmpty(name)||name.StartsWith("/")||name.Length>220) throw new IOException("源码相对路径无效："+name);
            foreach(string part in name.Split('/')) {
                string stem=part.Split('.')[0].ToUpperInvariant();
                if(part.Length==0||part=="."||part==".."||part.EndsWith(".")||part.EndsWith(" ")||part.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
                    new[]{"CON","PRN","AUX","NUL"}.Contains(stem)||System.Text.RegularExpressions.Regex.IsMatch(stem,"^(COM|LPT)[0-9]$")) throw new IOException("源码相对路径无效："+name);
            }
            return name;
        }
        internal static string Relative(string root,string file) {return Name(Path.GetFullPath(file).Substring(Path.GetFullPath(root).TrimEnd('\\','/').Length+1).Replace('\\','/'));}
        static void Walk(string root,List<string> files) {
            Plain(root);
            foreach(string file in Directory.GetFiles(root)){Plain(file);files.Add(file);if(files.Count>10000)throw new IOException("源码文件过多");}
            foreach(string dir in Directory.GetDirectories(root))Walk(dir,files);
        }
        internal static string[] Files(string root) {
            var files=new List<string>();Walk(root,files);long total=0;
            foreach(string file in files){Name(Relative(root,file));long size=new FileInfo(file).Length;total+=size;if(size>MaxFile||total>MaxTotal)throw new IOException("源码超过大小限制");}
            return files.OrderBy(x=>Relative(root,x),StringComparer.Ordinal).ToArray();
        }
        static string Hash(byte[] bytes){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        internal static string Seal(string root){return Hash(Encoding.UTF8.GetBytes(String.Join("\n",Files(root).Select(x=>Relative(root,x)+":"+Hash(File.ReadAllBytes(x))))));}
        internal static void Copy(string source,string target) {
            string[] files=Files(source);Plain(target);Directory.CreateDirectory(target);
            foreach(string file in files){string dest=Path.Combine(target,Relative(source,file));Plain(dest);Directory.CreateDirectory(Path.GetDirectoryName(dest));File.Copy(file,dest,false);}
        }
        internal static void Extract(ZipArchive zip,string target) {
            Plain(target);if(Directory.Exists(target)&&Directory.EnumerateFileSystemEntries(target).Any())throw new IOException("源码解压目标必须为空");
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);long total=0;
            if(zip.Entries.Count>10000)throw new IOException("源码归档条目过多");
            foreach(var entry in zip.Entries){string raw=entry.FullName.Replace('\\','/');bool dir=raw.EndsWith("/");string name=Name(dir?raw.Substring(0,raw.Length-1):raw);
                if(((entry.ExternalAttributes>>16)&0xF000)==0xA000||(entry.ExternalAttributes&0x400)!=0)throw new IOException("源码归档不允许链接");
                if(!seen.Add(name)||entry.Length>MaxFile||(dir&&entry.Length!=0))throw new IOException("源码归档条目无效");
                total+=entry.Length;if(total>MaxTotal)throw new IOException("源码归档过大");if(!dir)files.Add(name);
            }
            foreach(string name in seen){string parent=name;while(parent.Contains("/")){parent=parent.Substring(0,parent.LastIndexOf('/'));if(files.Contains(parent))throw new IOException("源码归档路径冲突");}}
            Directory.CreateDirectory(target);
            foreach(var entry in zip.Entries){string raw=entry.FullName.Replace('\\','/');bool dir=raw.EndsWith("/");string dest=Path.Combine(target,Name(dir?raw.Substring(0,raw.Length-1):raw));Plain(dest);
                if(dir){Directory.CreateDirectory(dest);continue;}Directory.CreateDirectory(Path.GetDirectoryName(dest));
                using(var input=entry.Open())using(var output=new FileStream(dest,FileMode.CreateNew)){byte[] buffer=new byte[81920];long written=0;int count;while((count=input.Read(buffer,0,buffer.Length))>0){written+=count;if(written>entry.Length||written>MaxFile)throw new IOException("源码条目长度不符");output.Write(buffer,0,count);}if(written!=entry.Length)throw new IOException("源码条目不完整");}
            }
        }
    }
}
