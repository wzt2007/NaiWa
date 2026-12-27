using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
namespace Naiwa {
    static class PowerShellOutput {
        internal static string Clean(string text){if(String.IsNullOrEmpty(text)||text.IndexOf("#< CLIXML",StringComparison.Ordinal)<0)return text??"";int removed=0;
            string cleaned=Regex.Replace(text,@"#< CLIXML\s*(<Objs\b[\s\S]*?</Objs>)",match=>{
                try{var settings=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=1000000};XDocument document;using(var reader=XmlReader.Create(new StringReader(match.Groups[1].Value),settings))document=XDocument.Load(reader);var result=new StringBuilder();
                    foreach(var element in document.Root.Elements()){string stream=(string)element.Attribute("S")??"";if(stream.Equals("progress",StringComparison.OrdinalIgnoreCase)){removed++;continue;}
                        string value=element.Name.LocalName=="S"?element.Value:element.Elements().Where(x=>x.Name.LocalName=="ToString").Select(x=>x.Value).FirstOrDefault();
                        if(value==null)value=element.Value;
                        value=Regex.Replace(value,@"_x([0-9a-fA-F]{4})_",m=>((char)Convert.ToInt32(m.Groups[1].Value,16)).ToString());if(!String.IsNullOrWhiteSpace(value))result.AppendLine(value.Trim());
                    }return result.ToString();
                }catch(Exception e){Diagnostics.Write("powershell.clixml","phase=unparsed type="+e.GetType().Name);return match.Value;}
            });Diagnostics.Write("powershell.clixml","progressRemoved="+removed+" inputCharacters="+text.Length+" outputCharacters="+cleaned.Length);return cleaned.Trim();
        }
        internal static bool Failed(string result){foreach(Match m in Regex.Matches(result??"",@"退出码[：:]\s*(-?\d+)"))if(m.Groups[1].Value!="0")return true;return false;}
    }
}
