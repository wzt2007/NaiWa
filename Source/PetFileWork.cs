using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Web.Script.Serialization;
namespace Naiwa {
    partial class Pet {
        string fileWorkState="idle",fileWorkLastAction="",fileWorkLastResult="";SortReviewBubble sortReviewBubble;bool fileWorkBusy,fileWorkRunning,fileTravelling;string fileArt="pack";int fileFrame;DateTime fileBubbleUntil=DateTime.MinValue;CancellationTokenSource fileCancel;Task fileLocatePending;Point fileTargetPoint;
        readonly Dictionary<string,Bitmap[]> fileFrames=new Dictionary<string,Bitmap[]>();
        string lastSelectionKey="";DateTime lastSelectionAt=DateTime.MinValue;
        void ReceiveInteraction(EatRequest request){if(request==null)return;if(String.IsNullOrEmpty(request.Action)){BeginEat(request);return;}string key=request.Action+"|"+String.Join("|",(request.Paths??new string[0]).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase));if(key==lastSelectionKey&&(DateTime.UtcNow-lastSelectionAt).TotalSeconds<8)return;lastSelectionKey=key;lastSelectionAt=DateTime.UtcNow;if(request.Action=="eat"&&request.Paths!=null&&request.Paths.Length==1){request.Path=request.Paths[0];request.Action=null;BeginEat(request);return;}BeginFileWork(request);}
        void InitializeFileWork(){LocationChanged+=delegate{if(sortReviewBubble!=null&&sortReviewBubble.Visible)sortReviewBubble.Follow();};FormClosing+=delegate(object s,FormClosingEventArgs e){if(fileWorkBusy){e.Cancel=true;if(fileCancel!=null)fileCancel.Cancel();Diagnostics.Write("pet.file_work","phase=stop_requested reason=closing");}};}
        void FileMessage(string title,string body){interactionBubble.Present(this,title,body,false);fileBubbleUntil=DateTime.UtcNow.AddSeconds(20);}
        bool FileWorkStep(){if(!fileWorkBusy){if(fileArt=="eat"&&fileWorkState=="completed"&&DateTime.UtcNow<fileBubbleUntil){DrawEat(7);return true;}if(fileBubbleUntil!=DateTime.MinValue&&DateTime.UtcNow>=fileBubbleUntil){fileBubbleUntil=DateTime.MinValue;interactionBubble.Hide();}return false;}if(fileTravelling)return true;if(fileWorkRunning&&fileArt=="pack")fileFrame=1+(motionTick/7)%3;DrawFileFrame();return true;}
        void DrawFileFrame(){if(fileArt=="eat"){DrawEat(Math.Max(0,Math.Min(7,fileFrame)));return;}try{Bitmap[] frames;if(!fileFrames.TryGetValue(fileArt,out frames)){frames=new Bitmap[8];using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("pet."+fileArt))using(var sheet=new Bitmap(stream)){int w=sheet.Width/4,h=sheet.Height/2;for(int i=0;i<8;i++){frames[i]=new Bitmap(192,208,PixelFormat.Format32bppArgb);using(var g=Graphics.FromImage(frames[i])){g.Clear(Color.Transparent);g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;g.DrawImage(sheet,new Rectangle(0,8,192,192),new Rectangle(i%4*w,i/4*h,w,h),GraphicsUnit.Pixel);}}}fileFrames[fileArt]=frames;}PetSurface.Draw(this,frames[Math.Max(0,Math.Min(7,fileFrame))],appearance.Contrast);}catch(Exception e){Diagnostics.Error("pet.file_animation",e);RenderSprite();}}
        async Task FileAnimation(int first,int last,CancellationToken token){for(int i=first;i<=last;i++){token.ThrowIfCancellationRequested();fileFrame=i;DrawFileFrame();await Task.Delay(fileArt=="eat"?150:160,token);}}
        async Task TravelToFile(EatRequest request,string path,CancellationToken token){var point=new EatRequest{Path=path,X=request.X,Y=request.Y,Window=request.Window};var locating=point;if(fileLocatePending==null||fileLocatePending.IsCompleted){var locate=Task.Run(()=>PetInteractions.Locate(locating));fileLocatePending=locate;if(await Task.WhenAny(locate,Task.Delay(600,token))!=locate)point=new EatRequest{X=request.X,Y=request.Y};}else point=new EatRequest{X=request.X,Y=request.Y};token.ThrowIfCancellationRequested();Point p=point.Located?PetInteractions.LogicalPoint(Handle,point.X,point.Y):new Point(point.X,point.Y);fileTargetPoint=p;var area=Screen.FromPoint(p).WorkingArea;if(fileArt=="eat")eatFacingRight=p.X>=area.Left+Width;Point target=new Point(Math.Max(area.Left,Math.Min(fileArt=="eat"?(eatFacingRight?p.X-Width:p.X):p.X-Width,area.Right-Width)),Math.Max(area.Top,Math.Min(p.Y-(fileArt=="eat"?Height/4:Height/2),area.Bottom-Height)));fileTravelling=true;interactionBubble.Hide();Diagnostics.Write("pet.file_travel","phase=start located="+point.Located+" distance="+(int)Math.Sqrt(Math.Pow(target.X-Left,2)+Math.Pow(target.Y-Top,2)));try{var run=StartInteractionRun(target);while(true){token.ThrowIfCancellationRequested();if(StepInteractionRun(run))break;await Task.Delay(30,token);}Diagnostics.Write("pet.file_travel","phase=arrived");}finally{fileTravelling=false;}}
        async Task<string> AskFileName(string[] paths,CancellationToken token){interactionBubble.Hide();using(var bubble=new FilePromptBubble(HeadScreenPosition,paths))return await bubble.Ask(this,token);}
        async Task<bool> ConfirmFilePlan(FileSortRecord record,bool undo,CancellationToken token){interactionBubble.Hide();using(var bubble=new FilePromptBubble(HeadScreenPosition,record,undo))return await bubble.Ask(this,token)!=null;}
        async void BeginFileWork(EatRequest request,bool bubbleApproved=false){if(sortReviewBubble!=null&&sortReviewBubble.Visible){if(request.Action!="undo"){sortReviewBubble.Activate();return;}sortReviewBubble.Hide();}if(fileWorkBusy||eatPhase!=0){tray.ShowBalloonTip(4000,"奶蛙的交互","正在处理上一件事，请完成后再试。",ToolTipIcon.Info);return;}fileWorkState="preparing";fileWorkLastAction=request.Action;fileWorkLastResult="";fileWorkBusy=true;fileWorkRunning=false;fileBubbleUntil=DateTime.MinValue;fileCancel=new CancellationTokenSource();var token=fileCancel.Token;FileSortRecord record=null;string report="已取消，没有开始操作。";bool failed=false;int recycled=0;StopHeadPat();walking=false;gestureUntil=DateTime.MinValue;speechBubble.Hide();Show();mini.Hide();fileArt=request.Action=="eat"?"eat":request.Action=="undo"?"restore":request.Action=="sort"?"sort":"pack";fileFrame=0;var config=chat.Config.Copy();try{
                if(request.Action=="eat"){
                    var paths=await Task.Run(()=>FileInteractionStore.Selection(request.Paths??new[]{request.Path},config));
                    FileMessage("我看看这一批","正在核对文件和文件夹，还没有移入回收站。");
                    var snapshots=await Task.Run(()=>paths.Select(p=>{token.ThrowIfCancellationRequested();return EatSnapshot.Capture(p,config);}).ToArray());
                    await TravelToFile(request,paths[0],token);await FileAnimation(0,3,token);interactionBubble.Hide();fileWorkState="awaiting_confirmation";
                    using(var bubble=new BatchEatBubble(HeadScreenPosition,paths)){if(!await bubble.Ask(this,token)){fileWorkState="cancelled";return;}}
                    var batchOrigin=fileTargetPoint;Diagnostics.Write("pet.eat.batch","phase=confirmed positioning=fixed_initial_anchor pointing=once_before_confirmation");fileWorkState="running";for(int i=0;i<paths.Length;i++){
                        token.ThrowIfCancellationRequested();
                        // Explorer may reflow icons after each recycle. Keep the approved batch anchor and facing; do not locate, travel or point again.
                        // Capture the real file icon before recycling removes the source path.
                        using(var icon=new FlyingFile(paths[i])){
                            FileMessage("啊——",(i+1)+" / "+paths.Length+" · "+Path.GetFileName(paths[i]));
                            fileFrame=4;DrawFileFrame();await Task.Delay(250,token);fileFrame=5;DrawFileFrame();await Task.Delay(100,token);
                            token.ThrowIfCancellationRequested();await PetRecycle.Run(paths[i],snapshots[i],config);recycled++;
                            Diagnostics.Write("pet.eat.batch","phase=recycled count="+recycled+" item="+WebJson.Hash(paths[i]));
                            interactionBubble.Hide();icon.Show(this);var watch=System.Diagnostics.Stopwatch.StartNew();
                            while(watch.ElapsedMilliseconds<650){double progress=Math.Min(1,watch.ElapsedMilliseconds/650.0);fileFrame=progress<.8?5:6;DrawEatSwallow(icon,batchOrigin,progress);await Task.Delay(30);}
                            DrawEatSwallow(icon,batchOrigin,1);icon.Hide();
                        }
                        fileFrame=6;DrawFileFrame();await Task.Delay(450);fileFrame=7;DrawFileFrame();
                        Diagnostics.Write("pet.eat.batch","phase=swallowed renderer=shared_single_eat count="+recycled);
                    }
                    fileWorkState="completed";report="吃掉了！"+recycled+" 个项目都已放入回收站。";
                }else if(request.Action=="pack"){var paths=await Task.Run(()=>FileInteractionStore.Selection(request.Paths??new[]{request.Path},config));await TravelToFile(request,paths[0],token);FileMessage("包裹叫什么名字？","填好名称后，我会在原文件夹放下 ZIP，原文件保留。");fileWorkState="awaiting_confirmation";string name=await AskFileName(paths,token);if(name==null){fileWorkState="cancelled";return;}token.ThrowIfCancellationRequested();fileWorkState="running";fileWorkRunning=true;FileMessage("我来装好它们","正在打包，需要停止时可以在聊天告诉我。");string result=await Task.Run(()=>FileInteractionStore.Pack(paths,name,config,token,(i,p)=>{if(!IsDisposed)BeginInvoke(new Action(()=>FileMessage("正在装进包裹",(i+1)+" / "+paths.Length+" · "+Path.GetFileName(p))));}));fileWorkRunning=false;await FileAnimation(4,7,CancellationToken.None);fileWorkState="completed";report="包好了！\r\n"+result+"\r\n原文件都保留了。";
                }else if(request.Action=="sort"||request.Action=="undo"){
                    bool undo=request.Action=="undo";if(!undo)await TravelToFile(request,(request.Paths??new[]{request.Path})[0],token);FileMessage(undo?"我找找整理记录":"我先想想怎么收拾","正在准备清单，还没有移动文件。");record=await Task.Run(()=>undo?(String.IsNullOrWhiteSpace(request.RecordId)?FileInteractionStore.Latest():FileInteractionStore.Load(request.RecordId)):FileInteractionStore.Plan(request.Paths??new[]{request.Path},config,token));token.ThrowIfCancellationRequested();fileWorkState="awaiting_confirmation";if(!undo&&record.Entries.Count==0){fileWorkState="completed";report="已有的 "+record.KeptFolders.Count+" 个文件夹留在原处，没有需要移动的散文件。";return;}if(!undo)await FileInteractionStore.Analyze(record,config,token);if(!undo&&record.Entries.Count==0){fileWorkState="completed";report=record.Analysis;return;}if(!(undo&&bubbleApproved)&&!await ConfirmFilePlan(record,undo,token)){fileWorkState="cancelled";return;}fileWorkState="running";token.ThrowIfCancellationRequested();record.State=undo?"restoring":"running";record.Error="";await Task.Run(()=>FileInteractionStore.Save(record));fileWorkRunning=true;var entries=record.Entries.Where(e=>!undo||e.State=="moved"||e.State=="moving"||e.State=="restoring").ToArray();int done=0,skipped=0;foreach(var entry in entries){token.ThrowIfCancellationRequested();await TravelToFile(request,undo?entry.Target:entry.Source,token);FileMessage(undo?"正在放回原处":"正在收拾",Path.GetFileName(entry.Source)+"\r\n"+(done+skipped+1)+" / "+entries.Length);await FileAnimation(0,4,token);try{await Task.Run(()=>{if(undo)FileInteractionStore.RestoreOne(record,entry,config,token);else FileInteractionStore.MoveOne(record,entry,config,token);});done++;}catch(OperationCanceledException){throw;}catch(Exception e){entry.Error=e.GetBaseException().Message;if(!undo)throw;skipped++;FileInteractionStore.Save(record);}await FileAnimation(5,7,CancellationToken.None);}
                    if(undo)await Task.Run(()=>FileInteractionStore.Cleanup(record));record.State=skipped>0?"needs_review":undo?"restored":"completed";record.Error=skipped>0?String.Join("\r\n",record.Entries.Where(e=>e.Error.Length>0).Select(e=>e.Error)):"";await Task.Run(()=>FileInteractionStore.Save(record));report=(undo?"已放回 ":"已整理 ")+done+" 个项目。"+(skipped>0?"\r\n"+skipped+" 个项目未放回：\r\n"+record.Error:undo?"":"\r\n想撤销，可以说“还是给我放回去”。");failed=skipped>0;fileWorkState=failed?"needs_review":"completed";
                }else throw new IOException("未知文件互动。");
            }catch(OperationCanceledException){fileWorkState="stopped";failed=true;report=request.Action=="eat"?"已停止后续回收。":"已停止。正在写入的步骤已结束；已移动项目可从整理记录放回，原文件不会被覆盖。";if(record!=null){record.State="stopped";record.Error=report;try{FileInteractionStore.Save(record);}catch(Exception e){Diagnostics.Error("pet.file_journal",e);}}}
            catch(Exception e){fileWorkState="needs_review";failed=true;report=e.GetBaseException().Message+(request.Action=="eat"?"\r\n没有继续回收。":"\r\n没有继续操作；已完成的整理保留在记录中，可放回。");Diagnostics.Error("pet.file_work",e);if(record!=null){record.State="needs_review";record.Error=report;try{FileInteractionStore.Save(record);}catch(Exception write){Diagnostics.Error("pet.file_journal",write);}}}
            finally{if(request.Action=="eat"&&failed)report="本批已回收 "+recycled+" 项，其余未继续。可在系统回收站找回已回收项目。\r\n"+report;if(failed)SetFeeling("sad","文件互动遇到阻碍");fileWorkLastResult=report;fileWorkBusy=false;fileWorkRunning=false;fileTravelling=false;fileCancel.Dispose();fileCancel=null;nextWander=DateTime.UtcNow.AddSeconds(4);nextIdle=DateTime.UtcNow.AddSeconds(6);row=col=0;UpdateChatBar();RenderSprite();if(request.Action=="sort"&&record!=null&&record.Entries.Any(e=>e.State=="moved"||e.State=="moving")){ShowSortReview(record,failed,report);}else{FileMessage(failed?"这次需要看一下":request.Action=="eat"?"吃掉了":"好啦",report);if(request.Action=="eat"&&!failed&&recycled>0){fileBubbleUntil=DateTime.UtcNow.AddSeconds(15);DrawEat(7);}}Diagnostics.Write("pet.file_work","action="+request.Action+" finished=true needsReview="+failed+" record="+(record==null?"none":record.Id));}}
        static string FileStateLabel(string state){switch(state){case "planned":return "待执行";case "running":return "整理中／上次中断";case "restoring":return "放回中／上次中断";case "completed":return "已整理";case "restored":return "已放回";case "needs_review":return "部分完成，需查看";case "stopped":return "已停止";default:return state;}}
        void ShowFileHistory(){using(var form=new StyledForm{Text="整理记录 · 放回原处",ClientSize=new Size(760,420),MinimumSize=new Size(600,320),StartPosition=FormStartPosition.CenterParent}){var grid=new DataGridView{Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false};grid.Columns.Add("date","时间");grid.Columns.Add("root","原文件夹");grid.Columns.Add("state","状态");var records=FileInteractionStore.List();foreach(var value in records){var data=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(new JavaScriptSerializer().Serialize(value));int index=grid.Rows.Add(Convert.ToString(data["created"]),Convert.ToString(data["root"]),FileStateLabel(Convert.ToString(data["state"])));grid.Rows[index].Tag=Convert.ToString(data["id"]);}var restore=new Button{Dock=DockStyle.Bottom,Height=44,Text="查看所选记录并放回"};restore.Click+=delegate{if(grid.CurrentRow==null)return;string id=(string)grid.CurrentRow.Tag;form.Close();BeginInvoke(new Action(()=>{var r=PetInteractions.Request("");r.Action="undo";r.RecordId=id;BeginFileWork(r);}));};form.Controls.Add(grid);form.Controls.Add(restore);form.ShowDialog(this);}}
        void ShowSortReview(FileSortRecord record,bool partial,string report){
            fileWorkState="awaiting_review";interactionBubble.Hide();fileBubbleUntil=DateTime.MinValue;
            if(sortReviewBubble!=null)sortReviewBubble.Dispose();
            sortReviewBubble=new SortReviewBubble(HeadScreenPosition,()=>{
                try{record.Review="accepted";FileInteractionStore.Save(record);fileWorkState="completed";sortReviewBubble.Hide();FileMessage("好，收拾好啦", "就按现在这样放着。以后想放回，仍可以在聊天告诉我。");Diagnostics.Write("pet.organize.review","job="+record.Id+" choice=keep");}
                catch(Exception e){record.Review="pending";ShowSortReview(record,partial,e.Message);}
            },()=>{sortReviewBubble.Hide();Diagnostics.Write("pet.organize.review","job="+record.Id+" choice=restore");var req=PetInteractions.Request("");req.Action="undo";req.RecordId=record.Id;BeginFileWork(req,true);});
            sortReviewBubble.Present(this,partial?"只收好了一部分，要保留吗？":"这样整好了吗？",partial?report:"整好了就保留；不满意，我把这一批放回原处。等待你选择，不会自动消失。");
            Diagnostics.Write("pet.organize.review","job="+record.Id+" phase=awaiting_choice");
        }
        void DisposeFileWork(){if(sortReviewBubble!=null)sortReviewBubble.Dispose();if(fileCancel!=null)fileCancel.Cancel();foreach(var pair in fileFrames)foreach(var frame in pair.Value)frame.Dispose();}
    }
}

namespace Naiwa {
    sealed class SortReviewBubble:ComicBubbleForm {
        readonly Func<Point> head;readonly Action keep,restore;
        internal SortReviewBubble(Func<Point> head,Action keep,Action restore){this.head=head;this.keep=keep;this.restore=restore;}
        protected override string YesCaption{get{return "整好了";}}
        protected override string NoCaption{get{return "放回原处";}}
        protected override bool ConfirmYesFirst{get{return true;}}
        internal void Present(Form owner,string title,string text){Content(title,text,true,"");Follow();Show(owner);RenderBalloon();}
        internal void Follow(){PlaceAtHead(head());}
        protected override void Accepted(){keep();}
        protected override void Rejected(){restore();}
        protected override bool ProcessDialogKey(Keys key){if(key==Keys.Escape)return true;return base.ProcessDialogKey(key);}
        protected override void OnKeyDown(KeyEventArgs e){if(e.KeyCode==Keys.Escape){e.Handled=true;e.SuppressKeyPress=true;return;}base.OnKeyDown(e);}
        protected override void OnFormClosing(FormClosingEventArgs e){if(e.CloseReason==CloseReason.UserClosing)e.Cancel=true;base.OnFormClosing(e);}
    }
}
