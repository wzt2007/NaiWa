using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
namespace Naiwa {
 static class McpEncodingChecks {
  static JavaScriptSerializer J=new JavaScriptSerializer();static int passed;
  static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS "+(++passed)+" "+name);}
  static int Main(string[] args){try{if(args[0]=="--server"){Server();return 0;}string root=args[0];Directory.CreateDirectory(root);typeof(PetData).GetField("Root").SetValue(null,root);typeof(Diagnostics).GetField("Folder").SetValue(null,Path.Combine(root,"Logs"));foreach(var encoding in new[]{new UTF8Encoding(true),new UTF8Encoding(false),Encoding.GetEncoding(936)}){
    Console.InputEncoding=encoding;int cp=Console.InputEncoding.CodePage,preamble=Console.InputEncoding.GetPreamble().Length;
    using(var manager=new McpManager(null,Path.Combine(root,"mcp-"+passed+".json"))){var s=new McpService{Name="encoding fixture",Command=Assembly.GetExecutingAssembly().Location,Arguments="--server"};manager.SaveService(s);manager.Start(s.Id,CancellationToken.None).GetAwaiter().GetResult();Check(s.Connected&&s.Tools.Count==1,"first JSON packet has no BOM under codepage "+cp+" preamble "+preamble);Check(Console.InputEncoding.CodePage==cp&&Console.InputEncoding.GetPreamble().Length==preamble,"caller input encoding restored");}
   }Console.WriteLine("TOTAL PASS: "+passed);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
  static void Server(){Console.InputEncoding=new UTF8Encoding(false);Console.OutputEncoding=new UTF8Encoding(false);string line;while((line=Console.ReadLine())!=null){if(line.Length>0&&line[0]=='\uFEFF')throw new Exception("Unexpected leading BOM in first MCP request");var request=J.Deserialize<Dictionary<string,object>>(line);if(!request.ContainsKey("id"))continue;string method=Convert.ToString(request["method"]);if(method=="server/discover"){Console.WriteLine(J.Serialize(new{jsonrpc="2.0",id=request["id"],error=new{code=-32601,message="unsupported"}}));continue;}object result=method=="initialize"?(object)new{protocolVersion="2025-11-25",capabilities=new{tools=new{}},serverInfo=new{name="strict encoding",version="1"}}:new{tools=new[]{new{name="test_read",inputSchema=new{type="object",properties=new{}}}}};Console.WriteLine(J.Serialize(new{jsonrpc="2.0",id=request["id"],result=result}));Console.Out.Flush();}}
 }
}
