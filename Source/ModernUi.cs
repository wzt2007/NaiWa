using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Naiwa {
    // Complete construction and styling before the first visible frame.
    class StyledForm:Form {
        bool preparing,prepared;
        public StyledForm(){DoubleBuffered=true;SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);}
        void PrepareOnce(){if(prepared||preparing||IsDisposed)return;preparing=true;try{ModernUi.Prepare(this);prepared=true;}finally{preparing=false;}}
        protected override void SetVisibleCore(bool value){if(value)PrepareOnce();base.SetVisibleCore(value);}
        protected override void OnLoad(EventArgs e){PrepareOnce();base.OnLoad(e);PerformLayout();}
    }
    // Tab headers navigate pages; only editable descendants should activate the IME.
    // On this Windows/.NET Framework stack, the stock header leaks one USER input-context
    // resource per window lifecycle. Do not set ImeMode.Disable: it propagates to editors.
    sealed class NavigationTabs:TabControl {
        protected override bool CanEnableIme { get { return false; } }
    }
    // Shared native-control styling; no browser dependency and no changes to data or permissions.
    static class ModernUi {
        public static readonly Color Canvas=Color.FromArgb(246,247,245);
        public static readonly Color Ink=Color.FromArgb(38,47,43);
        public static readonly Color Muted=Color.FromArgb(111,122,115);
        public static readonly Color Accent=Color.FromArgb(42,115,87);
        public static readonly Color Line=Color.FromArgb(225,231,226);
        sealed class MenuRenderer:ToolStripProfessionalRenderer {
            public MenuRenderer(){RoundedEdges=false;}
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){e.Graphics.Clear(Color.FromArgb(250,252,252));}
            protected override void OnRenderImageMargin(ToolStripRenderEventArgs e){}
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){using(var pen=new Pen(Line))e.Graphics.DrawRectangle(pen,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);}
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){if(!e.Item.Selected||!e.Item.Enabled)return;var r=new Rectangle(4,1,e.Item.Width-8,e.Item.Height-2);using(var path=new GraphicsPath()){int d=10;path.AddArc(r.Left,r.Top,d,d,180,90);path.AddArc(r.Right-d,r.Top,d,d,270,90);path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.Left,r.Bottom-d,d,d,90,90);path.CloseFigure();e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;using(var b=new SolidBrush(Color.FromArgb(226,241,237)))e.Graphics.FillPath(b,path);}}
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){e.TextColor=!e.Item.Enabled?Muted:e.Item.Text.Contains("退出")?Color.FromArgb(174,61,65):Ink;base.OnRenderItemText(e);}
            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e){using(var pen=new Pen(Line))e.Graphics.DrawLine(pen,14,e.Item.Height/2,e.Item.Width-14,e.Item.Height/2);}
            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e){var r=e.ImageRectangle;using(var pen=new Pen(Accent,2)){e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;e.Graphics.DrawLines(pen,new[]{new Point(r.Left+2,r.Top+r.Height/2),new Point(r.Left+r.Width/2-1,r.Bottom-3),new Point(r.Right-1,r.Top+3)});}}
        }
        public static void Menu(ContextMenuStrip menu){menu.Renderer=new MenuRenderer();menu.Font=new Font("Microsoft YaHei UI",10);menu.Padding=new Padding(5,7,5,7);menu.ShowImageMargin=false;menu.ShowCheckMargin=true;menu.BackColor=Color.FromArgb(250,252,252);menu.DropShadowEnabled=true;Action arrange=()=>{foreach(ToolStripItem item in menu.Items){item.Padding=item is ToolStripSeparator?new Padding(0,3,0,3):new Padding(9,8,16,8);}Rounded(menu);};menu.Opening+=delegate{arrange();};menu.SizeChanged+=delegate{Rounded(menu);};arrange();}
        public static void FloatingChat(Form form){Apply(form);form.BackColor=Color.Magenta;form.TransparencyKey=Color.Magenta;form.Opacity=0.84;foreach(Control child in form.Controls)if(child is Label)child.BackColor=Color.White;form.Resize+=delegate{Rounded(form);};Rounded(form);}
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
        internal static void Prepare(Form form){
            if(form.IsDisposed)return;
            var watch=System.Diagnostics.Stopwatch.StartNew();var suspended=new List<Control>();
            Action<Control> hold=null;hold=c=>{c.SuspendLayout();suspended.Add(c);foreach(Control child in c.Controls)hold(child);};hold(form);
            try{Apply(form);}finally{for(int i=suspended.Count-1;i>=0;i--)if(!suspended[i].IsDisposed)suspended[i].ResumeLayout(true);}
            Diagnostics.Write("ui.window_prepare","type="+form.GetType().Name+" beforeVisible="+(!form.Visible)+" elapsedMs="+watch.ElapsedMilliseconds);
        }
        sealed class Marker {public Marker(){} public bool Done;}
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control,Marker> styled=new System.Runtime.CompilerServices.ConditionalWeakTable<Control,Marker>();
        static void Rounded(Control c){if(c.Width<10||c.Height<10)return;int d=12;using(var p=new GraphicsPath()){p.AddArc(0,0,d,d,180,90);p.AddArc(c.Width-d-1,0,d,d,270,90);p.AddArc(c.Width-d-1,c.Height-d-1,d,d,0,90);p.AddArc(0,c.Height-d-1,d,d,90,90);p.CloseFigure();var old=c.Region;c.Region=new Region(p);if(old!=null)old.Dispose();}}
        public static void Apply(Control c){if(c is ConversationView||c is ChatConversationList)return;
            if(styled.GetOrCreateValue(c).Done)return;styled.GetOrCreateValue(c).Done=true;
            if(c.ForeColor==SystemColors.ControlText)c.ForeColor=Ink;
            var form=c as Form;if(form!=null){form.BackColor=Canvas;form.Icon=Program.AppIcon;
                if(!(form is Pet)&&!(form is MiniChat)&&form.Controls.Count>0&&form.Controls.Cast<Control>().All(x=>x.Dock!=DockStyle.Fill)&&form.Controls.Cast<Control>().Any(x=>x.Dock==DockStyle.None))ReflowAbsolute(form);
Action frame=()=>{try{int corner=2;DwmSetWindowAttribute(form.Handle,33,ref corner,4);}catch(DllNotFoundException){}catch(EntryPointNotFoundException){}};if(form.IsHandleCreated)frame();else form.HandleCreated+=delegate{frame();};}
            var button=c as Button;if(button!=null&&!(button is WorkspaceNav)){
                bool primary=button.Text.StartsWith("发送")||new[]{"保存设置","保存","安装 / 更新","交给奶蛙创建","开始自由上网","新建预案","新增 / 更新"}.Contains(button.Text);
                button.FlatStyle=FlatStyle.Flat;button.FlatAppearance.BorderSize=primary?0:1;button.FlatAppearance.BorderColor=Line;button.BackColor=primary?Accent:Color.White;button.ForeColor=primary?Color.White:Ink;button.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(35,99,75):Color.FromArgb(238,244,239);button.FlatAppearance.MouseDownBackColor=Color.FromArgb(207,227,214);button.Cursor=Cursors.Hand;button.TextAlign=ContentAlignment.MiddleCenter;
                button.Padding=new Padding(10,4,10,4);button.MinimumSize=new Size(button.MinimumSize.Width,Math.Max(button.MinimumSize.Height,button.Font.Height+16));
                if(button.Parent is FlowLayoutPanel){button.AutoSize=true;button.AutoSizeMode=AutoSizeMode.GrowAndShrink;button.Margin=new Padding(4);}
                if(button.Region!=null){button.Region.Dispose();button.Region=null;}
            }
            var text=c as TextBoxBase;if(text!=null){text.BackColor=Color.White;text.ForeColor=Ink;if(text.BorderStyle!=BorderStyle.None)text.BorderStyle=BorderStyle.FixedSingle;var rich=text as RichTextBox;if(rich!=null)rich.BorderStyle=BorderStyle.None;}
            var list=c as ListBox;if(list!=null){list.BackColor=Color.White;list.BorderStyle=BorderStyle.FixedSingle;list.IntegralHeight=false;list.DrawMode=DrawMode.OwnerDrawFixed;list.ItemHeight=list.Font.Height+12;list.DrawItem+=delegate(object sender,DrawItemEventArgs e){if(e.Index<0||e.Index>=list.Items.Count)return;bool chosen=(e.State&DrawItemState.Selected)!=0;using(var brush=new SolidBrush(chosen?Color.FromArgb(226,239,231):Color.White))e.Graphics.FillRectangle(brush,e.Bounds);var rect=e.Bounds;rect.Inflate(-8,0);TextRenderer.DrawText(e.Graphics,Convert.ToString(list.Items[e.Index]),list.Font,rect,chosen?Accent:Ink,TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine);if((e.State&DrawItemState.Focus)!=0)e.DrawFocusRectangle();};}
            var combo=c as ComboBox;if(combo!=null){combo.FlatStyle=FlatStyle.Flat;combo.BackColor=Color.White;}
            var number=c as NumericUpDown;if(number!=null){number.BorderStyle=BorderStyle.FixedSingle;number.BackColor=Color.White;return;}
            var check=c as CheckBox;if(check!=null){check.FlatStyle=FlatStyle.Standard;check.Cursor=Cursors.Hand;}
            var tabs=c as TabControl;if(tabs!=null){tabs.DrawMode=TabDrawMode.OwnerDrawFixed;tabs.SizeMode=TabSizeMode.Normal;tabs.ItemSize=new Size(0,Math.Max(38,tabs.Font.Height+18));tabs.Padding=new Point(18,8);tabs.DrawItem+=delegate(object sender,DrawItemEventArgs e){if(e.Index<0||e.Index>=tabs.TabPages.Count)return;bool selected=tabs.SelectedIndex==e.Index;using(var brush=new SolidBrush(selected?Color.White:Canvas))e.Graphics.FillRectangle(brush,e.Bounds);TextRenderer.DrawText(e.Graphics,tabs.TabPages[e.Index].Text,tabs.Font,e.Bounds,selected?Accent:Muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);if(selected)using(var pen=new Pen(Accent,3))e.Graphics.DrawLine(pen,e.Bounds.Left+14,e.Bounds.Bottom-2,e.Bounds.Right-14,e.Bounds.Bottom-2);};}
            var grid=c as DataGridView;if(grid!=null){grid.EnableHeadersVisualStyles=false;grid.BackgroundColor=Color.White;grid.BorderStyle=BorderStyle.None;grid.GridColor=Line;grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;grid.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;grid.ColumnHeadersDefaultCellStyle.BackColor=Canvas;grid.ColumnHeadersDefaultCellStyle.ForeColor=Muted;grid.ColumnHeadersHeight=Math.Max(38,grid.Font.Height+18);grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(226,239,231);grid.DefaultCellStyle.SelectionForeColor=Ink;grid.RowTemplate.Height=Math.Max(36,grid.Font.Height+16);grid.DefaultCellStyle.Padding=new Padding(6);}
            var flow=c as FlowLayoutPanel;if(flow!=null&&flow.Parent is TableLayoutPanel&&flow.Controls.Count>0&&flow.Controls.Cast<Control>().All(x=>x is Button||x is Label||x is CheckBox||x is ComboBox)){
                flow.AutoSize=true;var table=(TableLayoutPanel)flow.Parent;int row=table.GetRow(flow);if(row>=0&&row<table.RowStyles.Count&&table.RowStyles[row].SizeType==SizeType.Absolute)table.RowStyles[row].SizeType=SizeType.AutoSize;
            }
            var label=c as Label;if(label!=null&&label.Parent is TableLayoutPanel){
                var table=(TableLayoutPanel)label.Parent;int row=table.GetRow(label);if(row>=0&&row<table.RowStyles.Count&&table.RowStyles[row].SizeType==SizeType.Absolute){table.RowStyles[row].SizeType=SizeType.AutoSize;label.AutoSize=true;label.Dock=DockStyle.Top;}
                bool fitting=false;Action fit=()=>{if(fitting||table.ClientSize.Width<80||label.IsDisposed)return;fitting=true;try{int col=table.GetColumn(label),span=table.GetColumnSpan(label);var widths=table.GetColumnWidths();if(col>=0&&col<widths.Length){int width=widths.Skip(col).Take(span).Sum()-label.Margin.Horizontal-6;var size=new Size(Math.Max(40,width),label.MaximumSize.Height);if(label.MaximumSize!=size)label.MaximumSize=size;}}finally{fitting=false;}};
                table.ClientSizeChanged+=delegate{fit();};label.TextChanged+=delegate{fit();};fit();
            }
            var page=c as TabPage;if(page!=null){page.UseVisualStyleBackColor=false;page.BackColor=Canvas;}
            c.ControlAdded+=delegate(object sender,ControlEventArgs e){Apply(e.Control);};
            foreach(Control child in c.Controls)Apply(child);
        }
        public static Control Welcome(Action<string> open){
            var root=new TableLayoutPanel{Dock=DockStyle.Fill,BackColor=Color.White,ColumnCount=1,RowCount=3};root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.Percent,45));root.RowStyles.Add(new RowStyle(SizeType.AutoSize));root.RowStyles.Add(new RowStyle(SizeType.Percent,55));
            var center=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,RowCount=3,Margin=new Padding(16)};center.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            var title=new Label{Text="今天，想一起做些什么？",AutoSize=true,Anchor=AnchorStyles.None,Font=new Font("Microsoft YaHei UI",20,FontStyle.Bold),Margin=new Padding(0,0,0,16)};
            var subtitle=new Label{Text="问题、想法、任务，都可以从这里开始。",AutoSize=true,Anchor=AnchorStyles.None,ForeColor=Muted,Margin=new Padding(0,0,0,24)};
            var actions=new FlowLayoutPanel{Anchor=AnchorStyles.None,AutoSize=true,WrapContents=true};foreach(var pair in new[]{new[]{"连接模型","api_settings"},new[]{"探索工具","workspace_tools"},new[]{"我的记忆","workspace_memory"}}){string target=pair[1];var button=new Button{Text=pair[0],AutoSize=true};button.Click+=delegate{open(target);};actions.Controls.Add(button);}center.Controls.Add(title,0,0);center.Controls.Add(subtitle,0,1);center.Controls.Add(actions,0,2);root.Controls.Add(center,0,1);root.SizeChanged+=delegate{bool roomy=root.ClientSize.Height>=220;title.Visible=actions.Visible=roomy;subtitle.Text=roomy?"问题、想法、任务，都可以从这里开始。":"在下方输入，开始和奶蛙交流。";subtitle.Margin=new Padding(0,0,0,roomy?24:0);};center.SizeChanged+=delegate{int width=Math.Max(200,center.ClientSize.Width-20);title.MaximumSize=subtitle.MaximumSize=new Size(width,0);actions.MaximumSize=new Size(width,0);};return root;
        }
        public static void ReflowAbsolute(Control container){
            var controls=container.Controls.Cast<Control>().OrderBy(x=>x.Top).ThenBy(x=>x.Left).ToArray();if(controls.Length==0)return;
            container.SuspendLayout();container.Controls.Clear();
            var viewport=new Panel{Dock=DockStyle.Fill,AutoScroll=true,Padding=new Padding(18)};
            var stack=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,Margin=Padding.Empty};stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));viewport.Controls.Add(stack);container.Controls.Add(viewport);
            var groups=new List<List<Control>>();foreach(var control in controls){if(groups.Count==0||Math.Abs(control.Top-groups.Last()[0].Top)>10)groups.Add(new List<Control>());groups.Last().Add(control);}
            foreach(var group in groups){
                if(group.All(x=>x is Button)){var bar=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,WrapContents=true,Margin=new Padding(0,8,0,10)};foreach(var button in group){button.Dock=DockStyle.None;button.AutoSize=true;button.MinimumSize=new Size(86,36);bar.Controls.Add(button);}stack.Controls.Add(bar);continue;}
                var row=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=group.Count,RowCount=1,Margin=new Padding(0,3,0,6)};
                double total=group.Sum(x=>Math.Max(80,x.Width));int col=0;
                foreach(var control in group){int oldHeight=control.Height;row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,(float)(100*Math.Max(80,control.Width)/total)));control.Dock=DockStyle.Top;control.Margin=new Padding(3,3,8,3);
                    var label=control as Label;if(label!=null){label.AutoSize=true;label.AutoEllipsis=false;label.MaximumSize=new Size(600,0);label.MinimumSize=Size.Empty;}
                    var check=control as CheckBox;if(check!=null){check.AutoSize=true;check.MaximumSize=new Size(600,0);}
                    var box=control as TextBox;if(box!=null&&box.Multiline){box.MinimumSize=new Size(0,Math.Max(95,oldHeight));box.Height=Math.Max(95,oldHeight);}
                    var list=control as ListBox;if(list!=null){list.MinimumSize=new Size(0,Math.Max(130,oldHeight));list.Height=Math.Max(130,oldHeight);}
                    row.Controls.Add(control,col++,0);
                }
                row.SizeChanged+=delegate{if(row.ClientSize.Width<80)return;var widths=row.GetColumnWidths();for(int i=0;i<group.Count&&i<widths.Length;i++)if(group[i] is Label||group[i] is CheckBox)group[i].MaximumSize=new Size(Math.Max(60,widths[i]-16),0);};stack.Controls.Add(row);
            }
            var form=container as Form;if(form!=null){form.FormBorderStyle=FormBorderStyle.Sizable;form.MaximizeBox=true;form.MinimumSize=new Size(Math.Min(600,form.Width),Math.Min(440,form.Height));}
            container.ResumeLayout(true);
        }
        public static void SettingsSheet(Form form,TableLayoutPanel body,Control footer,string title,string description){
            form.SuspendLayout();form.Controls.Clear();body.Controls.Remove(footer);body.Dock=DockStyle.Top;body.AutoSize=true;body.AutoScroll=false;body.Padding=new Padding(4);body.RowStyles.Clear();
            foreach(Control child in body.Controls){child.Dock=DockStyle.Top;child.Margin=new Padding(0,4,0,10);var label=child as Label;if(label!=null)label.AutoSize=true;var text=child as TextBox;if(text!=null&&text.Multiline){text.Height=120;text.MinimumSize=new Size(0,120);}}
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(24),ColumnCount=1,RowCount=3};layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var header=new Label{Text=title+"\n"+description,AutoSize=true,Margin=new Padding(0,0,0,18),ForeColor=Ink};layout.Controls.Add(header,0,0);var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true};scroll.Controls.Add(body);layout.Controls.Add(scroll,0,1);footer.Dock=DockStyle.Fill;footer.AutoSize=true;layout.Controls.Add(footer,0,2);form.Controls.Add(layout);
            body.ColumnStyles.Clear();body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            bool fitting=false;int fittedWidth=-1,fittedFont=-1;Action fit=()=>{if(fitting||scroll.ClientSize.Width<100||body.IsDisposed)return;fitting=true;try{
                int width=Math.Max(100,scroll.ClientSize.Width-SystemInformation.VerticalScrollBarWidth-2);int fontHeight=form.Font.Height;if(width==fittedWidth&&fontHeight==fittedFont)return;fittedWidth=width;fittedFont=fontHeight;body.MinimumSize=new Size(width,0);body.MaximumSize=new Size(width,0);body.Width=width;
                foreach(Control control in body.Controls)if(control is Label||control is CheckBox){int available=Math.Max(60,width-body.Padding.Horizontal-control.Margin.Horizontal);control.MaximumSize=new Size(available,0);control.AutoSize=control is Label;if(control is CheckBox){control.Width=available;control.Height=Math.Max(control.Font.Height+8,TextRenderer.MeasureText(control.Text,control.Font,new Size(Math.Max(20,available-26),Int32.MaxValue),TextFormatFlags.WordBreak).Height+8);}}
                header.MaximumSize=new Size(Math.Max(100,layout.ClientSize.Width-layout.Padding.Horizontal),0);footer.MaximumSize=new Size(Math.Max(100,layout.ClientSize.Width-layout.Padding.Horizontal),0);
            }finally{fitting=false;}};
            scroll.ClientSizeChanged+=delegate{fit();};form.FontChanged+=delegate{fit();};form.Shown+=delegate{fit();Diagnostics.Write("ui.api_settings.layout","boundedWidth=true verticalScroll=true font="+form.Font.SizeInPoints);};body.SizeChanged+=delegate{fit();};
            form.ClientSize=new Size(720,720);form.MinimumSize=new Size(580,480);form.FormBorderStyle=FormBorderStyle.Sizable;form.MaximizeBox=true;form.ResumeLayout(true);
        }
    }
}
