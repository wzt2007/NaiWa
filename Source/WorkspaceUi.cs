using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace Naiwa {
    sealed class WorkspaceEntry {
        public string Group,Target,Title,Description;
        public WorkspaceEntry(string group,string target,string title,string description){Group=group;Target=target;Title=title;Description=description;}
    }
    sealed class WorkspaceCard:Panel {
        public WorkspaceCard(){DoubleBuffered=true;BackColor=Color.White;Padding=new Padding(22);}
        GraphicsPath Outline(){var path=new GraphicsPath();float d=16,w=Math.Max(18,Width-1),h=Math.Max(18,Height-1);path.AddArc(0,0,d,d,180,90);path.AddArc(w-d,0,d,d,270,90);path.AddArc(w-d,h-d,d,d,0,90);path.AddArc(0,h-d,d,d,90,90);path.CloseFigure();return path;}
        protected override void OnPaintBackground(PaintEventArgs e){e.Graphics.Clear(Parent==null?ModernUi.Canvas:Parent.BackColor);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;using(var path=Outline())using(var fill=new SolidBrush(BackColor))e.Graphics.FillPath(fill,path);}
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;using(var path=Outline())using(var pen=new Pen(ModernUi.Line))e.Graphics.DrawPath(pen,path);}
    }
    sealed class WorkspaceNav:Button {
        public bool Selected;readonly string symbol;
        public WorkspaceNav(string text,string symbol){Text=text;this.symbol=symbol;AutoSize=false;Height=46;Width=180;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Hand;TextAlign=ContentAlignment.MiddleLeft;AccessibleName=text;SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint,true);}
        protected override void OnPaint(PaintEventArgs e){e.Graphics.Clear(Selected?Color.FromArgb(225,239,232):Parent==null?Color.White:Parent.BackColor);var ink=Selected?ModernUi.Accent:ModernUi.Ink;if(Selected)using(var b=new SolidBrush(ModernUi.Accent))e.Graphics.FillRectangle(b,0,10,3,Height-20);TextRenderer.DrawText(e.Graphics,symbol,Font,new Rectangle(16,0,26,Height),ink,TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter);TextRenderer.DrawText(e.Graphics,Text,Font,new Rectangle(50,0,Width-55,Height),ink,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);if(Focused)ControlPaint.DrawFocusRectangle(e.Graphics,new Rectangle(4,4,Width-9,Height-9),ink,BackColor);}
    }
    sealed class WorkspaceShell:UserControl {
        readonly Panel content=new Panel{Dock=DockStyle.Fill};
        readonly Dictionary<string,Control> pages=new Dictionary<string,Control>();
        readonly Dictionary<string,WorkspaceNav> navigation=new Dictionary<string,WorkspaceNav>();
        readonly Action<string> open;
        readonly Func<string,bool> readSwitch;
        readonly Action<string,bool> writeSwitch;
        readonly Dictionary<string,CheckBox> switches=new Dictionary<string,CheckBox>();
        bool refreshing;
        static bool IsSwitch(string target){return target=="chat_bar"||target=="startup";}
        void RefreshSwitches(){refreshing=true;try{foreach(var pair in switches){try{pair.Value.Checked=readSwitch(pair.Key);pair.Value.Text=pair.Value.Checked?"已开启":"已关闭";pair.Value.Enabled=true;}catch{pair.Value.Text="读取失败";pair.Value.Enabled=false;}}}finally{refreshing=false;}}

        readonly ToolTip hints=new ToolTip{AutoPopDelay=20000,InitialDelay=350};
        readonly Label model;Label chatTitle; TableLayoutPanel outerFrame; Control sidebar;
        public void HideSidebar(){sidebar.Visible=false;outerFrame.ColumnStyles[0].Width=0;}
        public static readonly WorkspaceEntry[] Entries={
            new WorkspaceEntry("tools","mcp_settings","MCP 服务","连接外部工具，查看连接状态与工具权限。"),
            new WorkspaceEntry("tools","mcp_smart_add","智能添加 MCP","描述需要的能力，搜索并核对服务配置。"),
            new WorkspaceEntry("tools","plugins","插件中心","创建、安装和管理工具、技能与操作面板。"),
            new WorkspaceEntry("tools","capabilities","能力自检","查看当前可用能力，以及未开放的原因。"),
            new WorkspaceEntry("memory","memory_settings","记忆库","查找、编辑记忆，设置存储与召回方式。"),
            new WorkspaceEntry("memory","growth","成长档案","查看从日常交流中形成的偏好与习惯。"),
            new WorkspaceEntry("memory","day_history","每日记录","按日期查阅对话和实际操作记录。"),
            new WorkspaceEntry("memory","reports","研究资料","查找已保存的探索报告与来源。"),
            new WorkspaceEntry("memory","folder_permissions","文件夹权限","管理当前记忆范围内允许访问的文件夹。"),
            new WorkspaceEntry("tasks","daily_tasks","每日任务","安排任务；单独设置能力、审批和执行时间。"),
            new WorkspaceEntry("tasks","online_settings","自由探索","设置探索主题、时间、预算和兴趣。"),
            new WorkspaceEntry("tasks","proactive_settings","主动说话","调整主动交流频率、安静时段与提醒。"),
            new WorkspaceEntry("settings","api_settings","模型与连接","管理本地、官方和中转连接，设置认证并检测模型能力。"),
            new WorkspaceEntry("settings","character","角色与表达","统一填写身份、性格、相处方式与说话风格。"),
            new WorkspaceEntry("settings","pet_interactions","奶蛙的交互","文件右键吃掉、确认气泡与回收站；设置菜单名字和开关。"),
            new WorkspaceEntry("settings","pet_appearance","桌面形象与皮肤","调整大小、颜色、空闲动作与说话气泡，管理和切换已命名皮肤。"),
            new WorkspaceEntry("settings","chat_bar","悬浮聊天条","显示或隐藏桌面的快捷聊天入口。"),
            new WorkspaceEntry("settings","startup","开机启动","设置是否随 Windows 启动。"),
            new WorkspaceEntry("settings","breeding","分享奶蛙","生成不携带私人数据的新生分享包。"),
            new WorkspaceEntry("settings","upgrade_projects","改造工作区","管理需要审批与验收的程序改造预案。"),
            new WorkspaceEntry("activity","diagnostics","诊断日志","查看运行记录、错误与导出诊断包。"),
            new WorkspaceEntry("activity","capabilities","运行状态","查看当前版本、连接、任务与可用工具。")
        };
        static readonly string[] GroupKeys={"chat","tools","memory","tasks","settings","activity"};
        static readonly string[] GroupTitles={"对话","工具与插件","记忆与资料","任务与探索","设置","运行记录"};
        static readonly string[] Symbols={"○","◇","▤","◷","⚙","≡"};
        public WorkspaceShell(Control chat,Control[] sessionControls,Action<string> open,string modelName,Func<string,bool> readSwitch,Action<string,bool> writeSwitch){
            this.open=open;this.readSwitch=readSwitch;this.writeSwitch=writeSwitch;Dock=DockStyle.Fill;BackColor=ModernUi.Canvas;
            var frame=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty,Padding=Padding.Empty};frame.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,208));frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));Controls.Add(frame);
            outerFrame=frame;var side=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,BackColor=Color.White,Padding=new Padding(14,24,14,18),Margin=Padding.Empty};side.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));side.RowStyles.Add(new RowStyle(SizeType.Absolute,82));side.RowStyles.Add(new RowStyle(SizeType.Absolute,48));side.RowStyles.Add(new RowStyle(SizeType.Percent,100));side.RowStyles.Add(new RowStyle(SizeType.Absolute,65));
            sidebar=side;var brand=new Panel{Dock=DockStyle.Fill,BackColor=Color.White};brand.Controls.Add(new Label{Text="奶蛙",Font=new Font("Microsoft YaHei UI",20,FontStyle.Bold),AutoSize=true,Location=new Point(12,0),ForeColor=ModernUi.Accent});brand.Controls.Add(new Label{Text="你的日常工作伙伴",AutoSize=true,Location=new Point(14,43),ForeColor=ModernUi.Muted});side.Controls.Add(brand,0,0);
            var find=new Button{Text="查找功能",Dock=DockStyle.Fill,Margin=new Padding(4,0,4,10),TextAlign=ContentAlignment.MiddleLeft};hints.SetToolTip(find,"查找功能 · Ctrl + K");find.Click+=delegate{Search();};side.Controls.Add(find,0,1);
            var nav=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=false,BackColor=Color.White,Margin=Padding.Empty};side.Controls.Add(nav,0,2);
            for(int i=0;i<GroupKeys.Length;i++){string key=GroupKeys[i];var b=new WorkspaceNav(GroupTitles[i],Symbols[i]){Margin=new Padding(0,3,0,3)};b.Click+=delegate{SelectPage(key);};nav.Controls.Add(b);navigation[key]=b;}
            nav.SizeChanged+=delegate{foreach(Control b in nav.Controls)b.Width=Math.Max(120,nav.ClientSize.Width-2);};
            var foot=new Label{Text="奶蛙工作空间\n"+AgentTools.Build.Replace("capability-tools-","版本 "),Dock=DockStyle.Fill,ForeColor=ModernUi.Muted,TextAlign=ContentAlignment.BottomLeft,Padding=new Padding(12,0,0,0)};side.Controls.Add(foot,0,3);frame.Controls.Add(side,0,0);frame.Controls.Add(content,1,0);
            var chatPage=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=2,ColumnCount=1,Padding=new Padding(28,24,28,18),Margin=Padding.Empty};chatPage.RowStyles.Add(new RowStyle(SizeType.AutoSize));chatPage.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var head=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,RowCount=2,Margin=new Padding(0,0,0,18)};head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var labels=new TableLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,ColumnCount=1,RowCount=2,Margin=Padding.Empty};chatTitle=new Label{Text="和奶蛙一起",Font=new Font("Microsoft YaHei UI",20,FontStyle.Bold),AutoSize=true,Margin=new Padding(0,0,0,6)};labels.Controls.Add(chatTitle,0,0);model=new Label{Text="当前模型 · "+(String.IsNullOrWhiteSpace(modelName)?"尚未设置":modelName),AutoSize=true,ForeColor=ModernUi.Muted,Margin=Padding.Empty};labels.Controls.Add(model,0,1);head.Controls.Add(labels,0,0);
            var headActions=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};var controls=new Button{Text="本次会话 ▾",AutoSize=true};headActions.Controls.Add(controls);head.Controls.Add(headActions,1,0);
            var session=new WorkspaceCard{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(16),Margin=new Padding(0,14,0,0),Visible=false};var stack=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1};
            var toggles=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,WrapContents=true};foreach(var c in sessionControls.Take(3).Concat(sessionControls.Skip(5))){c.AutoSize=true;c.Margin=new Padding(0,4,20,10);toggles.Controls.Add(c);}stack.Controls.Add(toggles);
            var approval=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,WrapContents=true};approval.Controls.Add(new Label{Text="操作审批",AutoSize=true,Margin=new Padding(0,7,14,0)});sessionControls[3].Width=140;approval.Controls.Add(sessionControls[3]);stack.Controls.Add(approval);var notice=sessionControls[4];notice.AutoSize=true;notice.Margin=new Padding(0,8,0,0);stack.Controls.Add(notice);stack.SizeChanged+=delegate{notice.MaximumSize=new Size(Math.Max(180,stack.ClientSize.Width-12),0);};session.Controls.Add(stack);head.Controls.Add(session,0,1);head.SetColumnSpan(session,2);controls.Click+=delegate{session.Visible=!session.Visible;controls.Text=session.Visible?"收起会话 ▴":"本次会话 ▾";Diagnostics.Write("ui.session","expanded="+session.Visible);};
            chatPage.Controls.Add(head,0,0);chat.Dock=DockStyle.Fill;chat.Margin=Padding.Empty;chatPage.Controls.Add(chat,0,1);pages["chat"]=chatPage;
            pages["tools"]=Hub("工具与插件","连接外部能力，扩展奶蛙能做的事。","tools");pages["memory"]=Hub("记忆与资料","让积累的对话、习惯和资料各有归处。","memory");pages["tasks"]=Hub("任务与探索","安排要做的事，管理主动探索与提醒。","tasks");pages["settings"]=Hub("设置","连接、角色与桌面体验，在这里调整。","settings");pages["activity"]=Hub("运行记录","了解发生了什么，以及哪里需要处理。","activity");
            foreach(var page in pages.Values){page.Visible=false;content.Controls.Add(page);}SelectPage("chat");
            SizeChanged+=delegate{float scale=Font.Size/10f;frame.ColumnStyles[0].Width=sidebar.Visible?(Width<1000*scale?184*scale:208*scale):0;};
            var stateTimer=new System.Windows.Forms.Timer{Interval=1000};stateTimer.Tick+=delegate{if(Visible&&pages["settings"].Visible)RefreshSwitches();};stateTimer.Start();Disposed+=delegate{stateTimer.Dispose();hints.Dispose();};
        }
        public void UpdateConversation(string title){chatTitle.Text=MemoryBudget.Clip(title,54);hints.SetToolTip(chatTitle,title);}
        public void UpdateModel(string name){model.Text="当前模型 · "+(String.IsNullOrWhiteSpace(name)?"尚未设置":name);hints.SetToolTip(model,model.Text);}
        Control Hub(string title,string description,string group){
            var page=new Panel{Dock=DockStyle.Fill,AutoScroll=true,Padding=new Padding(30,26,30,24),BackColor=ModernUi.Canvas,Margin=Padding.Empty};var layout=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,Margin=Padding.Empty};layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));page.Controls.Add(layout);
            layout.Controls.Add(new Label{Text=title,AutoSize=true,Font=new Font("Microsoft YaHei UI",20,FontStyle.Bold),Margin=new Padding(0,0,0,8)});layout.Controls.Add(new Label{Text=description,AutoSize=true,ForeColor=ModernUi.Muted,Margin=new Padding(0,0,0,24)});
            foreach(var entry in Entries.Where(x=>x.Group==group)){
                var card=new WorkspaceCard{Dock=DockStyle.Top,AutoSize=true,Margin=new Padding(0,0,0,12),Padding=new Padding(20,17,18,17)};
                var row=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,Margin=Padding.Empty};row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,92));
                var info=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,Margin=Padding.Empty};var name=new Label{Text=entry.Title,AutoSize=true,Font=new Font("Microsoft YaHei UI",12,FontStyle.Bold),Margin=new Padding(0,0,0,7)};var detail=new Label{Text=entry.Description,AutoSize=true,ForeColor=ModernUi.Muted,Margin=Padding.Empty};info.Controls.Add(name);info.Controls.Add(detail);info.SizeChanged+=delegate{detail.MaximumSize=new Size(Math.Max(120,info.ClientSize.Width-8),0);};row.Controls.Add(info,0,0);
                string target=entry.Target;
                if(IsSwitch(target)){
                    row.ColumnStyles[1].Width=120;
                    var toggle=new CheckBox{Appearance=Appearance.Button,AutoSize=false,Size=new Size(112,40),Anchor=AnchorStyles.Right,TextAlign=ContentAlignment.MiddleCenter,FlatStyle=FlatStyle.Flat,AccessibleName=entry.Title,Margin=new Padding(8,0,0,0)};
                    toggle.CheckedChanged+=delegate{toggle.BackColor=toggle.Checked?Color.FromArgb(225,239,232):Color.White;toggle.ForeColor=toggle.Checked?ModernUi.Accent:ModernUi.Muted;if(refreshing)return;try{writeSwitch(target,toggle.Checked);Diagnostics.Write("ui.switch","target="+target+" enabled="+toggle.Checked);}catch(Exception ex){Diagnostics.Error("ui.switch",ex);MessageBox.Show(FindForm(),ex.Message,"设置未完成");}finally{RefreshSwitches();}};
                    switches[target]=toggle;hints.SetToolTip(toggle,"点击开启或关闭"+entry.Title);row.Controls.Add(toggle,1,0);
                }else{
                    string caption=target=="breeding"?"导出…":target=="capabilities"||target=="diagnostics"||target=="day_history"||target=="reports"||target=="growth"?"查看 →":target=="mcp_smart_add"?"添加…":"设置 →";
                    var go=new Button{Text=caption,AutoSize=true,Anchor=AnchorStyles.Right,MinimumSize=new Size(84,38),Margin=new Padding(8,0,0,0)};go.Click+=delegate{open(target);RefreshSwitches();};hints.SetToolTip(go,entry.Title);row.Controls.Add(go,1,0);
                }card.Controls.Add(row);layout.Controls.Add(card);
            }
            return page;
        }
        public bool SelectPage(string name){Control page;if(!pages.TryGetValue(name,out page))return false;content.SuspendLayout();foreach(var pair in pages)pair.Value.Visible=pair.Key==name;page.BringToFront();RefreshSwitches();foreach(var pair in navigation){pair.Value.Selected=pair.Key==name;pair.Value.Invalidate();}content.ResumeLayout();Diagnostics.Write("ui.navigation","page="+name);return true;}
        public void Search(){
            using(var f=new StyledForm{Text="查找功能",ClientSize=new Size(650,460),MinimumSize=new Size(520,360),Font=Font,StartPosition=FormStartPosition.CenterParent}){
                var root=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(18),ColumnCount=1,RowCount=3};root.RowStyles.Add(new RowStyle(SizeType.AutoSize));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                var query=new TextBox{Dock=DockStyle.Top,Margin=new Padding(0,0,0,14)};var list=new ListBox{Dock=DockStyle.Fill,IntegralHeight=false};var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,FlowDirection=FlowDirection.RightToLeft};var go=new Button{Text="打开",AutoSize=true};bar.Controls.Add(go);root.Controls.Add(query,0,0);root.Controls.Add(list,0,1);root.Controls.Add(bar,0,2);f.Controls.Add(root);
                WorkspaceEntry[] found=new WorkspaceEntry[0];Action filter=()=>{found=Entries.Where(e=>(e.Title+e.Description+e.Target).IndexOf(query.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0).ToArray();list.Items.Clear();foreach(var e in found)list.Items.Add(e.Title+"    ·    "+GroupTitles[Array.IndexOf(GroupKeys,e.Group)]);if(list.Items.Count>0)list.SelectedIndex=0;};
                list.SelectedIndexChanged+=delegate{go.Text=list.SelectedIndex>=0&&IsSwitch(found[list.SelectedIndex].Target)?"前往设置":"打开";};string chosen=null;Action choose=()=>{if(list.SelectedIndex<0)return;chosen=found[list.SelectedIndex].Target;f.Close();};go.Click+=delegate{choose();};list.DoubleClick+=delegate{choose();};query.TextChanged+=delegate{filter();};f.AcceptButton=go;filter();f.Shown+=delegate{query.Focus();};f.ShowDialog(FindForm());if(chosen!=null){if(IsSwitch(chosen))SelectPage("settings");else open(chosen);}
            }
        }
    }
}
