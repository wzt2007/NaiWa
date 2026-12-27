using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
namespace Naiwa {
    static class BudgetChecks {
        static int count;static void Check(bool ok,string label){if(!ok)throw new Exception(label);count++;Console.WriteLine("PASS: "+label);}
        static int Main(string[] args){try{string root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);typeof(PetData).GetField("Root").SetValue(null,root);typeof(Diagnostics).GetField("Folder").SetValue(null,Path.Combine(root,"Logs"));Run(root,args[1]);Console.WriteLine("TOTAL PASS: "+count);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
        static void Run(string root,string project){var c=new Config();var json=new JavaScriptSerializer();string original=json.Serialize(c.Memory);
            Check(Providers.ContextTextLimit(c,17943,0)==167982,"reported 83991 limit becomes 167982");
            Check(Providers.ContextTextLimit(c,0,0)==132096,"no-memory budget doubles");
            c.MemoryContext="isolated test context";long old=Math.Min(200000L,15000+c.Memory.HotTokens+c.Memory.RecallTokens+24000L+2048);Check(Providers.ContextTextLimit(c,10000,5000)==old*2,"memory-enabled formula doubles without changing saved options");
            Check(Providers.ContextTextLimit(c,300000,0)==400000,"hard ceiling doubles to 400000");c.MemoryContext="";
            string content=new string('x',68412);var payload=new{messages=new[]{new{role="system",content=new string('s',17937)},new{role="user",content=content}}};string before=json.Serialize(payload);
            using(var request=Providers.Request(c,payload,false)){string body=request.Content.ReadAsStringAsync().GetAwaiter().GetResult();Check(body.Contains(content),"86359-byte request passes and latest input is preserved");}
            Check(json.Serialize(payload)==before,"source conversation is unchanged");
            bool rejected=false;try{using(var request=Providers.Request(c,new{messages=new[]{new{role="user",content=new string('x',450000)}}},false)){} }catch(Exception e){rejected=e.Message.Contains("文本预算");}Check(rejected,"oversized requests still respect enlarged guard");
            Check(json.Serialize(c.Memory)==original,"personal memory options are unchanged");
            string logs=String.Join("\n",Directory.GetFiles(Path.Combine(root,"Logs"),"*",SearchOption.AllDirectories).Select(File.ReadAllText));Check(logs.Contains("limitBytes=167982")&&logs.Contains("budgetMultiplier=2")&&logs.Contains("maximumLimitBytes=400000"),"budget diagnostics show actual limit, multiplier and ceiling");
            var tools=new AgentTools(null,()=>null,()=>null);try{string state=json.Serialize(tools.State(false));Check(state.Contains("\"textBudgetMultiplier\":2")&&state.Contains("\"maximumTextBudgetBytes\":400000"),"conversation self-inspection exposes enlarged budget");}finally{tools.Mcp.Dispose();}
            var release=Assembly.LoadFile(Path.Combine(project,"NaiwaPet.exe"));var method=release.GetType("Naiwa.Breeding").GetMethod("Export",BindingFlags.NonPublic|BindingFlags.Static);string path=(string)method.Invoke(null,new object[]{root,Path.Combine(project,"NaiwaPet.exe")});using(var zip=System.IO.Compression.ZipFile.OpenRead(path)){Check(zip.Entries.Count==5&&!zip.Entries.Any(e=>e.FullName.Contains("services.json")||e.FullName.Contains("memory.json")),"release breeding package keeps five-file allowlist");using(var reader=new StreamReader(zip.Entries.First(e=>e.FullName.EndsWith("使用手册.md")).Open())){string manual=reader.ReadToEnd();Check(manual.Contains("capability-tools-68")&&manual.Contains("167982"),"breeding package embeds updated budget manual");}}
        }
    }
}
