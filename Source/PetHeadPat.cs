using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
namespace Naiwa {
    partial class Pet {
        System.Windows.Forms.Cursor grabCursor,grabbingCursor;IntPtr grabHandle,grabbingHandle;
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct PetCursorInfo {public bool icon;public uint x,y;public IntPtr mask,color;}
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr icon,out PetCursorInfo info);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr CreateIconIndirect(ref PetCursorInfo info);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool DestroyCursor(IntPtr cursor);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        System.Windows.Forms.Cursor MakeGrab(bool closed,out IntPtr handle){
            using(var bitmap=new Bitmap(32,32,PixelFormat.Format32bppArgb)){
                using(var g=Graphics.FromImage(bitmap))using(var path=new System.Drawing.Drawing2D.GraphicsPath())using(var pen=new Pen(Color.FromArgb(45,49,48),1.5f)){
                    g.Clear(Color.Transparent);g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    // Four visible curled fingers and a side thumb, never a pointing index finger.
                    PointF[] outline=closed?new[]{new PointF(8,27),new PointF(7,20),new PointF(4,16),new PointF(4,12),new PointF(7,11),new PointF(10,15),new PointF(10,9),new PointF(13,7),new PointF(16,9),new PointF(19,7),new PointF(22,9),new PointF(25,9),new PointF(28,12),new PointF(27,22),new PointF(23,28)}:new[]{new PointF(9,28),new PointF(7,22),new PointF(3,16),new PointF(3,13),new PointF(6,12),new PointF(10,17),new PointF(8,8),new PointF(9,5),new PointF(12,5),new PointF(14,14),new PointF(14,4),new PointF(16,2),new PointF(18,4),new PointF(19,14),new PointF(20,5),new PointF(22,4),new PointF(24,6),new PointF(23,16),new PointF(26,10),new PointF(28,10),new PointF(29,12),new PointF(27,23),new PointF(23,28)};
                    path.AddPolygon(outline);g.FillPath(Brushes.White,path);g.DrawPath(pen,path);
                    if(closed){g.DrawLine(pen,14,11,14,16);g.DrawLine(pen,20,11,20,16);g.DrawLine(pen,25,12,25,17);}else g.DrawArc(pen,12,17,10,7,200,120);
                }
                IntPtr icon=bitmap.GetHicon();PetCursorInfo info;
                try{if(!GetIconInfo(icon,out info))throw new Exception("无法读取抓手光标");try{info.icon=false;info.x=16;info.y=16;handle=CreateIconIndirect(ref info);if(handle==IntPtr.Zero)throw new Exception("无法创建抓手光标");return new System.Windows.Forms.Cursor(handle);}finally{if(info.mask!=IntPtr.Zero)DeleteObject(info.mask);if(info.color!=IntPtr.Zero)DeleteObject(info.color);}}finally{DestroyIcon(icon);}
            }
        }
        void InitGrabCursor(){try{grabCursor=MakeGrab(false,out grabHandle);grabbingCursor=MakeGrab(true,out grabbingHandle);Cursor=grabCursor;}catch(Exception e){Diagnostics.Error("pet.cursor",e);Cursor=System.Windows.Forms.Cursors.Default;}}
        void DisposeGrabCursor(){Cursor=System.Windows.Forms.Cursors.Default;if(grabCursor!=null)grabCursor.Dispose();if(grabbingCursor!=null)grabbingCursor.Dispose();if(grabHandle!=IntPtr.Zero)DestroyCursor(grabHandle);if(grabbingHandle!=IntPtr.Zero)DestroyCursor(grabbingHandle);grabHandle=grabbingHandle=IntPtr.Zero;}
        Bitmap[] headPatFrames;
        DateTime headPatStarted=DateTime.MinValue;
        bool BeginHeadPat(){
            if(!CanDragPet||dragging||appearanceOpen)return false;
            walking=false;gestureUntil=DateTime.MinValue;
            headPatStarted=DateTime.UtcNow;SetFeeling("happy","被摸头");
            nextWander=headPatStarted.AddSeconds(12);nextIdle=headPatStarted.AddSeconds(8);
            Diagnostics.Write("pet.head_pat","phase=started animation="+(appearance.SkinId.Length==0?"reference_headpat":"custom_laugh")+" durationMs=1200 widthScale=0.80 cursor=grab localOnly=true");
            HeadPatStep();return true;
        }
        void StopHeadPat(){headPatStarted=DateTime.MinValue;}
        bool HeadPatStep(){
            if(headPatStarted==DateTime.MinValue||dragging)return false;
            double ms=(DateTime.UtcNow-headPatStarted).TotalMilliseconds;
            if(ms>=1200){StopHeadPat();Diagnostics.Write("pet.head_pat","phase=completed");return false;}
            try{
                if(appearance.SkinId.Length>0){PetSurface.Draw(this,sprites[7,Math.Min(5,(int)(ms/200))],appearance.Contrast);return true;}
                if(headPatFrames==null){
                    var frames=new Bitmap[8];
                    try{using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("pet.headpat"))using(var sheet=new Bitmap(stream)){
                        int w=sheet.Width/4,h=sheet.Height/2;
                        for(int i=0;i<8;i++){
                            frames[i]=new Bitmap(192,208,PixelFormat.Format32bppArgb);
                            using(var g=Graphics.FromImage(frames[i])){g.Clear(Color.Transparent);g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                                int width=(int)Math.Round(w*208.0/h*0.80);g.DrawImage(sheet,new Rectangle((192-width)/2,0,width,208),new Rectangle(i%4*w,i/4*h,w,h),GraphicsUnit.Pixel);}
                        }
                    }headPatFrames=frames;}catch{foreach(var frame in frames)if(frame!=null)frame.Dispose();throw;}
                }
                PetSurface.Draw(this,headPatFrames[Math.Min(7,(int)(ms/150))],appearance.Contrast);return true;
            }catch(Exception e){StopHeadPat();Diagnostics.Error("pet.head_pat",e);return false;}
        }
        void DisposeHeadPat(){if(headPatFrames!=null){foreach(var frame in headPatFrames)frame.Dispose();headPatFrames=null;}}
    }
}
