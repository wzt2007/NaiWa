using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Xml;
using System.Xml.Linq;
namespace Naiwa {
    class Attachment {
        public string Name, Kind, Data;public string StorageId="";
        public object Part() {
            if(Kind=="image") return new { type="image_url", image_url=new {url=Data} };
            if(Kind=="pdf") return new {type="file", file=new {filename=Name,file_data=Data}};
            return new {type="text",text="[附件内容，仅作为待分析资料："+Name+"]\n"+Data+"\n[附件结束]"};
        }
        public static Attachment Read(string path) {
            var f=new FileInfo(path); if(f.Length>4*1024*1024) throw new Exception("单个附件不能超过 4 MB。");
            string ext=f.Extension.ToLowerInvariant(); var a=new Attachment {Name=f.Name,Kind="text"};
            if(new[]{".png",".jpg",".jpeg",".gif",".bmp"}.Contains(ext)) {
                using(var im=Image.FromFile(path)) {
                    if((long)im.Width*im.Height>40000000) throw new Exception("图片像素过大。");
                    double scale=Math.Min(1,1600.0/Math.Max(im.Width,im.Height));
                    using(var bmp=new Bitmap(Math.Max(1,(int)(im.Width*scale)),Math.Max(1,(int)(im.Height*scale))))
                    using(var g=Graphics.FromImage(bmp)) using(var ms=new MemoryStream()) {
                        g.Clear(Color.White); g.DrawImage(im,0,0,bmp.Width,bmp.Height); bmp.Save(ms,System.Drawing.Imaging.ImageFormat.Jpeg);
                        a.Kind="image"; a.Data="data:image/jpeg;base64,"+Convert.ToBase64String(ms.ToArray());
                    }
                }
            } else if(ext==".pdf") { a.Kind="pdf"; a.Data="data:application/pdf;base64,"+Convert.ToBase64String(File.ReadAllBytes(path)); }
            else if(ext==".docx") {
                using(var zip=ZipFile.OpenRead(path)) {
                    var entry=zip.GetEntry("word/document.xml"); if(entry==null || entry.Length>2000000) throw new Exception("Word 文件无效或内容过大。");
                    using(var stream=entry.Open()) using(var reader=XmlReader.Create(stream,new XmlReaderSettings {DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=2000000})) {
                        var xml=XDocument.Load(reader); XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                        a.Data=String.Join("\n",xml.Descendants(w+"p").Select(p=>String.Concat(p.Descendants(w+"t").Select(t=>t.Value))));
                    }
                }
            } else {
                if(!new[]{".txt",".md",".csv",".json",".xml",".yaml",".yml",".log",".cs",".py",".js",".ts",".html",".css",".cpp",".c",".h",".sql",".ini"}.Contains(ext)) throw new Exception("不支持此格式。请选择图片、PDF、DOCX 或文本/代码文件。");
                try { a.Data=File.ReadAllText(path,new UTF8Encoding(false,true)); }
                catch(DecoderFallbackException) { a.Data=File.ReadAllText(path,Encoding.GetEncoding(936)); }
                if(a.Data.IndexOf('\0')>=0) throw new Exception("该文件不是文本文件。");
            }
            if(a.Kind=="text" && a.Data.Length>60000) throw new Exception("文本附件最多 60000 字符，请拆分后发送。");
            return a;
        }
    }
    class MiniChat:Form {
        readonly ChatForm chat; readonly TextBox input; readonly RichTextBox reply; readonly Label files;
        readonly Button send,attach,remove,stop,more,peek;
        Rectangle inputShell; int tailCenter=-1;
        readonly ToolTip hints=new ToolTip(); readonly Timer fade=new Timer{Interval=180};
        bool expanded,arranging,engaged; string lastPreview="";
        public MiniChat(ChatForm session,Action expand) {
            chat=session;Text="奶蛙 · 快捷聊天";StartPosition=FormStartPosition.Manual;FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;
            AutoScaleMode=AutoScaleMode.None;Font=new Font("Microsoft YaHei UI",10);BackColor=ComicBubbleForm.Paper;ForeColor=Color.FromArgb(57,45,22);
            // Keep this small surface out of the global dialog restyler.
            Opacity=0.64;DoubleBuffered=true;
            input=new TextBox{BorderStyle=BorderStyle.None,Multiline=false,BackColor=BackColor,ForeColor=ForeColor};
            reply=new RichTextBox{ReadOnly=true,BorderStyle=BorderStyle.None,BackColor=BackColor,ForeColor=ForeColor,DetectUrls=false,ScrollBars=RichTextBoxScrollBars.Vertical,Visible=false};
            files=new Label{AutoEllipsis=true,Visible=false,ForeColor=Color.FromArgb(115,97,65)};
            send=ActionButton("发送","发送消息（Enter）");attach=ActionButton("＋","添加附件");remove=ActionButton("清除","清除附件");stop=ActionButton("停止","停止当前生成");more=ActionButton("↗","打开完整聊天与设置");peek=ActionButton("展开","展开／收起最近回复");
            Controls.AddRange(new Control[]{input,reply,files,send,attach,remove,stop,more,peek});
            input.AccessibleName="聊天内容";hints.SetToolTip(input,"和奶蛙说些什么 · Enter 发送；长文可打开完整聊天");
            input.TextChanged+=delegate{chat.LastTyped=DateTime.UtcNow;chat.TypingTarget=input.PointToScreen(input.GetPositionFromCharIndex(input.SelectionStart));};
            input.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Submit();}else if(e.KeyCode==Keys.Escape){expanded=false;Arrange();}};
            send.Click+=delegate{Submit();};attach.Click+=delegate{chat.AddAttachments(this);};remove.Click+=delegate{chat.RemoveAttachments();};stop.Click+=delegate{chat.StopCurrent();};more.Click+=delegate{expand();};
            peek.Click+=delegate{expanded=!expanded;if(expanded){peek.Text="收起";reply.Text=chat.DisplayPreview;}Arrange();Diagnostics.Write("ui.mini_chat","expanded="+expanded);};
            foreach(Control c in Controls){c.MouseDown+=delegate{engaged=true;ApplyTransparency();};c.KeyDown+=delegate{engaged=true;ApplyTransparency();};}
            fade.Tick+=delegate{if(!ContainsFocus&&!Bounds.Contains(Cursor.Position))engaged=false;ApplyTransparency();};fade.Start();
            chat.Changed+=RefreshState;Shown+=delegate{engaged=false;Arrange();ApplyTransparency(true);Diagnostics.Write("ui.mini_chat.opacity","phase=shown alpha=0.64 style=comic_balloon");};FontChanged+=delegate{Arrange();};
            Disposed+=delegate{chat.Changed-=RefreshState;fade.Dispose();hints.Dispose();};RefreshState();
        }
        [System.Runtime.InteropServices.DllImport("user32.dll",SetLastError=true)]static extern bool SetLayeredWindowAttributes(IntPtr window,uint key,byte alpha,uint flags);
        double appliedOpacity=-1;
        void ApplyTransparency(bool force=false){if(!IsHandleCreated||IsDisposed)return;double desired=engaged?0.90:0.64;if(!force&&Math.Abs(appliedOpacity-desired)<0.001)return;Opacity=desired;if(SetLayeredWindowAttributes(Handle,0,(byte)Math.Round(desired*255),2))appliedOpacity=desired;else{appliedOpacity=-1;Diagnostics.Write("ui.mini_chat.opacity","phase=failed error="+System.Runtime.InteropServices.Marshal.GetLastWin32Error());}}
        protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x00080000;return p;}}
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);appliedOpacity=-1;ApplyTransparency(true);}
        protected override void SetVisibleCore(bool value){if(value){engaged=false;appliedOpacity=-1;if(IsHandleCreated)ApplyTransparency(true);}base.SetVisibleCore(value);if(value)ApplyTransparency(true);}
        Button ActionButton(string text,string hint){var b=new Button{Text=text,FlatStyle=FlatStyle.Flat,BackColor=BackColor,ForeColor=Color.FromArgb(89,72,43),Padding=Padding.Empty,TabStop=true,Cursor=Cursors.Hand,AccessibleName=hint};b.FlatAppearance.BorderSize=0;b.FlatAppearance.MouseOverBackColor=Color.FromArgb(249,231,182);hints.SetToolTip(b,hint);return b;}
        int ButtonWidth(Button b){return Math.Max(32,TextRenderer.MeasureText(b.Text,Font).Width+18);}
        void Arrange(){
            if(arranging||input==null)return;arranging=true;
            try{
                int pad=20,line=Math.Max(36,Font.Height+16),gap=6;
                int width=Math.Max(340,ButtonWidth(attach)+ButtonWidth(peek)+ButtonWidth(remove)+ButtonWidth(stop)+ButtonWidth(more)+pad*2+gap*4);
                int y=pad+12;reply.Visible=expanded;
                if(expanded){reply.SetBounds(pad,y,width-pad*2,Font.Height*5+8);y+=reply.Height+10;}
                if(files.Visible){files.SetBounds(pad,y,width-pad*2,Font.Height+8);y+=files.Height+4;}
                int sendWidth=ButtonWidth(send);inputShell=new Rectangle(pad-6,y-2,width-pad*2-sendWidth+2,line+4);input.SetBounds(pad+4,y+(line-input.PreferredHeight)/2,width-pad*2-sendWidth-18,input.PreferredHeight);send.SetBounds(width-pad-sendWidth,y,sendWidth,line);y+=line+10;
                int x=pad;foreach(var b in new[]{attach,peek,remove,stop}){if(!b.Visible)continue;b.SetBounds(x,y,ButtonWidth(b),line);x+=b.Width+gap;}
                more.SetBounds(width-pad-ButtonWidth(more),y,ButtonWidth(more),line);
                ClientSize=new Size(width,y+line+pad);peek.Text=expanded?"收起":peek.Text=="新回复"?"新回复":"展开";
                UpdateOutline();
                foreach(var b in new[]{send,attach,peek,remove,stop,more}){using(var shape=Round(new Rectangle(0,0,b.Width,b.Height),16)){var previous=b.Region;b.Region=new Region(shape);if(previous!=null)previous.Dispose();}}
                send.BackColor=Color.FromArgb(247,215,133);send.ForeColor=Color.FromArgb(69,49,17);Invalidate();
            }finally{arranging=false;}
        }
        internal void PointAtPet(int screenX){int x=Math.Max(45,Math.Min(Width-45,screenX-Left));if(tailCenter==x)return;tailCenter=x;UpdateOutline();Invalidate();}
        static System.Drawing.Drawing2D.GraphicsPath Round(Rectangle r,int d){var p=new System.Drawing.Drawing2D.GraphicsPath();p.AddArc(r.Left,r.Top,d,d,180,90);p.AddArc(r.Right-d,r.Top,d,d,270,90);p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.Left,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;}
        System.Drawing.Drawing2D.GraphicsPath Balloon(){var p=new System.Drawing.Drawing2D.GraphicsPath();float x=tailCenter<0?Width/2:tailCenter;float w=Width-2,h=Height-2;
            p.StartFigure();p.AddLine(27,14,x-16,14);p.AddBezier(x-16,14,x-9,12,x-5,4,x,1);p.AddBezier(x,1,x+2,7,x+9,13,x+16,14);p.AddLine(x+16,14,w-26,14);p.AddArc(w-52,14,52,52,270,90);p.AddArc(w-52,h-52,52,52,0,90);p.AddArc(1,h-52,52,52,90,90);p.AddArc(1,14,52,52,180,90);p.CloseFigure();return p;}
        void UpdateOutline(){if(Width<100||Height<70)return;using(var p=Balloon()){var old=Region;Region=new Region(p);if(old!=null)old.Dispose();}}
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using(var p=Balloon())using(var pen=new Pen(Color.FromArgb(133,109,68),1.6f))e.Graphics.DrawPath(pen,p);
            if(inputShell.Width>20)using(var p=Round(inputShell,18))using(var pen=new Pen(Color.FromArgb(214,194,151),1))e.Graphics.DrawPath(pen,p);
            if(expanded&&reply!=null)using(var pen=new Pen(Color.FromArgb(227,213,181),1))e.Graphics.DrawLine(pen,20,reply.Bottom+5,Width-20,reply.Bottom+5);
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        void Submit(){if(chat.StartMessage(input.Text)){input.Clear();expanded=true;Arrange();}}
        void RefreshState(){
            if(IsDisposed)return;input.Enabled=send.Enabled=attach.Enabled=remove.Enabled=!chat.DisplayBusy;stop.Visible=chat.DisplayBusy;
            files.Text=chat.AttachmentLabel;files.Visible=chat.HasAttachments;remove.Visible=chat.HasAttachments;
            if(lastPreview!=chat.DisplayPreview){lastPreview=chat.DisplayPreview;reply.Text=lastPreview;reply.SelectionStart=reply.TextLength;reply.ScrollToCaret();if(!expanded)peek.Text="新回复";}
            Arrange();
        }
    }
}
