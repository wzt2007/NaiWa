using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
namespace Naiwa {
 static class MemoryUiChecks {
  static int passed,failed;
  static IEnumerable<Control> All(Control root){foreach(Control c in root.Controls){yield return c;foreach(var child in All(c))yield return child;}}
  static void Check(bool ok,string name){Console.WriteLine((ok?"PASS: ":"FAIL: ")+name);if(ok)passed++;else failed++;}
  [STAThread] static int Main(string[] args){try{Directory.CreateDirectory(args[0]);typeof(PetData).GetField("Root").SetValue(null,args[0]);typeof(Diagnostics).GetField("Folder").SetValue(null,Path.Combine(args[0],"Logs"));Application.EnableVisualStyles();foreach(float font in new[]{10f,14f,18f})using(var form=new MemoryForm(new MemoryOptions{Folder=Path.Combine(args[0],"memory")})){
   form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new Point(-20000,-20000);form.Font=new Font("Microsoft YaHei UI",font);form.ClientSize=new Size(720,560);form.Show();Application.DoEvents();var tabs=All(form).OfType<TabControl>().Single();
   for(int i=0;i<tabs.TabPages.Count;i++){tabs.SelectedIndex=i;Application.DoEvents();var page=tabs.SelectedTab;var all=All(page).ToArray();string name="memory-"+font+"-tab"+i;
    using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));bitmap.Save(Path.Combine(args[0],name+".png"));}Console.WriteLine("IMAGE "+Path.Combine(args[0],name+".png"));
    Check(all.OfType<Panel>().Where(p=>p.AutoScroll).All(p=>!p.HorizontalScroll.Visible),name+" no horizontal scrolling");var ime=typeof(Control).GetProperty("CanEnableIme",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);Check(!(bool)ime.GetValue(tabs,null),name+" navigation header does not activate IME");Check(all.OfType<TextBox>().Where(t=>t.Enabled&&!t.ReadOnly&&!(t.Parent is UpDownBase)).All(t=>t.ImeMode!=ImeMode.Disable&&(bool)ime.GetValue(t,null)),name+" editable text retains IME capability");
    Check(all.OfType<TextBox>().Where(t=>!t.Multiline).All(t=>t.Height>=t.Font.Height+(t.Parent is UpDownBase?3:4)),name+" input text height");
    foreach(var viewport in all.OfType<Panel>().Where(v=>v.AutoScroll)){var last=All(viewport).Where(c=>c is Button||c is CheckBox||c is TextBox).LastOrDefault();if(last!=null){viewport.ScrollControlIntoView(last);Application.DoEvents();var pos=viewport.PointToClient(last.PointToScreen(Point.Empty));Check(Rectangle.Intersect(viewport.ClientRectangle,new Rectangle(pos,last.Size)).Height>=Math.Min(last.Height,20),name+" last control reachable");}}
    Check(all.OfType<Button>().All(b=>b.Parent.ClientRectangle.Contains(b.Bounds)),name+" buttons fit rows");
    Check(all.OfType<Label>().All(l=>l.Right<=l.Parent.ClientSize.Width),name+" labels fit available width");
    Check(All(form).OfType<Button>().Where(b=>b.Text=="保存设置").All(b=>form.ClientRectangle.Contains(form.RectangleToClient(b.RectangleToScreen(b.ClientRectangle)))),name+" save visible");
   }
  }Console.WriteLine("TOTAL PASS: "+passed+"; FAIL: "+failed);return failed==0?0:1;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
 }
}
