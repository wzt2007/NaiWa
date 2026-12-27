using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Naiwa {
    static class PetSurface {
        [StructLayout(LayoutKind.Sequential)] struct Point {public int X,Y;public Point(int x,int y){X=x;Y=y;}}
        [StructLayout(LayoutKind.Sequential)] struct Size {public int Width,Height;public Size(int w,int h){Width=w;Height=h;}}
        [StructLayout(LayoutKind.Sequential,Pack=1)] struct Blend {public byte Operation,Flags,Alpha,Format;}
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window,IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("user32.dll",SetLastError=true)] static extern bool UpdateLayeredWindow(IntPtr window,IntPtr screen,ref Point position,ref Size size,IntPtr source,ref Point origin,int key,ref Blend blend,int flags);
        internal static void Contrast(ImageAttributes attributes,int percent){float value=Math.Max(100,Math.Min(140,percent))/100f;float offset=(1-value)*.5f;attributes.SetColorMatrix(new ColorMatrix(new[]{new[]{value,0f,0f,0f,0f},new[]{0f,value,0f,0f,0f},new[]{0f,0f,value,0f,0f},new[]{0f,0f,0f,1f,0f},new[]{offset,offset,offset,0f,1f}}));}
        public static void Draw(Form form,Bitmap frame,int contrast=100){
            if(!form.IsHandleCreated||!form.Visible||frame==null||form.ClientSize.Width<1||form.ClientSize.Height<1)return;
            using(var bitmap=new Bitmap(form.ClientSize.Width,form.ClientSize.Height,PixelFormat.Format32bppPArgb)){
                using(var g=Graphics.FromImage(bitmap))using(var attributes=new ImageAttributes()){
                    g.Clear(Color.Transparent);g.CompositingMode=CompositingMode.SourceCopy;g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                    attributes.SetWrapMode(WrapMode.TileFlipXY);Contrast(attributes,contrast);
                    // Preserve aspect ratio even if Windows changes the outer window unexpectedly.
                    double scale=Math.Min(bitmap.Width/(double)frame.Width,bitmap.Height/(double)frame.Height);
                    int w=Math.Max(1,(int)Math.Round(frame.Width*scale)),h=Math.Max(1,(int)Math.Round(frame.Height*scale));
                    g.DrawImage(frame,new Rectangle((bitmap.Width-w)/2,(bitmap.Height-h)/2,w,h),0,0,frame.Width,frame.Height,GraphicsUnit.Pixel,attributes);
                }
                IntPtr screen=GetDC(IntPtr.Zero),dc=IntPtr.Zero,image=IntPtr.Zero,old=IntPtr.Zero;
                try{
                    dc=CreateCompatibleDC(screen);image=bitmap.GetHbitmap(Color.FromArgb(0));old=SelectObject(dc,image);
                    var position=new Point(form.Left,form.Top);var size=new Size(bitmap.Width,bitmap.Height);var origin=new Point(0,0);var blend=new Blend{Operation=0,Flags=0,Alpha=255,Format=1};
                    if(!UpdateLayeredWindow(form.Handle,screen,ref position,ref size,dc,ref origin,0,ref blend,2))throw new Win32Exception(Marshal.GetLastWin32Error());
                }finally{if(old!=IntPtr.Zero)SelectObject(dc,old);if(image!=IntPtr.Zero)DeleteObject(image);if(dc!=IntPtr.Zero)DeleteDC(dc);if(screen!=IntPtr.Zero)ReleaseDC(IntPtr.Zero,screen);}
            }
        }
    }
}
