﻿using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
namespace Naiwa {
    sealed class ModelResponseException:Exception {
        public readonly string Code,Phase;
        public ModelResponseException(string code,string phase,string message,Exception inner):base(message,inner){Code=code;Phase=phase;}
    }
    static class ModelResponse {
        public const int HeaderSeconds=180,IdleSeconds=300,TotalSeconds=600;
        static ModelConnectionOptions Options(HttpRequestMessage request){object value;return request!=null&&request.Properties.TryGetValue("naiwa.connection",out value)&&value is ModelConnectionOptions?(ModelConnectionOptions)value:new ModelConnectionOptions();}
        public static async Task<HttpResponseMessage> Send(HttpClient client,HttpRequestMessage request,CancellationToken token){
            using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)){
                request.Properties["naiwa.started"]=Stopwatch.StartNew();var options=Options(request);limit.CancelAfter(TimeSpan.FromSeconds(options.HeaderSeconds));
                try{var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,limit.Token);response.RequestMessage=request;return response;}
                catch(Exception e){if(token.IsCancellationRequested)throw new OperationCanceledException(token);if(limit.IsCancellationRequested)throw new ModelResponseException("header_timeout","headers","等待模型响应头超过"+options.HeaderSeconds+"秒；未自动重发，服务商可能已收到请求，用量未知。",e);Diagnostics.Write("api.send.failure","type="+e.GetType().Name+" replay=false");throw new ModelResponseException("connection_failed","headers","未能收到模型响应头；请检查网络或接口可用性。未自动重发，不能据此断定服务商未收到请求。",e);}
            }
        }
        public static async Task<WebHttpException> HttpError(HttpResponseMessage response,HttpRequestMessage request,string endpoint,CancellationToken token){
            string detail="服务商未提供可解析的错误详情。",code="",param="";
            try{using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)){timeout.CancelAfter(TimeSpan.FromSeconds(15));using(var stream=await response.Content.ReadAsStreamAsync())using(timeout.Token.Register(delegate{try{stream.Dispose();}catch{}}))using(var reader=new StreamReader(stream)){var text=new StringBuilder();var buffer=new char[2048];while(text.Length<16384){int count=await reader.ReadAsync(buffer,0,Math.Min(buffer.Length,16384-text.Length));if(count==0)break;text.Append(buffer,0,count);}var root=new System.Web.Script.Serialization.JavaScriptSerializer{MaxJsonLength=20000}.Deserialize<System.Collections.Generic.Dictionary<string,object>>(text.ToString());object raw;var error=root!=null&&root.TryGetValue("error",out raw)?raw as System.Collections.Generic.Dictionary<string,object>:root;if(error!=null){object value;if(error.TryGetValue("message",out value)&&value is string)detail=(string)value;if(error.TryGetValue("code",out value))code=Convert.ToString(value);if(error.TryGetValue("param",out value))param=Convert.ToString(value);}}}}
            catch(Exception){if(token.IsCancellationRequested)throw new OperationCanceledException(token);}
            // Error messages may echo rejected inputs. Only the bounded redacted detail goes to the user, never to logs.
            Func<string,string> redact=value=>{
                value=value??"";
                if(request.Headers.Authorization!=null&&!String.IsNullOrEmpty(request.Headers.Authorization.Parameter))value=value.Replace(request.Headers.Authorization.Parameter,"[密钥已隐藏]");
                foreach(var header in request.Headers)foreach(var secret in header.Value)if(secret.Length>0)value=value.Replace(secret,"[密钥已隐藏]");
                value=System.Text.RegularExpressions.Regex.Replace(value,@"(?i)\b(sk-[a-z0-9_-]+|bearer\s+[a-z0-9._~+/-]+=*)","[密钥已隐藏]");
                return System.Text.RegularExpressions.Regex.Replace(value,@"(?i)(api[_-]?key|access[_-]?token|password|secret)\s*[:=]\s*[^\s,;]+","$1=[已隐藏]");
            };
            detail=MemoryBudget.Clip(redact(detail),1800);code=redact(code);param=redact(param);Func<string,string> safe=x=>System.Text.RegularExpressions.Regex.IsMatch(x??"",@"^[a-zA-Z0-9_.\[\]-]{1,100}$")?x:"";
            Diagnostics.Write("api.rejected","endpoint="+endpoint+" status="+(int)response.StatusCode+" code="+safe(code)+" param="+safe(param)+" detailAvailable="+(detail!="服务商未提供可解析的错误详情。")+" replay=false");
            return new WebHttpException((int)response.StatusCode,endpoint,detail);
        }
        public static async Task<string> Read(HttpResponseMessage response,CancellationToken token){var text=new StringBuilder();await Consume(response,token,chunk=>{text.Append(chunk);return false;});if(String.IsNullOrWhiteSpace(text.ToString()))throw new ModelResponseException("empty_response","body","接口返回空正文；未执行工具，未自动重发，用量未知。",null);return text.ToString();}
        public static async Task Consume(HttpResponseMessage response,CancellationToken token,Func<string,bool> consume){
            var options=Options(response.RequestMessage);int bytes=0;var watch=Stopwatch.StartNew();
            using(var total=new CancellationTokenSource())using(var idle=new CancellationTokenSource())using(var cancel=CancellationTokenSource.CreateLinkedTokenSource(token,total.Token,idle.Token)){
                object started;var elapsed=response.RequestMessage!=null&&response.RequestMessage.Properties.TryGetValue("naiwa.started",out started)?started as Stopwatch:null;double remaining=options.TotalSeconds-(elapsed==null?0:elapsed.Elapsed.TotalSeconds);total.CancelAfter(TimeSpan.FromSeconds(Math.Max(0,remaining)));idle.CancelAfter(TimeSpan.FromSeconds(options.IdleSeconds));
                try{using(var stream=await response.Content.ReadAsStreamAsync())using(cancel.Token.Register(delegate{try{stream.Dispose();}catch{}})){
                    var decoder=new UTF8Encoding(false,true).GetDecoder();var buffer=new byte[4096];var chars=new char[4097];int count;
                    while((count=await stream.ReadAsync(buffer,0,buffer.Length,cancel.Token))>0){cancel.Token.ThrowIfCancellationRequested();bytes+=count;if(bytes>8000000)throw new ModelResponseException("response_too_large","body","模型响应过大，已停止；不执行不完整工具。",null);idle.CancelAfter(TimeSpan.FromSeconds(options.IdleSeconds));if(bytes==count)Diagnostics.Write("api.response.first_bytes","seconds="+(int)watch.Elapsed.TotalSeconds);int n=decoder.GetChars(buffer,0,count,chars,0,false);if(n>0&&consume(new string(chars,0,n)))break;}
                    cancel.Token.ThrowIfCancellationRequested();int last=decoder.GetChars(new byte[0],0,0,chars,0,true);if(last>0)consume(new string(chars,0,last));Diagnostics.Write("api.response.complete","bytes="+bytes+" seconds="+(int)watch.Elapsed.TotalSeconds+" replay=false");
                }}catch(Exception e){if(e is ModelResponseException)throw;string code=token.IsCancellationRequested?"caller_cancel":total.IsCancellationRequested?"total_timeout":idle.IsCancellationRequested?"idle_timeout":e is IOException||e is ObjectDisposedException||e is HttpRequestException?"connection_interrupted":"read_error";
                    Diagnostics.Write("api.response.stop","code="+code+" bytes="+bytes+" seconds="+(int)watch.Elapsed.TotalSeconds+" replay=false incompleteResponseExecuted=false usageUnknown=true");if(token.IsCancellationRequested)throw new OperationCanceledException(token);
                    string reason=code=="total_timeout"?"模型回复超过"+options.TotalSeconds+"秒":code=="idle_timeout"?"连续"+options.IdleSeconds+"秒没有收到网络数据":code=="connection_interrupted"?"模型连接已建立，但接收回复时连接中断":"模型回复无法完整读取";
                    throw new ModelResponseException(code,"body",reason+"（已接收"+bytes+"字节，等待"+(int)watch.Elapsed.TotalSeconds+"秒）。本次不完整回复的工具未执行；之前已完成的操作仍有效。没有自动重发，服务商用量未知。请基于已有结果继续，勿重复整个任务。",e);
                }
            }
        }
    }
}
