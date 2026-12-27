using System;
using System.Collections.Generic;
using System.IO;
namespace Naiwa {
    static class HostEnvironment {
        public static object Inspect(){var found=new Dictionary<string,string>();string[] roots=(Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator);foreach(string name in new[]{"powershell.exe","pwsh.exe","git.exe","python.exe","node.exe","npm.cmd","npx.cmd","dotnet.exe","rg.exe"})foreach(string raw in roots){try{string root=raw.Trim().Trim('"');if(!Path.IsPathRooted(root))continue;string path=Path.Combine(root,name);if(File.Exists(path)){found[name]=path;break;}}catch{}}
            return new{os=Environment.OSVersion.VersionString,is64Bit=Environment.Is64BitOperatingSystem,shell="Windows PowerShell 5.1",discoveredExecutables=found,notice="仅按PATH查看文件是否存在；没有执行程序、不代表版本或依赖可用。命令会话必须提供明确工作目录。"};}
    }
}
