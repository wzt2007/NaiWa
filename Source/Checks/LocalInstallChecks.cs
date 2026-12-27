using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
namespace Naiwa {
 static class LocalInstallChecks {
  static int count;static string root,mutex="Local\\NaiwaInstallTest"+Guid.NewGuid().ToString("N");
  static string Hash(string s){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-","").ToLowerInvariant();}
  static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+(++count)+" "+label);}
  static MemoryStream Zip(string name,string value){var stream=new MemoryStream();using(var z=new ZipArchive(stream,ZipArchiveMode.Create,true))using(var w=new StreamWriter(z.CreateEntry(name).Open(),new UTF8Encoding(false)))w.Write(value);stream.Position=0;return stream;}
  static bool Fails(Action action){try{action();return false;}catch(InvalidDataException){return true;}catch(IOException){return true;}}
  static int Main(string[] args){try{root=args[0];Directory.CreateDirectory(root);typeof(PetData).GetField("Root").SetValue(null,root);typeof(Diagnostics).GetField("Folder").SetValue(null,Path.Combine(root,"Logs"));
   string cache=Path.Combine(root,"cache"),file=Path.Combine(cache,"nested","file.txt");var manifest=new Dictionary<string,string>{{"nested/file.txt",Hash("expected")}};
   LocalModelCache.Ensure(cache,manifest,()=>Zip("nested/file.txt","expected"),CancellationToken.None,mutex);Check(File.ReadAllText(file)=="expected","first install verified");
   DateTime stamp=File.GetLastWriteTimeUtc(file);LocalModelCache.Ensure(cache,manifest,()=>{throw new Exception("cache reopened archive");},CancellationToken.None,mutex);Check(File.GetLastWriteTimeUtc(file)==stamp,"healthy cache reused without extraction");
   File.WriteAllText(file,"corrupt");LocalModelCache.Ensure(cache,manifest,()=>Zip("nested/file.txt","expected"),CancellationToken.None,mutex);Check(File.ReadAllText(file)=="expected","corrupt cache repaired");
   File.WriteAllText(file,"old bad content");Check(Fails(()=>LocalModelCache.Ensure(cache,manifest,()=>Zip("nested/file.txt","bad package"),CancellationToken.None,mutex)),"bad package hash rejected");Check(File.ReadAllText(file)=="old bad content"&&!File.Exists(file+".partial"),"bad replacement preserves previous file and cleans temporary");
   Check(Fails(()=>LocalModelCache.Ensure(cache,manifest,()=>Zip("extra.txt","expected"),CancellationToken.None,mutex)),"unknown archive entry rejected");
   Check(Fails(()=>LocalModelCache.Ensure(cache,new Dictionary<string,string>{{"../outside",Hash("expected")}},()=>Zip("../outside","expected"),CancellationToken.None,mutex)),"manifest traversal rejected");
   File.WriteAllText(file+".partial","interrupted");LocalModelCache.Ensure(cache,manifest,()=>Zip("nested/file.txt","expected"),CancellationToken.None,mutex);Check(File.ReadAllText(file)=="expected"&&!File.Exists(file+".partial"),"interrupted partial install recovers");
   using(var cancelled=new CancellationTokenSource()){cancelled.Cancel();bool stopped=false;try{LocalModelCache.Ensure(cache,manifest,()=>Zip("nested/file.txt","expected"),cancelled.Token,mutex);}catch(OperationCanceledException){stopped=true;}Check(stopped,"pre-cancelled install stops");}
   using(var ready=new ManualResetEvent(false))using(var release=new ManualResetEvent(false)){var holder=new Thread(()=>{using(var owned=new Mutex(false,mutex)){owned.WaitOne();ready.Set();release.WaitOne();owned.ReleaseMutex();}});holder.Start();ready.WaitOne();using(var cancel=new CancellationTokenSource()){cancel.CancelAfter(100);bool stopped=false;try{LocalModelCache.Ensure(cache,manifest,()=>Zip("nested/file.txt","expected"),cancel.Token,mutex);}catch(OperationCanceledException){stopped=true;}finally{release.Set();holder.Join();}Check(stopped,"waiting for another installer is cancellable");}}
   if(args.Length>1){var actual=MemoryFiles.Json().Deserialize<Dictionary<string,string>>(File.ReadAllText(Path.Combine(args[1],"Source","LocalEngineManifest.json"),Encoding.UTF8));string real=Path.Combine(root,"real-model");LocalModelCache.Ensure(real,actual,()=>File.OpenRead(Path.Combine(args[1],"local-engine.zip")),CancellationToken.None,mutex);Check(File.Exists(Path.Combine(real,"python.exe")),"real bundled engine installs through production path");LocalModelCache.Ensure(real,actual,()=>{throw new Exception("healthy real engine reopened archive");},CancellationToken.None,mutex);Check(true,"all real engine files validate on second install");}
   Console.WriteLine("TOTAL PASS: "+count);return 0;
  }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
 }
}
