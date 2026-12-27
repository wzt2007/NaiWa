using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Microsoft.Win32;
namespace Naiwa {
    sealed class EatRequest {public string Path,Action,RecordId;public string[] Paths;public int X,Y;public long Window;public bool Located;}
    static class PetInteractions {
        static string KeyPath {get{return FileSelectionMenu.MenuPath("eat");}}
        static string FolderKeyPath {get{return @"Software\Classes\Directory\shell\"+PetData.StartupEntry+".Eat";}}
        static string PipeName {get{return PetData.StartupEntry+".Eat."+System.Diagnostics.Process.GetCurrentProcess().SessionId;}}
        static string NameFile {get{return System.IO.Path.Combine(PetData.Root,"interaction-name.txt");}}
        internal static string Name(Config config){
            if(!String.IsNullOrWhiteSpace(config.PetName))return config.PetName.Trim();
            if(File.Exists(NameFile)){string n=File.ReadAllText(NameFile,Encoding.UTF8).Trim();if(n.Length>0&&n.Length<=30&&!n.Any(Char.IsControl))return n;}
            var match=System.Text.RegularExpressions.Regex.Match(config.Identity??"",@"(?:我的名字是|我叫|名字[：:])\s*([^，。！!；;\r\n]{1,30})");return match.Success?match.Groups[1].Value.Trim():"奶蛙";
        }
        internal static bool Registered(){foreach(string path in new[]{KeyPath,@"Software\Classes\AllFilesystemObjects\shell\"+PetData.StartupEntry+".Interaction.01",@"Software\Classes\*\shell\"+PetData.StartupEntry+".Eat"})using(var k=Registry.CurrentUser.OpenSubKey(path+@"\command")){if(k!=null&&(Convert.ToString(k.GetValue(""))==Command||Convert.ToString(k.GetValue(""))=="\""+Application.ExecutablePath+"\" --eat-selection \"%1\""||FileSelectionMenu.Registered("eat")))return true;}return false;}
        static string Command {get{return "\""+Application.ExecutablePath+"\" --eat-file \"%1\"";}}
        [DllImport("shell32.dll")]static extern void SHChangeNotify(uint e,uint flags,IntPtr a,IntPtr b);
        [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
        internal static void Register(bool enabled,Config config){
            FileSelectionMenu.Register(enabled,config);
            SHChangeNotify(0x08000000,0,IntPtr.Zero,IntPtr.Zero);Diagnostics.Write("pet.interaction.menu","enabled="+enabled+" scope=current_user selectionRoot=AllFilesystemObjects menuSchema=125 eat="+FileSelectionMenu.Registered("eat")+" pack="+FileSelectionMenu.Registered("pack")+" sort="+FileSelectionMenu.Registered("sort"));
        }
        internal static object Status(Config config){return new{available=true,name=Name(config),contextMenu=Registered(),panel="pet_interactions",action="eat_file",singleItem=true,multiSelectEat=true,folders=true,multiSelectPack=true,multiSelectSort=true,packMenuRegistered=FileSelectionMenu.Registered("pack"),sortMenuRegistered=FileSelectionMenu.Registered("sort"),mixedFileFolderMenu=true,classicContextMenu=true,sortUndo=true,sortHistory=true,recycleOnly=true,confirmationAlwaysRequired=true,bubbleStyle="alpha_comic_balloon",bubbleAutoSize=true,bubbleBackgroundAlpha=195,bubbleTextAlpha=255,sortAnalysis="bounded_content_model",sortPreservesFolders=true,sortReusesCategories=true,menuSchema=125,sortAnalysisMaxCalls=1,packApiCalls=0,questionsInBubble=true,contextMenuGroup="adjacent_top",animation="reference_eight_frames",batchEatAnimation="shared_single_eat",batchEatFlyingIcon=true,interactionRunMotion="shared_constant_elapsed_time",interactionRunFrameMs=120,interactionRunSpeedMultiplier=4.0/9.0,nameSettings="character",batchEatPosition="fixed_initial_anchor",batchEatPointing="once_before_confirmation",location="selected_explorer_item_or_cursor_anchor"};}
        internal static void Settings(Form owner,Config config){using(var form=FileActionDialog.Interactions(Registered(),Name(config),(enabled,name)=>{Register(enabled,config);}))form.ShowDialog(owner);}
        internal static EatRequest Request(string path){var p=Cursor.Position;return new EatRequest{Path=path,X=p.X,Y=p.Y,Window=GetForegroundWindow().ToInt64()};}
        [StructLayout(LayoutKind.Sequential)]struct NativePoint{public int X,Y;}
        [DllImport("user32.dll")]static extern bool PhysicalToLogicalPointForPerMonitorDPI(IntPtr window,ref NativePoint point);
        internal static Point LogicalPoint(IntPtr window,int x,int y){var point=new NativePoint{X=x,Y=y};PhysicalToLogicalPointForPerMonitorDPI(window,ref point);return new Point(point.X,point.Y);}
        internal static void Locate(EatRequest r){
            try{var root=AutomationElement.FromHandle(new IntPtr(r.Window));if(root==null)return;
                string full=System.IO.Path.GetFileName(r.Path),stem=System.IO.Path.GetFileNameWithoutExtension(r.Path);
                var condition=new AndCondition(new PropertyCondition(SelectionItemPattern.IsSelectedProperty,true),new OrCondition(new PropertyCondition(AutomationElement.NameProperty,full),new PropertyCondition(AutomationElement.NameProperty,stem)));
                var found=root.FindAll(TreeScope.Descendants,condition);if(found.Count!=1)return;var rect=found[0].Current.BoundingRectangle;if(rect.IsEmpty||rect.Width<1||rect.Height<1||found[0].Current.IsOffscreen)return;
                r.X=(int)(rect.X+Math.Min(rect.Width,48)/2);r.Y=(int)(rect.Y+rect.Height/2);r.Located=true;
            }catch{} // Read-only Explorer selection lookup; the confirmed path remains authoritative.
        }
        internal static bool Send(EatRequest request){try{using(var client=new NamedPipeClientStream(".",PipeName,PipeDirection.Out)){client.Connect(4000);byte[] data=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(request));using(var writer=new BinaryWriter(client)){writer.Write(data.Length);writer.Write(data);writer.Flush();}}return true;}catch(Exception e){Diagnostics.Error("pet.interaction.send",e);return false;}}
        internal static IDisposable Listen(Form owner,Action<EatRequest> receive){return new Listener(owner,receive);}
        sealed class Listener:IDisposable {
            volatile bool stopped;NamedPipeServerStream pipe;readonly Form owner;readonly Action<EatRequest> receive;
            internal Listener(Form f,Action<EatRequest> action){owner=f;receive=action;var thread=new Thread(Run){IsBackground=true,Name="Pet file interaction"};thread.Start();}
            void Run(){while(!stopped){try{var security=new PipeSecurity();security.SetAccessRuleProtection(true,false);security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,PipeAccessRights.FullControl,AccessControlType.Allow));
                using(var server=new NamedPipeServerStream(PipeName,PipeDirection.In,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,8192,8192,security)){pipe=server;server.WaitForConnection();using(var timeout=new System.Threading.Timer(_=>{try{server.Dispose();}catch{}},null,5000,Timeout.Infinite))using(var reader=new BinaryReader(server,Encoding.UTF8)){int size=reader.ReadInt32();if(size<1||size>512000)throw new InvalidDataException("Invalid request length");byte[] bytes=reader.ReadBytes(size);if(bytes.Length!=size)throw new EndOfStreamException();var request=new JavaScriptSerializer().Deserialize<EatRequest>(Encoding.UTF8.GetString(bytes));if(request==null)throw new InvalidDataException();if(!stopped&&!owner.IsDisposed)owner.BeginInvoke(new Action(()=>receive(request)));}}}
                catch(Exception e){if(!stopped){Diagnostics.Error("pet.interaction.receive",e);Thread.Sleep(200);}}finally{pipe=null;}}}
            public void Dispose(){stopped=true;var current=pipe;if(current!=null)try{current.Dispose();}catch{}}
        }
        internal static string ValidatePath(string input,Config config){
            if(String.IsNullOrWhiteSpace(input)||!System.IO.Path.IsPathRooted(input)||input.StartsWith(@"\\")||input.IndexOf(':',2)>=0)throw new Exception("只支持本机磁盘上的普通文件。");
            string path=System.IO.Path.GetFullPath(input).TrimEnd('\\');bool directory=Directory.Exists(path);if(!File.Exists(path)&&!directory)throw new Exception("文件或文件夹已不存在。");string drive=System.IO.Path.GetPathRoot(path);if(path.TrimEnd('\\')==drive.TrimEnd('\\'))throw new Exception("不能吃掉整个磁盘。");if(new DriveInfo(drive).DriveType!=DriveType.Fixed)throw new Exception("只支持本机固定磁盘上的文件或文件夹。");
            foreach(var root in new[]{PetData.Root,System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NaiwaPet"),System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NaiwaPetNewborns"),AppDomain.CurrentDomain.BaseDirectory,config.Memory==null?null:config.Memory.Folder,Environment.GetFolderPath(Environment.SpecialFolder.Windows)})if(!String.IsNullOrEmpty(root)){string protectedPath=System.IO.Path.GetFullPath(root).TrimEnd('\\');if(path.Equals(protectedPath,StringComparison.OrdinalIgnoreCase)||path.StartsWith(protectedPath+"\\",StringComparison.OrdinalIgnoreCase)||(directory&&protectedPath.StartsWith(path+"\\",StringComparison.OrdinalIgnoreCase)))throw new Exception("这个位置包含奶蛙程序、个人数据、记忆或系统目录，不能吃掉。");}
            for(string current=path;!String.IsNullOrEmpty(current);current=System.IO.Path.GetDirectoryName(current)){var attributes=File.GetAttributes(current);if((attributes&FileAttributes.ReparsePoint)!=0)throw new Exception("暂不支持链接、重定向目录或云端占位文件。");if((attributes&FileAttributes.System)!=0&&current==path)throw new Exception("不能吃系统文件。");}
            return path;
        }
    }
    sealed class InteractionBubble:ComicBubbleForm {
        readonly Func<Point> head;readonly Action accept,cancel;
        internal InteractionBubble(Func<Point> position,Action yes,Action no){head=position;accept=yes;cancel=no;Text="奶蛙的交互";}
        internal void Present(Form owner,string message,string info,bool confirm){Content(message,info,confirm,"");Follow();if(!Visible)Show(owner);RenderBalloon();if(confirm)Activate();Diagnostics.Write("pet.interaction.bubble","style=alpha_comic autoSize=true confirmation="+confirm);}
        internal void Follow(){PlaceAtHead(head());}
        protected override void Accepted(){accept();}protected override void Rejected(){cancel();}
        protected override void OnFormClosing(FormClosingEventArgs e){if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;cancel();}base.OnFormClosing(e);}
    }
    sealed class FlyingFile:Form {
        readonly Bitmap icon;
        internal FlyingFile(string path){FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;ClientSize=new Size(40,40);if(Directory.Exists(path)){icon=new Bitmap(40,40,System.Drawing.Imaging.PixelFormat.Format32bppArgb);using(var g=Graphics.FromImage(icon)){g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;using(var back=new SolidBrush(Color.FromArgb(222,159,29)))g.FillRectangle(back,3,7,16,9);using(var front=new SolidBrush(Color.FromArgb(255,205,67)))g.FillRectangle(front,3,13,34,23);using(var border=new Pen(Color.FromArgb(153,104,25)))g.DrawRectangle(border,3,13,34,23);}}else using(var extracted=Icon.ExtractAssociatedIcon(path))icon=(extracted??SystemIcons.Application).ToBitmap();}
        protected override bool ShowWithoutActivation{get{return true;}}
        protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x80000|0x20|0x08000000;return p;}}
        internal void Frame(Point point,double scale){int side=Math.Max(4,(int)(40*scale));ClientSize=new Size(side,side);Location=new Point(point.X-side/2,point.Y-side/2);PetSurface.Draw(this,icon);}
        protected override void Dispose(bool disposing){if(disposing)icon.Dispose();base.Dispose(disposing);}
    }
}
