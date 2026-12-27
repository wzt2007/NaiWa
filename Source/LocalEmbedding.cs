using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
namespace Naiwa {
    sealed class LocalVector {public double[][] Vectors;public string[] Passages;}
    static class LocalEmbedding {
        internal const string Signature="local:bge-m3:4de13258303883538bd53b696b452bf8099f0858:q8:cls:512:64:v1";
        static readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);
        static Process worker;static string installed;static int foreground;
        internal static bool ForegroundWaiting {get{return Interlocked.CompareExchange(ref foreground,0,0)>0;}}
        static LocalEmbedding(){AppDomain.CurrentDomain.ProcessExit+=delegate{Stop();};System.Windows.Forms.Application.ApplicationExit+=delegate{Stop();};}
        static string Hash(string file){using(var s=File.OpenRead(file))using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(s)).Replace("-","").ToLowerInvariant();}
        static string EnsureInstalled(CancellationToken token){
            token.ThrowIfCancellationRequested();if(!Environment.Is64BitOperatingSystem)throw new PlatformNotSupportedException("本地 BGE-M3 运行包需要 64 位 Windows。");if(installed!=null)return installed;
            string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NaiwaPetLocalModels","bge-m3-112");var assembly=Assembly.GetExecutingAssembly();Dictionary<string,string> manifest;
            using(var stream=assembly.GetManifestResourceStream("local.manifest"))using(var reader=new StreamReader(stream))manifest=MemoryFiles.Json().Deserialize<Dictionary<string,string>>(reader.ReadToEnd());
            installed=LocalModelCache.Ensure(root,manifest,()=>assembly.GetManifestResourceStream("local.engine"),token,"Local\\NaiwaPetLocalModel112");Diagnostics.Write("memory.local_model","ready=true model=bge-m3 backend=cpu threads=4 network=false");return installed;
        }
        static void Stop(){var p=worker;worker=null;if(p==null)return;try{if(!p.HasExited)p.Kill();}catch{}try{p.Dispose();}catch{}}
        // Kill only this private, stateless inference worker on cancellation; never other applications.
        internal static async Task<LocalVector[]> Encode(string[] texts,bool interactive,CancellationToken token){
            if(interactive)Interlocked.Increment(ref foreground);
            try{await gate.WaitAsync(token).ConfigureAwait(false);try{
                token.ThrowIfCancellationRequested();string root=await Task.Run(()=>EnsureInstalled(token)).ConfigureAwait(false);token.ThrowIfCancellationRequested();
                if(worker==null||worker.HasExited){Stop();var info=new ProcessStartInfo(Path.Combine(root,"python.exe"),"-I -u \""+Path.Combine(root,"LocalEmbeddingWorker.py")+"\" "+Process.GetCurrentProcess().Id){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=root,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};worker=Process.Start(info);worker.ErrorDataReceived+=delegate(object sender,DataReceivedEventArgs e){if(e.Data!=null)Diagnostics.Write("memory.local_worker","stderr=true detailsHidden=true");};worker.BeginErrorReadLine();}
                using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)){timeout.CancelAfter(TimeSpan.FromMinutes(3));var p=worker;
                    using(timeout.Token.Register(()=>{try{if(!p.HasExited)p.Kill();}catch{}})){
                        string payload=MemoryFiles.Json().Serialize(new{texts=texts});byte[] bytes=Encoding.UTF8.GetBytes(payload+"\n");await p.StandardInput.BaseStream.WriteAsync(bytes,0,bytes.Length,timeout.Token).ConfigureAwait(false);await p.StandardInput.BaseStream.FlushAsync(timeout.Token).ConfigureAwait(false);
                        string line=await p.StandardOutput.ReadLineAsync().ConfigureAwait(false);timeout.Token.ThrowIfCancellationRequested();if(line==null)throw new IOException("本地检索进程意外退出");var reply=MemoryFiles.Json().Deserialize<Dictionary<string,object>>(line);if(reply.ContainsKey("error"))throw new IOException("本地模型计算失败："+Convert.ToString(reply["error"]));
                        var result=((System.Collections.IEnumerable)reply["vectors"]).Cast<object>().Select(a=>((System.Collections.IEnumerable)a).Cast<object>().Select(b=>((System.Collections.IEnumerable)b).Cast<object>().Select(Convert.ToDouble).ToArray()).ToArray()).ToArray();
                        if(result.Length!=texts.Length||result.Any(a=>a.Length==0||a.Any(b=>b.Length!=1024||b.Any(x=>Double.IsNaN(x)||Double.IsInfinity(x)))))throw new InvalidDataException("本地向量输出无效");var passages=((System.Collections.IEnumerable)reply["passages"]).Cast<object>().Select(a=>((System.Collections.IEnumerable)a).Cast<object>().Select(Convert.ToString).ToArray()).ToArray();if(passages.Length!=result.Length||passages.Where((p2,i)=>p2.Length!=result[i].Length).Any())throw new InvalidDataException("本地片段输出无效");return result.Select((a,i)=>new LocalVector{Vectors=a,Passages=passages[i]}).ToArray();
                    }
                }
            }catch(OperationCanceledException){Stop();if(token.IsCancellationRequested)throw;throw new IOException("本地向量计算超时，原始记忆未改变。");}catch{Stop();installed=null;Diagnostics.Write("memory.local_model.invalidate","nextRequestRevalidates=true");throw;}finally{gate.Release();}}
            finally{if(interactive)Interlocked.Decrement(ref foreground);}
        }
    }
}
