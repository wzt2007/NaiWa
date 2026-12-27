using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
namespace Naiwa {
    // Calibrate the built-in atlas at load time. Pose, alpha and custom skin colors remain unchanged.
    static class DefaultPetPalette {
        static double Smooth(double low,double high,double value){double t=Math.Max(0,Math.Min(1,(value-low)/(high-low)));return t*t*(3-2*t);}
        internal static void Apply(Bitmap image){
            var data=image.LockBits(new Rectangle(0,0,image.Width,image.Height),ImageLockMode.ReadWrite,PixelFormat.Format32bppArgb);
            try{byte[] row=new byte[image.Width*4];for(int y=0;y<image.Height;y++){
                IntPtr address=IntPtr.Add(data.Scan0,y*data.Stride);Marshal.Copy(address,row,0,row.Length);
                for(int x=0;x<row.Length;x+=4){if(row[x+3]==0)continue;double b=row[x]/255.0,g=row[x+1]/255.0,r=row[x+2]/255.0;
                    double max=Math.Max(r,Math.Max(g,b)),min=Math.Min(r,Math.Min(g,b)),delta=max-min;if(delta<0.001||max<0.001)continue;
                    double sat=delta/max;double hue=max==r?60*((g-b)/delta%6):max==g?60*((b-r)/delta+2):60*((r-g)/delta+4);if(hue<0)hue+=360;
                    // Ivory belly and green eyes sit outside this yellow-body mask.
                    double mask=Smooth(24,34,hue)*(1-Smooth(62,76,hue))*Smooth(.14,.26,sat)*Smooth(.52,.78,max);
                    if(mask<.001)continue;
                    double targetSat=1-Math.Pow(1-sat,3.8),s=sat+(targetSat-sat)*mask;
                    double v=max*(1-.025*mask),h=hue+(45-hue)*.18*mask;
                    double c=v*s,q=c*(1-Math.Abs((h/60)%2-1)),m=v-c;double nr=0,ng=0,nb=0;
                    if(h<60){nr=c;ng=q;}else if(h<120){nr=q;ng=c;}else if(h<180){ng=c;nb=q;}else if(h<240){ng=q;nb=c;}else if(h<300){nr=q;nb=c;}else{nr=c;nb=q;}
                    row[x]=(byte)Math.Round((nb+m)*255);row[x+1]=(byte)Math.Round((ng+m)*255);row[x+2]=(byte)Math.Round((nr+m)*255);
                }Marshal.Copy(row,0,address,row.Length);
            }}finally{image.UnlockBits(data);}
        }
    }
}
