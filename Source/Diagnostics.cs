using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;
namespace Naiwa {
    static class Diagnostics {
        static readonly object gate=new object();
        public static readonly string Folder=Path.Combine(PetData.Root,"Logs");
        sealed class RequestState {public string Id=Guid.NewGuid().ToString("N").Substring(0,12),Stage="空闲",Chat="";public DateTime Started=DateTime.UtcNow,Changed=DateTime.UtcNow;}
        static readonly AsyncLocal<RequestState> current=new AsyncLocal<RequestState>();static readonly System.Collections.Generic.Dictionary<string,RequestState> active=new System.Collections.Generic.Dictionary<string,RequestState>();
        static string request{get{return current.Value==null?"-":current.Value.Id;}}static string stage{get{return current.Value==null?"空闲":current.Value.Stage;}}static string failure="";
        static System.Threading.Timer heartbeat;
        public static void Start() {
            Write("app.start","build="+AgentTools.Build+" logSchema=27 clr="+Environment.Version+" os="+Environment.OSVersion.Version+" bit64="+Environment.Is64BitProcess);
            heartbeat=new System.Threading.Timer(delegate {lock(gate) {foreach(var run in active.Values.ToArray())WriteCore("waiting","stageSeconds="+(int)(DateTime.UtcNow-run.Changed).TotalSeconds+" totalSeconds="+(int)(DateTime.UtcNow-run.Started).TotalSeconds,run);}},null,15000,15000);
        }
        public static void Begin(string kind) {lock(gate){var run=new RequestState{Stage=kind,Chat=ChatRunScope.Current==null?"":ChatRunScope.Current.Id};current.Value=run;active[run.Id]=run;Write("request.begin",kind);}}
        public static void End() {lock(gate){var run=current.Value;if(run!=null){Write("request.end","elapsedSeconds="+(int)(DateTime.UtcNow-run.Started).TotalSeconds);active.Remove(run.Id);}current.Value=null;}}
        public static void Stage(string value) {lock(gate){if(current.Value!=null){current.Value.Stage=value;current.Value.Changed=DateTime.UtcNow;}Write("stage",value);}}
        public static void Error(string where,Exception e) {
            int depth=0;var responseError=e as ModelResponseException;if(responseError!=null)Write("error.model_response","code="+responseError.Code+" phase="+responseError.Phase+" replay=false");
            Write("error.category","where="+where+" category="+((where.StartsWith("plugin.")||where.StartsWith("agent.plugin_")||where=="agent.manage_plugins")?"plugin":e.Message.StartsWith("[文件写入失败]")?"file_write":e is ModelResponseException?"api_response":e is WebHttpException?"api_http":e is System.Net.Http.HttpRequestException||e is WebException?"network":e is OperationCanceledException?"cancel_or_timeout":"other"));
            var apiError=e as WebHttpException;if(apiError!=null)Write("error.api","where="+where+" httpStatus="+apiError.Status);
            for(Exception current=e;current!=null && depth<8;current=current.InnerException,depth++) {
                var web=current as WebException;var socket=current as SocketException;
                Write("error.cause",where+" depth="+depth+" type="+current.GetType().FullName+" hresult="+current.HResult+(web==null?"":" webStatus="+web.Status)+(socket==null?"":" socket="+socket.SocketErrorCode+" native="+socket.NativeErrorCode));
            }
            var frames=new StackTrace(e,false).GetFrames();string methods=frames==null?"":String.Join(" > ",frames.Take(12).Select(f=>{var m=f.GetMethod();return m==null?"?":(m.DeclaringType==null?"":m.DeclaringType.FullName)+"."+m.Name;}));
            Write("error",where+" type="+e.GetType().FullName+" hresult="+e.HResult+" inner="+(e.InnerException==null?"none":e.InnerException.GetType().FullName)+" stack="+methods);
        }
        public static string Describe(Exception error) {
            if(error is ModelResponseException)return "[模型响应未完成] "+error.Message;
            if(error.Message.StartsWith("[文件写入失败]"))return error.Message;
            for(Exception cause=error;cause!=null;cause=cause.InnerException){var api=cause as WebHttpException;if(api!=null)return "[API 报错] HTTP "+api.Status+"；"+(api.Status==401?"密钥无效或认证失败。":api.Status==403?"权限不足或访问被拒绝。":api.Status==429?"请求限流或额度不足。":api.Status>=500?"服务商故障。":"接口请求失败。")+api.Message;}
            WebException web=null;SocketException socket=null;
            for(Exception e=error;e!=null;e=e.InnerException){if(e is WebException)web=(WebException)e;if(e is SocketException)socket=(SocketException)e;}
            if(web!=null) {
                string hint;
                switch(web.Status) {
                    case WebExceptionStatus.NameResolutionFailure:hint="无法解析 API 域名，请检查接口地址、网络和 DNS。";break;
                    case WebExceptionStatus.ProxyNameResolutionFailure:hint="无法解析代理服务器地址，请检查系统代理设置。";break;
                    case WebExceptionStatus.ConnectFailure:hint="无法连接 API 或代理服务器，请检查服务、代理是否运行和网络连接。";break;
                    case WebExceptionStatus.TrustFailure:hint="HTTPS 证书校验失败，请检查系统时间和代理证书。";break;
                    case WebExceptionStatus.SecureChannelFailure:hint="HTTPS/TLS 握手失败，请检查网络代理或安全软件的 HTTPS 设置。";break;
                    case WebExceptionStatus.Timeout:hint="等待接口超时，请稍后重试。";break;
                    case WebExceptionStatus.ConnectionClosed:
                    case WebExceptionStatus.ReceiveFailure:
                    case WebExceptionStatus.SendFailure:hint="与 API 或代理的连接中断，请检查网络后重试。";break;
                    case WebExceptionStatus.RequestCanceled:hint="网络请求被取消或超时。";break;
                    default:hint="API 连接失败，请导出诊断日志进一步定位。";break;
                }
                return "[网络连接失败] "+hint+"\n连接状态："+web.Status+(socket==null?"":"；Socket："+socket.SocketErrorCode)+"\n本次未获得模型回复，不能用来判断记忆是否有效。";
            }
            if(error is System.Net.Http.HttpRequestException||socket!=null)return "[网络连接失败] "+error.Message+(socket==null?"":"；Socket："+socket.SocketErrorCode);
            if(error is OperationCanceledException)return "[取消或超时] "+error.Message;
            return error.Message;
        }
        public static void Write(string name,string metadata) {WriteCore(name,metadata,current.Value);}
        static void WriteCore(string name,string metadata,RequestState context) {
            lock(gate)try {
                if(context!=null&&context.Chat.Length==0&&ChatRunScope.Current!=null)context.Chat=ChatRunScope.Current.Id;
                Directory.CreateDirectory(Folder);string file=Path.Combine(Folder,"naiwa-"+DateTime.Now.ToString("yyyyMMdd")+".log");
                if(File.Exists(file) && new FileInfo(file).Length>2000000){string old=file+".previous";if(File.Exists(old))File.Delete(old);File.Move(file,old);}
                File.AppendAllText(file,new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new {schema=21,time=DateTime.Now.ToString("o"),requestId=context==null?"-":context.Id,chatId=ChatRunScope.Current==null?(context==null?"":context.Chat):ChatRunScope.Current.Id,stage=context==null?"空闲":context.Stage,eventName=name,metadata=metadata.Replace("\r"," ").Replace("\n"," ")})+Environment.NewLine,new UTF8Encoding(false));
                foreach(var old in new DirectoryInfo(Folder).GetFiles("naiwa-*.log*").Where(f=>f.LastWriteTimeUtc<DateTime.UtcNow.AddDays(-7)))old.Delete();
                failure="";
            }catch(Exception e){failure="日志无法写入："+e.GetType().Name;}
        }
        static void Export(string destination){
            lock(gate){Directory.CreateDirectory(Folder);using(var stream=new FileStream(destination,FileMode.Create))using(var zip=new ZipArchive(stream,ZipArchiveMode.Create)){
                foreach(string file in Directory.GetFiles(Folder,"naiwa-*.log*")){var entry=zip.CreateEntry(Path.GetFileName(file));using(var source=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))using(var reader=new StreamReader(source))using(var writer=new StreamWriter(entry.Open(),new UTF8Encoding(false))){string line;while((line=reader.ReadLine())!=null){if(line.Contains("window_control.end"))try{var row=WebJson.Parse(line);int schema;Int32.TryParse(WebJson.S(row,"schema"),out schema);if(schema<11){row["metadata"]="旧版窗口结束原文已从诊断导出中移除";line=WebJson.Json().Serialize(row);}}catch{line="[旧格式窗口结束日志无法解析，已省略]";}writer.WriteLine(line);}}}
                int added=0,skipped=0;string runs=Path.Combine(PetData.Root,"WindowRuns");
                if(Directory.Exists(runs))foreach(var file in new DirectoryInfo(runs).GetFiles("*.jsonl").Where(f=>f.LastWriteTimeUtc>=DateTime.UtcNow.AddDays(-7)).OrderByDescending(f=>f.LastWriteTimeUtc).Take(40)){
                    if(file.Length>2000000){skipped++;continue;}var clean=new StringBuilder();
                    using(var source=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))using(var reader=new StreamReader(source)){string line;while((line=reader.ReadLine())!=null)try{var row=WebJson.Parse(line);if(WebJson.S(row,"schema")!="11"&&WebJson.S(row,"schema")!="12"&&WebJson.S(row,"schema")!="13"&&WebJson.S(row,"schema")!="14"&&WebJson.S(row,"schema")!="15"&&WebJson.S(row,"schema")!="16"){skipped++;continue;}clean.AppendLine(line);}catch{skipped++;}}
                    if(clean.Length==0)continue;using(var writer=new StreamWriter(zip.CreateEntry("WindowRuns/"+file.Name).Open(),new UTF8Encoding(false)))writer.Write(clean);added++;
                }
                using(var writer=new StreamWriter(zip.CreateEntry("诊断包说明.txt").Open(),new UTF8Encoding(false)))writer.Write("版本："+AgentTools.Build+"\n日志schema：26\npet.appearance记录对比度、闲逛开关及是否自定义皮肤；pet.wander记录行走开始；pet.skin_import_error记录导入异常类型，不包含图片或原路径。ui.window_prepare记录窗口类型、是否在显示前完成准备及耗时，不记录标题或输入。ui.workspace记录主界面布局版本，ui.navigation只记录分区名，ui.session记录会话开关区展开状态，ui.memory记录记忆管理分区布局；不记录搜索词或输入正文。\nplugin.*记录安装、更新、权限、回退、导出、技能读取及调用阶段；参数和结果只保存哈希、长度与耗时，不包含插件源代码或正文。插件目录不进入诊断包。\ndaily.layout记录自适应滚动布局启用，不记录任务内容。\ndaily.capabilities记录任务独立PowerShell、MCP能力与审批模式；operations.auto_approved的scope区分daily_task和chat；operations.auto_approved统一记录应用会话内工具自动批准，不记录正文。\ngrowth.learn/context/manage记录成长数量、应用与管理动作，不记录偏好或原话正文；错误事件显示阶段。成长档案不进入诊断包。\noperations.route记录每步实际分派的工具及渠道（不是成功证明），不记录参数正文。operations.mcp_autoconnect记录自动连接数量、失败和取消；具体失败查看MCP连接记录。operations.approval_mode记录审批模式切换；operations.auto_approved记录自动批准的操作类型，不记录脚本或参数。\n内置视觉操作已移除，vision2及window_control仅用于查看历史诊断记录，不代表当前具备视觉操作能力。\n窗口运行文件："+added+"；跳过旧格式/损坏行或过大文件："+skipped+"\n窗口记录仅取最近7天，最多40个文件，每文件最多2MB；旧schema10独立窗口记录可能含模型原文，不导出。\n不包含截图、Key、窗口配置文件、输入文字正文、聊天、记忆库或window-last-result.txt。主日志仍按现有轮换保留。memory.storage记录分片版本和数量；memory.vector记录新增索引数量、缓存命中，不记录原文或密钥；memory.recall记录召回数量、字节和混合模式；memory.working_*记录工作摘要错误类型。context.budget记录文本字节、共享限额、模型窗口、输出预留、工具说明大小、删除消息和缩短结果数量；这是本地估算而非服务商Token。MCP日志包含经过遮盖的调用参数、结果片段和错误，可能包含业务内容，请在分享前检查。新增day_history.highlights（扫描/去重/选取数量与字节）、diary.policy/read/read.limit（日记步骤与取材额度）、memory.context（请求副本数量/字节，不删除原对话、不调用压缩API）、mcp.launch（启动器名和绝对路径解析状态，不含参数或环境变量）。新增mcp.rpc.begin/end（trace、requestId、耗时、发送状态及结果）和mcp.tools.autorefresh；mcp.response.ignored、mcp.tools.changed、mcp.call.denied、mcp.permission.reset；取消和超时不代表操作撤销。\n按run关联start/capture/request/http/usage/action/end；action仅证明动作已送出，不能证明目标达成。新增scene.detail_policy记录分区上限、裁剪留边和漏区重定位编号。新增window_control.polish.capture_begin记录模态窗口保留；polish.stop_requested记录停止按钮或关闭事件来源；polish.restore_error记录恢复异常。新增window_control.polish.capture记录润色截图尺寸、遮挡数量；不记录截图或输入正文。新增input.verify记录字段复核来源、是否匹配及禁止重放状态，不记录输入正文。窗口运行日志schema16新增input.focus_pending/focus_recovery、scene.merge_overlap、text.expected_mismatch；schema15包含region.selected、step.review/outcome/resume_review/replay_blocked、text.snapshot/backup/verify/transaction_stop；旧schema13包含planning.local/efficient、uia.action.begin/end/error、verification.local、settle.local；只记录动作类型、耗时与状态，不记录控件名称/文本。controls增加visited、scanMs与targeted。新增controls（控件扫描状态/数量）、grounding（定位路径）、input.position（目标/实际鼠标坐标）、action.effect（移开鼠标后的区域/控件变化）、verification（独立复核和宿主状态匹配）、result.user_confirmed（用户确认）。awaiting_user_verification不是已完成。控件名称、文字值和截图不写入日志。foreground.*记录恢复/置前/还原；web_help.*记录操作说明查询结果和用量，不记录查询或网页正文。occlusion.mask/ignored记录遮挡候选的PID、窗口类、位置以及透明排除原因。");
            }}
        }
        public static void Show(Form owner) {
            using(var form=new StyledForm {Text="奶蛙诊断日志",ClientSize=new System.Drawing.Size(620,235),StartPosition=FormStartPosition.CenterScreen}) {
                var label=new TextBox {Left=15,Top=15,Width=590,Height=145,Multiline=true,ReadOnly=true,Text="当前阶段："+stage+"\r\n请求编号："+request+"\r\n"+failure+"\r\n日志位置："+Folder+"\r\n连接日志 api.connection.models/probe/saved 记录服务类别、协议、数量、检测类型与结果；api.connection.switch 记录服务/已保存连接/高级选项切换的本地界面耗时与来源，不含地址、模型、请求正文或密钥；选择不发网络请求，不记录地址、请求头值或密钥。含窗口捕获、画面差异、动作、停止码、API耗时/状态及用量；ZIP附最近7天窗口记录（最多40份）。另记录探索、预算与异常类型/调用栈，不记录Key、聊天正文、脚本、命令输出或完整请求地址。mcp.smart记录智能添加的搜索、读取、候选筛选、取消、失败、保存和用量；只记来源/需求哈希和计数，不记录正文或凭据。MCP记录连接/断开、工具调用参数（敏感字段遮盖）、结果及错误；本地环境变量和配置密钥不写入日志。保留7天，每日日志约2MB后轮换。"};
                var open=new Button {Left=15,Top=180,Width=170,Text="打开日志文件夹"};var export=new Button {Left=200,Top=180,Width=170,Text="导出诊断 ZIP"};
                open.Click+=delegate {try{Directory.CreateDirectory(Folder);Process.Start(new ProcessStartInfo("explorer.exe","\""+Folder+"\""){UseShellExecute=true});}catch(Exception e){MessageBox.Show(form,e.Message);}};
                export.Click+=delegate {using(var dialog=new SaveFileDialog {Filter="诊断日志|*.zip",FileName="奶蛙诊断-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".zip"})if(dialog.ShowDialog(form)==DialogResult.OK)try {Export(dialog.FileName);MessageBox.Show(form,"诊断日志已导出，可以把 ZIP 发来定位问题。");}catch(Exception e){MessageBox.Show(form,e.Message);}};
                form.Controls.AddRange(new Control[]{label,open,export});form.ShowDialog(owner);
            }
        }
    }
}


