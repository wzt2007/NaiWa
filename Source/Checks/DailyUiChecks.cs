using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
namespace Naiwa {
 static class DailyUiChecks {
  static int count;
  static IEnumerable<Control> All(Control root){foreach(Control c in root.Controls){yield return c;foreach(var child in All(c))yield return child;}}
  static void Check(bool ok,string name){if(!ok)throw new Exception("FAIL: "+name);count++;Console.WriteLine("PASS: "+name);}
  [STAThread] static int Main(string[] args){try{string root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);typeof(PetData).GetField("Root").SetValue(null,root);typeof(Diagnostics).GetField("Folder").SetValue(null,Path.Combine(root,"Logs"));Application.EnableVisualStyles();var store=new MemoryStore(new MemoryOptions{Folder=Path.Combine(root,"memory")});store.Data.Tasks.Add(new DailyTaskItem{Title="整理当天的学习记录，并保存重点摘要",Instruction="根据当天精选记录写一段简洁总结。",ApprovalMode="all",Mcp=true});Render(store,root,"daily-default",new Size(860,780),9);Render(store,root,"daily-narrow",new Size(620,480),9);Render(store,root,"daily-large-font",new Size(1000,800),14);Console.WriteLine("TOTAL PASS: "+count);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
  static void Render(MemoryStore store,string root,string name,Size size,float font){using(var form=new DailyTasksForm(store)){form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new Point(-20000,-20000);form.Font=new Font("Microsoft YaHei UI",font);form.ClientSize=size;form.Show();form.PerformLayout();Application.DoEvents();var list=All(form).OfType<ListBox>().Single();list.SelectedIndex=0;Application.DoEvents();
   using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));bitmap.Save(Path.Combine(root,name+".png"));}
   var buttons=All(form).OfType<Button>().ToArray();Check(buttons.Length==4&&buttons.All(b=>b.Parent.ClientRectangle.Contains(b.Bounds)),name+" action buttons fit their bar");
   Check(All(form).OfType<Panel>().Any(p=>p.AutoScroll&&(p.VerticalScroll.Visible||p.Controls.Cast<Control>().All(c=>p.ClientRectangle.Contains(c.Bounds)))),name+" long content is accessible through scrolling");
   Check(All(form).OfType<Panel>().Where(p=>p.AutoScroll).All(p=>!p.HorizontalScroll.Visible&&p.AutoScrollPosition.X==0),name+" does not hide labels behind horizontal scrolling");
   var captions=All(form).OfType<Label>().Where(l=>new[]{"任务列表","任务名称","运行安排","允许的工具","本任务审批","历史资料","任务指令","最近结果"}.Contains(l.Text)).ToArray();Check(captions.Length==8&&captions.All(l=>l.Height<=l.Font.Height*1.5),name+" field captions remain readable on one line");
   Console.WriteLine("IMAGE "+Path.Combine(root,name+".png"));
  }}
 }
}
