using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Collections.Generic;
using System.Threading;
namespace Naiwa {
    static class FileContentHints {
        static string Trim(string value,int limit){return value.Length<=limit?value:value.Substring(0,limit);}
        internal static string Read(string path,int limit,CancellationToken token){
            token.ThrowIfCancellationRequested();if(limit<1)return "摘要总预算已用完";
            string name=Path.GetFileName(path).ToLowerInvariant(),ext=Path.GetExtension(path).ToLowerInvariant();
            if(System.Text.RegularExpressions.Regex.IsMatch(name,@"(^\.env|secret|credential|password|id_rsa|id_ed25519|\.pem$|\.key$|token|settings\.json)"))return "可能包含凭据，仅按名称判断，不读取正文";
            try{
                if(Directory.Exists(path))return Trim("目录内条目（未递归）："+String.Join("、",Directory.EnumerateFileSystemEntries(path).Take(16).Select(Path.GetFileName)),limit);
                var info=new FileInfo(path);
                if(new[]{".txt",".md",".csv",".cs",".py",".js",".ts",".html",".css",".cpp",".c",".h",".sql",".json",".xml",".yaml",".yml"}.Contains(ext)){
                    using(var reader=new StreamReader(path,Encoding.UTF8,true)){char[] chars=new char[Math.Min(1600,limit)];int n=reader.ReadBlock(chars,0,chars.Length);string text=new string(chars,0,n);if(text.Contains("\0"))return "非文本内容，未提取";
                        text=String.Join("\n",text.Split('\n').Where(line=>!System.Text.RegularExpressions.Regex.IsMatch(line,@"(?i)(api[_-]?key|password|secret|bearer|access[_-]?token|sk-[a-z0-9]{12})")));return Trim("正文节选："+text,limit);}
                }
                if(new[]{".docx",".pptx",".xlsx",".zip"}.Contains(ext)&&info.Length<32*1024*1024){
                    using(var zip=ZipFile.OpenRead(path)){
                        if(ext==".zip")return Trim("压缩包条目（未解压）："+String.Join("、",zip.Entries.Take(24).Select(e=>e.FullName)),limit);
                        var output=new StringBuilder();foreach(var entry in zip.Entries.Where(e=>ext==".docx"?e.FullName=="word/document.xml":ext==".xlsx"?e.FullName=="xl/sharedStrings.xml"||e.FullName=="xl/workbook.xml":e.FullName.StartsWith("ppt/slides/slide")&&e.FullName.EndsWith(".xml")).Take(3)){
                            token.ThrowIfCancellationRequested();if(entry.Length>2000000)continue;using(var stream=entry.Open())using(var xml=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=2000000}))while(xml.Read()&&output.Length<limit){if(xml.NodeType==XmlNodeType.Text)output.Append(xml.Value).Append(' ');}if(output.Length>=limit)break;
                        }return output.Length>0?Trim("文档内容节选："+output,limit):"文档未提取到正文，不能推断未读取的内容";
                    }
                }
                return "此格式暂无正文提取；仅有名称和格式证据，不得编造内容";
            }catch(OperationCanceledException){throw;}catch(Exception e){Diagnostics.Write("pet.organize.content","read=false type="+e.GetType().Name);return "未能读取内容；仅有名称和格式证据";}
        }
    }
}
