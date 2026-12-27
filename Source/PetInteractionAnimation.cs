using System;
using System.IO;
using System.Drawing;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
namespace Naiwa {
    partial class Pet {
        IDisposable interactionListener;InteractionBubble interactionBubble;FlyingFile flyingFile;Bitmap[] eatFrames;
        InteractionRun eatRun;
        EatRequest eating;int eatPhase;DateTime eatStarted;Point eatDestination;EatSnapshot eatSnapshot;bool eatFacingRight=true;bool recycling,eatSucceeded;
        bool CanDragPet { get { return !fileWorkBusy&&(eatPhase==0||eatPhase==3||eatPhase==6); } }
        // 0 idle, 1 approach, 2 point, 3 confirm, 4 recycling, 5 swallow, 6 result.
        void InitializeInteractions(){
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("pet.eat"))using(var image=new Bitmap(stream)){eatFrames=new Bitmap[8];int w=image.Width/4,h=image.Height/2;for(int i=0;i<8;i++)eatFrames[i]=image.Clone(new Rectangle(i%4*w,i/4*h,w,h),System.Drawing.Imaging.PixelFormat.Format32bppArgb);}
            interactionBubble=new InteractionBubble(HeadScreenPosition,AcceptEat,CancelEat);
            interactionListener=PetInteractions.Listen(this,ReceiveInteraction);
            LocationChanged+=delegate{if(interactionBubble.Visible)interactionBubble.Follow();};
            FormClosing+=delegate(object sender,FormClosingEventArgs e){if(fileWorkBusy){e.Cancel=true;if(fileCancel!=null)fileCancel.Cancel();return;}if(recycling){e.Cancel=true;interactionBubble.Present(this,"正在放入回收站…","请等本次文件操作返回后再退出。",false);}else CancelEat();};
            if(Program.InitialEat!=null){var request=Program.InitialEat;Program.InitialEat=null;BeginInvoke(new Action(()=>ReceiveInteraction(request)));}
        }
        async void BeginEat(EatRequest request){
            if(sortReviewBubble!=null&&sortReviewBubble.Visible){sortReviewBubble.Activate();return;}
            if(fileWorkBusy||eatPhase!=0){Diagnostics.Write("pet.eat","phase=busy rejected=true");MessageBox.Show(this,"奶蛙正在处理上一个文件，请先完成或取消。","奶蛙的交互");return;}
            bool claimed=false;
            try{
                request.Path=PetInteractions.ValidatePath(request.Path,chat.Config);
                fileBubbleUntil=DateTime.MinValue;StopHeadPat();eating=request;claimed=true;eatSucceeded=false;eatPhase=1;eatStarted=DateTime.UtcNow;walking=false;gestureUntil=DateTime.MinValue;speechBubble.Hide();Show();mini.Hide();
                if(Directory.Exists(request.Path))interactionBubble.Present(this,"稍等一下","正在核对目录清单，暂未移动。",false);
                var config=chat.Config.Copy();eatSnapshot=await Task.Run(()=>EatSnapshot.Capture(request.Path,config));if(IsDisposed||eating!=request)return;
                var copy=new EatRequest{Path=request.Path,X=request.X,Y=request.Y,Window=request.Window};var locate=Task.Run(()=>PetInteractions.Locate(copy));
                if(await Task.WhenAny(locate,Task.Delay(1000))==locate){request.X=copy.X;request.Y=copy.Y;request.Located=copy.Located;}
                if(IsDisposed||eating!=request)return;
                if(request.Located){var logical=PetInteractions.LogicalPoint(Handle,request.X,request.Y);request.X=logical.X;request.Y=logical.Y;}
                var area=Screen.FromPoint(new Point(request.X,request.Y)).WorkingArea;
                eatFacingRight=request.X>=area.Left+Width;int x=eatFacingRight?request.X-Width:request.X;
                eatDestination=new Point(Math.Max(area.Left,Math.Min(x,area.Right-Width)),Math.Max(area.Top,Math.Min(request.Y-Height/4,area.Bottom-Height)));
                eatRun=StartInteractionRun(eatDestination);interactionBubble.Hide();flyingFile=new FlyingFile(request.Path);eatStarted=DateTime.UtcNow;
                Diagnostics.Write("pet.eat","phase=approach file="+WebJson.Hash(request.Path)+" located="+request.Located+" extraApiCalls=0");
            }catch(Exception e){Diagnostics.Error("pet.eat.begin",e);if(IsDisposed||(claimed&&eating!=request))return;CancelEat();MessageBox.Show(this,e.Message,"这个文件暂时不能吃");}
        }
        void CancelEat(){if(recycling)return;if(eatPhase!=0)Diagnostics.Write("pet.eat","phase=cancelled deleted=false");FinishEat();}
        void FinishEat(){eatPhase=0;eating=null;walking=false;row=col=0;nextWander=DateTime.UtcNow.AddSeconds(2);nextIdle=DateTime.UtcNow.AddSeconds(6);if(interactionBubble!=null)interactionBubble.Hide();if(flyingFile!=null){flyingFile.Dispose();flyingFile=null;}UpdateChatBar();RenderSprite();}
        async void AcceptEat(){
            if(eatPhase!=3||eating==null)return;var request=eating;eatPhase=4;eatStarted=DateTime.UtcNow;recycling=true;
            interactionBubble.Present(this,"啊——","正在放进回收站…",false);Diagnostics.Write("pet.eat","phase=confirmed file="+WebJson.Hash(request.Path));
            try{
                await Task.Delay(350);
                await PetRecycle.Run(request.Path,eatSnapshot,chat.Config.Copy());
                if(IsDisposed)return;recycling=false;eatSucceeded=true;eatPhase=5;eatStarted=DateTime.UtcNow;interactionBubble.Hide();if(flyingFile!=null){flyingFile.Show(this);flyingFile.Frame(new Point(request.X,request.Y),1);}
                Diagnostics.Write("pet.eat","phase=recycled file="+WebJson.Hash(request.Path));
            }catch(Exception e){recycling=false;if(IsDisposed)return;eatPhase=6;eatStarted=DateTime.UtcNow;interactionBubble.Present(this,"这次没吃成",e.GetBaseException().Message,false);Diagnostics.Write("pet.eat","phase=failed error="+e.GetBaseException().GetType().Name+" automaticRetry=false bubbleDurationMs=15000");}
        }
        bool InteractionStep(){
            if(eatPhase==0)return false;if(eating==null)return true;double elapsed=(DateTime.UtcNow-eatStarted).TotalMilliseconds;
            if(!dragging&&(eatPhase==3||eatPhase==6)&&HeadPatStep()){if(eatPhase==6&&elapsed>=15000)FinishEat();return true;}
            if(dragging&&CanDragPet){row=right?1:2;col=tick%8;RenderSprite();if(eatPhase==6&&elapsed>=15000)FinishEat();return true;}
            if(eatPhase==1){
                // Await location lookup before moving; never let idle logic override an interaction.
                if(flyingFile==null)return true;
                if(eatRun!=null&&StepInteractionRun(eatRun)){eatPhase=2;eatStarted=DateTime.UtcNow;}
            }else if(eatPhase==2){DrawEat(Math.Min(3,(int)(elapsed/150)));if(elapsed>=600){eatPhase=3;eatStarted=DateTime.UtcNow;interactionBubble.Present(this,"就是它吗？",(eatSnapshot.Directory?"文件夹（包含里面全部内容）\r\n":"")+Path.GetFileName(eating.Path)+"\r\n"+eating.Path+"\r\n"+(eatSnapshot.Directory?eatSnapshot.Files+"个文件；整包移入回收站。":"选是后移入回收站。")+(eating.Located?"":"（未定位到图标，已在操作位置附近等你确认。）"),true);Diagnostics.Write("pet.eat","phase=awaiting_confirmation");}}
            else if(eatPhase==3){DrawEat(3);}
            else if(eatPhase==4){DrawEat(elapsed<250?4:5);}
            else if(eatPhase==5){
                double t=Math.Min(1,elapsed/650);DrawEatSwallow(flyingFile,new Point(eating.X,eating.Y),t);
                if(elapsed>=650){if(flyingFile!=null){flyingFile.Dispose();flyingFile=null;}eatPhase=6;eatStarted=DateTime.UtcNow;interactionBubble.Present(this,"吃掉了","已放进回收站，想要还能找回来。",false);Diagnostics.Write("pet.eat","phase=completed bubbleDurationMs=15000");}
            }else if(eatPhase==6){DrawEat(eatSucceeded?(elapsed<450?6:7):0);if(elapsed>=15000)FinishEat();}
            return true;
        }
        sealed class InteractionRun {
            internal Point Start,End;internal double DurationMs;internal bool FacingRight;
            internal System.Diagnostics.Stopwatch Clock=System.Diagnostics.Stopwatch.StartNew();
        }
        InteractionRun StartInteractionRun(Point target){
            double dx=target.X-Left,dy=target.Y-Top,distance=Math.Sqrt(dx*dx+dy*dy);
            // Preserve the old eat approach's initial speed, then hold it for the whole trip.
            double pixelsPerSecond=Math.Max(6,distance/18)/.03*(4.0/9.0);
            var run=new InteractionRun{Start=Location,End=target,DurationMs=distance/pixelsPerSecond*1000,FacingRight=dx==0?right:dx>0};
            Diagnostics.Write("pet.interaction.motion","mode=constant_elapsed_time durationMs="+(int)run.DurationMs+" distance="+(int)distance+" frameMs=120");return run;
        }
        bool StepInteractionRun(InteractionRun run){
            double elapsed=run.Clock.Elapsed.TotalMilliseconds,t=run.DurationMs<=0?1:Math.Min(1,elapsed/run.DurationMs);
            Location=new Point((int)Math.Round(run.Start.X+(run.End.X-run.Start.X)*t),(int)Math.Round(run.Start.Y+(run.End.Y-run.Start.Y)*t));
            right=run.FacingRight;row=right?1:2;col=(int)(elapsed/120)%8;RenderSprite();return t>=1;
        }
        void DrawEatSwallow(FlyingFile icon,Point origin,double progress){
            double t=Math.Max(0,Math.Min(1,progress));DrawEat(t<.8?5:6);
            if(icon!=null){int mouthX=Left+(int)(Width*(eatFacingRight?.63:.37)),mouthY=Top+(int)(Height*.23);icon.Frame(new Point((int)(origin.X+(mouthX-origin.X)*t),(int)(origin.Y+(mouthY-origin.Y)*t)),1-t*.9);}
        }
        void DrawEat(int index){if(eatFrames==null)return;try{if(eatFacingRight)PetSurface.Draw(this,eatFrames[index],appearance.Contrast);else using(var image=(Bitmap)eatFrames[index].Clone()){image.RotateFlip(RotateFlipType.RotateNoneFlipX);PetSurface.Draw(this,image,appearance.Contrast);}}catch(Exception e){Diagnostics.Error("pet.eat.render",e);if(!recycling)CancelEat();}}
        void DisposeInteractions(){if(interactionListener!=null)interactionListener.Dispose();if(interactionBubble!=null)interactionBubble.Dispose();if(flyingFile!=null)flyingFile.Dispose();if(eatFrames!=null)foreach(var frame in eatFrames)frame.Dispose();}
    }
}
