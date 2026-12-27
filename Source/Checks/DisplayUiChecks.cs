using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Runtime.InteropServices;
namespace Naiwa {
 static class DisplayUiChecks {
  [StructLayout(LayoutKind.Sequential)]struct Rect{public int Left,Top,Right,Bottom;}
  [DllImport("dwmapi.dll")]static extern int DwmGetWindowAttribute(IntPtr h,int key,out Rect value,int size);
  [DllImport("user32.dll")]static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
  [DllImport("user32.dll")]static extern IntPtr MonitorFromPoint(Point point,uint flags);
  [DllImport("shcore.dll")]static extern int GetDpiForMonitor(IntPtr monitor,int kind,out uint x,out uint y);
  static int passed;static void Check(bool ok,string name){if(!ok)throw new Exception("FAIL: "+name);passed++;Console.WriteLine("PASS: "+name);}
  static IEnumerable<Control> All(Control root){foreach(Control c in root.Controls){yield return c;foreach(var x in All(c))yield return x;}}
  [STAThread]static int Main(string[] args){try{
   Directory.CreateDirectory(args[0]);typeof(PetData).GetField("Root").SetValue(null,args[0]);typeof(Diagnostics).GetField("Folder").SetValue(null,Path.Combine(args[0],"Logs"));
   var old=SetThreadDpiAwarenessContext(new IntPtr(-4));var physical=Screen.PrimaryScreen.Bounds;uint dx,dy;GetDpiForMonitor(MonitorFromPoint(new Point(0,0),2),0,out dx,out dy);SetThreadDpiAwarenessContext(old);
   Console.WriteLine("ENV screens="+Screen.AllScreens.Length+" monitorDpi="+dx+"x"+dy+" physical="+physical+" processScreen="+Screen.PrimaryScreen.Bounds);
   Application.EnableVisualStyles();var store=new MemoryStore(new MemoryOptions{Folder=Path.Combine(args[0],"memory")});
   using(var form=new MemoryForm(new MemoryOptions{Folder=Path.Combine(args[0],"memory")}))Run(form,"memory",physical,args[0]);
   using(var form=new SettingsForm(new Config()))Run(form,"api",physical,args[0]);
   using(var form=new DailyTasksForm(store))Run(form,"daily",physical,args[0]);
   Console.WriteLine("TOTAL PASS: "+passed);return 0;
  }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
  static void Run(Form form,string name,Rectangle physical,string root){form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new Point(40,40);form.ClientSize=new Size(900,700);form.Show();Application.DoEvents();form.PerformLayout();Application.DoEvents();
   Rect r;Check(DwmGetWindowAttribute(form.Handle,9,out r,Marshal.SizeOf(typeof(Rect)))==0,name+" physical window frame readable");Check(physical.Contains(Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom)),name+" window fits actual monitor");
   Console.WriteLine("FRAME "+name+" physical="+(r.Right-r.Left)+"x"+(r.Bottom-r.Top)+" logical="+form.Width+"x"+form.Height);
   var tabs=All(form).OfType<TabControl>().FirstOrDefault();int pages=tabs==null?1:tabs.TabPages.Count;
   for(int i=0;i<pages;i++){if(tabs!=null)tabs.SelectedIndex=i;Application.DoEvents();Check(All(form).OfType<Button>().Where(b=>b.Visible).All(b=>b.Parent.ClientRectangle.Contains(b.Bounds)),name+" page "+i+" buttons fit layout");Check(All(form).OfType<Panel>().Where(p=>p.Visible&&p.AutoScroll).All(p=>!p.HorizontalScroll.Visible),name+" page "+i+" no horizontal overflow");using(var bmp=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bmp,new Rectangle(Point.Empty,bmp.Size));bmp.Save(Path.Combine(root,name+"-"+i+".png"));}}
   form.Close();Application.DoEvents();
  }
 }
}
