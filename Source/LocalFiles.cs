using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
namespace Naiwa {
    static class LocalFiles {
        public static string Canonical(string input){
            if(String.IsNullOrWhiteSpace(input)||!Regex.IsMatch(input,@"^[a-zA-Z]:[\\/]")||input.StartsWith(@"\\")||input.IndexOf(':',2)>=0)throw new Exception("只接受本机普通文件的绝对路径，不支持设备、网络共享或备用数据流。");
            string path=Path.GetFullPath(input);
            for(string current=path;!String.IsNullOrEmpty(current);current=Path.GetDirectoryName(current))if((File.Exists(current)||Directory.Exists(current))&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new Exception("只读工具不跟随符号链接或目录联接。");return path;
        }
        public static bool Sensitive(string path){
            string lower=path.ToLowerInvariant();
            return Regex.IsMatch(lower,@"(password|passwd|credential|secret|token|cookie|login data|web data|wallet|private|id_rsa|id_ed25519|\.env($|\.)|\.ssh[\\/]|\.aws[\\/]|\.azure[\\/]|\.kube[\\/]|密码|密钥|凭据|身份证|银行卡|病历)")||new[]{".pem",".key",".pfx",".p12",".kdbx"}.Contains(Path.GetExtension(lower))||lower.Contains(@"\appdata\")||lower.Contains(@"\windows\")||lower.Contains(@"\programdata\")||lower.Contains(@"\.git\");
        }
        static bool Confirm(Form owner,string path){if(ToolApproval.AutoOperations(owner,"sensitive_read",CancellationToken.None))return true;Diagnostics.Write("files.approval","sensitive=true pathHash="+WebJson.Hash(path));return MessageBox.Show(owner,"此路径可能包含敏感数据：\n"+path+"\n是否允许读取并发送给当前 API？不会修改文件。","敏感文件读取确认",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;}
        public static Task<string> Read(Form owner,Dictionary<string,object> args,CancellationToken token,string memoryRoot){return ReliableFiles.Read(owner,args,token,memoryRoot);}
    }
}
