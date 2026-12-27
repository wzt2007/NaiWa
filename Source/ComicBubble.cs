using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
namespace Naiwa {
    // One per-pixel surface: translucent fill, fully opaque glyphs and controls.
    class ComicBubbleForm:Form {
        internal static readonly Color Paper=Color.FromArgb(255,253,240);
        string caption="",body="",footer="",fullText="";bool confirm,tailUp,focusedYes,hasMore;float tailX;bool rendering;
        Rectangle yesRect,noRect,footerRect;readonly ToolTip hint=new ToolTip();
        protected ComicBubbleForm(){FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;AutoScaleMode=AutoScaleMode.None;Font=new Font("Microsoft YaHei UI",10);KeyPreview=true;}
        protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x80000;return p;}}
        protected void Content(string title,string text,bool ask,string foot){caption=title??"";fullText=text??"";body=fullText;confirm=ask;footer=foot??"";focusedYes=ConfirmYesFirst;
            // Only the display is compacted. Original speech stays in the chat and file paths remain available.
            int limit=ask?180:100;hasMore=body.Length>limit;
            if(hasMore){int length=limit-1;if(Char.IsHighSurrogate(body[length-1]))length--;body=body.Substring(0,length)+"…";}
            int width=350;int textHeight;
            using(var bitmap=new Bitmap(1,1))using(var g=Graphics.FromImage(bitmap))using(var format=new StringFormat()){
                g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                width=Math.Max(ask?270:190,Math.Min(350,(int)Math.Ceiling(Math.Max(g.MeasureString(caption,Font).Width,g.MeasureString(body,Font).Width))+56));
                textHeight=(int)Math.Ceiling(g.MeasureString(body,Font,width-56,format).Height)+8;
            }
            if(textHeight>240)hasMore=true;
            if(hasMore)footer="查看完整内容 ›";
            int height=64+(caption.Length>0?30:0)+(body.Length>0?Math.Min(240,textHeight):0)+(ask?40:0)+ExtraHeight+(footer.Length>0?28:0);
            ClientSize=new Size(width,Math.Max(100,height));hint.SetToolTip(this,hasMore?"点击查看完整内容":fullText);RenderBalloon();
        }
        internal void PlaceAtHead(Point head){var area=Screen.FromPoint(head).WorkingArea;tailUp=head.Y-Height-8<area.Top;Location=new Point(Math.Max(area.Left,Math.Min(head.X-Width/2,area.Right-Width)),Math.Max(area.Top,Math.Min(tailUp?head.Y+16:head.Y-Height-5,area.Bottom-Height)));tailX=Math.Max(60,Math.Min(Width-60,head.X-Left));RenderBalloon();}
        GraphicsPath Outline(){float w=ClientSize.Width,h=ClientSize.Height,top=tailUp?22:2,bottom=tailUp?h-3:h-23,c=Math.Min(35,(bottom-top)/2);float x=tailX<=0?w/2:tailX;var p=new GraphicsPath();
            p.StartFigure();p.AddBezier(3,top+c,3,top+6,18,top,40,top);
            if(tailUp){p.AddLine(40,top,x-14,top);p.AddBezier(x-14,top,x-7,top-4,x-3,7,x,2);p.AddBezier(x,2,x+3,12,x+9,top-3,x+16,top);p.AddLine(x+16,top,w-40,top);}else p.AddLine(40,top,w-40,top);
            p.AddBezier(w-40,top,w-18,top,w-3,top+6,w-3,top+c);p.AddLine(w-3,top+c,w-3,bottom-c);p.AddBezier(w-3,bottom-c,w-3,bottom-6,w-18,bottom,w-40,bottom);
            if(!tailUp){p.AddLine(w-40,bottom,x+16,bottom);p.AddBezier(x+16,bottom,x+9,bottom+4,x+3,h-8,x,h-3);p.AddBezier(x,h-3,x-3,h-10,x-7,bottom+4,x-14,bottom);p.AddLine(x-14,bottom,40,bottom);}else p.AddLine(w-40,bottom,40,bottom);
            p.AddBezier(40,bottom,18,bottom,3,bottom-6,3,bottom-c);p.AddLine(3,bottom-c,3,top+c);p.CloseFigure();return p;
        }
        void DrawText(Graphics g,string text,Font font,Color color,RectangleF rect){using(var b=new SolidBrush(color))using(var format=new StringFormat{Trimming=StringTrimming.EllipsisCharacter})g.DrawString(text,font,b,rect,format);}
        void Button(Graphics g,Rectangle r,string text,bool focus){using(var p=new GraphicsPath()){int d=18;p.AddArc(r.X,r.Y,d,d,180,90);p.AddArc(r.Right-d,r.Y,d,d,270,90);p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.X,r.Bottom-d,d,d,90,90);p.CloseFigure();using(var b=new SolidBrush(Color.FromArgb(220,255,233,165)))g.FillPath(b,p);using(var pen=new Pen(focus?Color.FromArgb(83,65,27):Color.FromArgb(175,135,113,67),focus?2:1))g.DrawPath(pen,p);}DrawText(g,text,Font,Color.FromArgb(255,57,45,22),new RectangleF(r.X+10,r.Y+6,r.Width-16,r.Height-8));}
        protected void RenderBalloon(){if(rendering||!IsHandleCreated||!Visible||ClientSize.Width<100)return;rendering=true;try{using(var canvas=new Bitmap(ClientSize.Width,ClientSize.Height,PixelFormat.Format32bppArgb))using(var g=Graphics.FromImage(canvas)){
            g.Clear(Color.Transparent);g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using(var p=Outline()){using(var b=new SolidBrush(Color.FromArgb(195,Paper)))g.FillPath(b,p);using(var pen=new Pen(Color.FromArgb(225,89,72,43),2))g.DrawPath(pen,p);}
            int y=tailUp?42:22,w=ClientSize.Width-56;
            if(caption.Length>0){using(var bold=new Font(Font,FontStyle.Bold))DrawText(g,caption,bold,Color.FromArgb(255,57,45,22),new RectangleF(28,y,w,30));y+=30;}
            int bottom=ClientSize.Height-(tailUp?20:40),reserve=(confirm?40:0)+ExtraHeight+(footer.Length>0?28:0);
            if(body.Length>0)DrawText(g,body,Font,Color.FromArgb(255,57,45,22),new RectangleF(28,y,w,Math.Max(18,bottom-y-reserve)));
            DrawExtra(new Rectangle(28,bottom-reserve,ClientSize.Width-56,ExtraHeight));
            yesRect=noRect=footerRect=Rectangle.Empty;
            if(confirm){yesRect=new Rectangle(28,bottom-34-(footer.Length>0?28:0),102,32);noRect=new Rectangle(142,bottom-34-(footer.Length>0?28:0),112,32);Button(g,yesRect,YesCaption,focusedYes);Button(g,noRect,NoCaption,!focusedYes);}
            if(footer.Length>0){footerRect=new Rectangle(28,bottom-22,w,22);using(var small=new Font(Font.FontFamily,9))DrawText(g,footer,small,Color.FromArgb(255,104,85,45),footerRect);}
            PetSurface.Draw(this,canvas);
        }}finally{rendering=false;}}
        void ShowFullContent(){
            var view=new Form{Text=caption.Length>0?caption:"奶蛙说的话",StartPosition=FormStartPosition.CenterScreen,Size=new Size(540,380),MinimumSize=new Size(360,240),TopMost=true,Font=Font,BackColor=Paper};
            var text=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,WordWrap=true,Dock=DockStyle.Fill,Text=fullText,BackColor=Paper,ForeColor=Color.FromArgb(57,45,22),BorderStyle=BorderStyle.None};
            view.Padding=new Padding(18);view.Controls.Add(text);view.Show();text.Select(0,0);
            Diagnostics.Write("pet.bubble.expand","characters="+fullText.Length+" confirmationUnchanged=true");
        }
        protected virtual int ExtraHeight{get{return 0;}}
        protected virtual void DrawExtra(Rectangle area){}
        protected virtual string YesCaption{get{return "是，吃掉";}}protected virtual string NoCaption{get{return "不是";}}protected virtual bool ConfirmYesFirst{get{return false;}}
        protected virtual void Accepted(){}protected virtual void Rejected(){}protected virtual void BodyClicked(){}
        protected override void OnMouseClick(MouseEventArgs e){base.OnMouseClick(e);if(e.Button==MouseButtons.Left&&hasMore&&(!confirm||(!yesRect.Contains(e.Location)&&!noRect.Contains(e.Location)))){ShowFullContent();return;}if(confirm){if(e.Button==MouseButtons.Right){MessageBox.Show(this,fullText,"完整路径与说明");return;}if(e.Button!=MouseButtons.Left)return;if(yesRect.Contains(e.Location)){confirm=false;RenderBalloon();Accepted();}else if(noRect.Contains(e.Location))Rejected();}else BodyClicked();}
        protected override void OnKeyDown(KeyEventArgs e){base.OnKeyDown(e);if(e.Control&&e.KeyCode==Keys.C){Clipboard.SetText(fullText);e.Handled=true;return;}if(confirm){if(e.KeyCode==Keys.Tab){focusedYes=!focusedYes;RenderBalloon();e.Handled=true;e.SuppressKeyPress=true;}else if(e.KeyCode==Keys.Escape){Rejected();e.Handled=true;}else if(e.KeyCode==Keys.Enter||e.KeyCode==Keys.Space){if(focusedYes){confirm=false;Accepted();}else Rejected();e.Handled=true;}}}
        protected override bool ProcessDialogKey(Keys key){if(confirm&&(key==Keys.Tab||key==(Keys.Shift|Keys.Tab))){focusedYes=!focusedYes;RenderBalloon();return true;}if(confirm&&(key==Keys.Enter||key==Keys.Escape)){if(key==Keys.Enter&&focusedYes){confirm=false;Accepted();}else Rejected();return true;}return base.ProcessDialogKey(key);}
        protected override void OnShown(EventArgs e){base.OnShown(e);RenderBalloon();}
        protected override void OnVisibleChanged(EventArgs e){base.OnVisibleChanged(e);if(Visible)RenderBalloon();}
        protected override void OnPaintBackground(PaintEventArgs e){}
        protected override void OnPaint(PaintEventArgs e){RenderBalloon();}
        protected override void Dispose(bool disposing){if(disposing)hint.Dispose();base.Dispose(disposing);}
    }
}
