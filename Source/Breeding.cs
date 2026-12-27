using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Naiwa {
    // No marker preserves the existing installation's data location. Each export gets a new identity.
    static class PetData {
        public static readonly string Identity=ReadIdentity();
        static string ReadIdentity(){
            string marker=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"naiwa-newborn.id");
            if(!File.Exists(marker))return "";
            string value=File.ReadAllText(marker,Encoding.UTF8).Trim();Guid id;
            if(value.Length!=32 || !Guid.TryParseExact(value,"N",out id))throw new InvalidDataException("新生身份文件损坏，请重新解压完整分享包；不要删除身份文件后运行。");
            return id.ToString("N");
        }
        public static readonly string Root=Identity.Length==0
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NaiwaPet")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NaiwaPetNewborns",Identity);
        public static string MutexName {get{return "Local\\NaiwaPetDesktop"+(Identity.Length==0?"":"-"+Identity);}}
        public static string StartupEntry {get{return "NaiwaPet"+(Identity.Length==0?"":"-"+Identity);}}
    }

    static class Breeding {
        static bool exporting;
        public static async void Show(Form owner){
            if(exporting)return;
            using(var dialog=new FolderBrowserDialog{Description="选择新生奶蛙ZIP的保存文件夹；只导出程序和说明，不携带个人数据。",ShowNewFolderButton=true}){
                if(dialog.ShowDialog(owner)!=DialogResult.OK)return;
                string folder=dialog.SelectedPath;
                exporting=true;owner.UseWaitCursor=true;
                try {
                    string exe=Application.ExecutablePath;
                    string result=await Task.Run(()=>Export(folder,exe));
                    Diagnostics.Write("breed.export","build="+AgentTools.Build+" result=success");
                    if(!owner.IsDisposed)MessageBox.Show(owner,"新生奶蛙已生成：\n"+result+"\n\n完整解压后运行NaiwaPet.exe，由接收者填写自己的API Key。新生版使用独立数据身份，不继承你的记忆、角色、设置或密钥。", "繁殖完成");
                }catch(Exception e){Diagnostics.Error("breed.export",e);if(!owner.IsDisposed)MessageBox.Show(owner,"导出失败，未生成可分享的完整包：\n"+e.Message,"繁殖失败");}
                finally{exporting=false;if(!owner.IsDisposed)owner.UseWaitCursor=false;}
            }
        }
        static byte[] Resource(string name){using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(name)){if(stream==null)throw new InvalidDataException("程序缺少内置发布文件："+name+"；请使用完整新版程序。");using(var data=new MemoryStream()){stream.CopyTo(data);return data.ToArray();}}}
        static void Add(ZipArchive archive,string name,byte[] bytes){var entry=archive.CreateEntry("奶蛙新生版/"+name,CompressionLevel.Optimal);using(var stream=entry.Open())stream.Write(bytes,0,bytes.Length);}
        static string Hash(byte[] bytes){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        internal static string Export(string folder,string executable){
            string id=Guid.NewGuid().ToString("N");
            string path=Path.Combine(folder,"奶蛙-新生版-"+AgentTools.Build+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+id.Substring(0,8)+".zip");
            string temporary=path+".partial";
            // Explicit allowlist: never enumerate the installation, settings, memory or backup directories.
            byte[] exe=File.ReadAllBytes(executable),config=Resource("release.config"),manual=Resource("release.manual");
            string manifest="build="+AgentTools.Build+"\r\ncreatedLocal="+DateTimeOffset.Now.ToString("o")+"\r\nnewbornId="+id+"\r\nexeSha256="+Hash(exe)+"\r\nmanualSha256="+Hash(manual)+"\r\nconfigSha256="+Hash(config)+"\r\n";
            try{
                using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    using(var archive=new ZipArchive(stream,ZipArchiveMode.Create,true,Encoding.UTF8)){
                        Add(archive,"NaiwaPet.exe",exe);Add(archive,"NaiwaPet.exe.config",config);
                        Add(archive,"naiwa-newborn.id",Encoding.UTF8.GetBytes(id));
                        Add(archive,"奶蛙-Windows-完整使用手册.md",manual);
                        Add(archive,"版本与校验.txt",Encoding.UTF8.GetBytes(manifest));
                        Add(archive,"插件功能说明.txt",Encoding.UTF8.GetBytes("内置奶蛙插件格式1运行与管理功能。打开插件中心可导入插件、载入文字小助手示例或让奶蛙创建。新生版不继承已安装私人插件、插件权限、历史备份或运行内容；如需分享单个插件，请在原程序插件中心审阅后单独导出。DeepSeek Harness原生插件包不能直接导入。"));
                    }
                    stream.Flush(true);
                }
                File.Move(temporary,path);return path;
            }catch{try{if(File.Exists(temporary))File.Delete(temporary);}catch{}throw;}
        }
    }
}
