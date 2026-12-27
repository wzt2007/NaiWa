using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
namespace Naiwa {
    // RichEdit consumes wheel messages even when its own scrollbars are hidden.
    // Route to the enclosing conversation before native handling; preserve selection and focus.
    sealed class ChatTextBox:RichTextBox {
        internal bool BoundedContent;int textWheelRemainder;
        [System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
        protected override void WndProc(ref System.Windows.Forms.Message m){
            if(m.Msg==0x020A){
                int delta=(short)((m.WParam.ToInt64()>>16)&65535);
                if(BoundedContent&&TextLength>0){var first=GetPositionFromCharIndex(0);var last=GetPositionFromCharIndex(TextLength-1);if((delta>0&&first.Y<0)||(delta<0&&last.Y+Font.Height>ClientSize.Height)){textWheelRemainder+=delta;int steps=textWheelRemainder/120;textWheelRemainder%=120;int lines=SystemInformation.MouseWheelScrollLines;if(lines<0)lines=Math.Max(1,ClientSize.Height/Font.Height-1);SendMessage(Handle,0x00B6,IntPtr.Zero,new IntPtr(-steps*lines));m.Result=IntPtr.Zero;return;}}
                for(Control parent=Parent;parent!=null;parent=parent.Parent){
                    var view=parent as ConversationView;
                    if(view!=null&&!view.IsDisposed){m.Result=view.ReceiveTextWheel(m.WParam,m.LParam);return;}
                }
            }
            base.WndProc(ref m);
        }
    }
    sealed class ChatIconButton:Button {
        public readonly string Kind;bool hover;
        public ChatIconButton(string kind,string label){Kind=kind;Name=kind;AccessibleName=label;AccessibleRole=AccessibleRole.PushButton;Text="";Size=new Size(24,24);Margin=new Padding(0,0,6,0);FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Hand;BackColor=Color.White;SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint,true);}
        protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnPaint(PaintEventArgs e){var g=e.Graphics;g.Clear(BackColor);g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;if(hover&&Enabled)using(var b=new SolidBrush(Color.FromArgb(238,243,240)))g.FillEllipse(b,1,1,Width-2,Height-2);var drawingState=g.Save();g.ScaleTransform(0.75f,0.75f);using(var p=new Pen(Color.Black,1.85f)){if(Kind=="copy"){g.DrawLine(p,13,7,21,7);g.DrawArc(p,18,7,6,6,270,90);g.DrawLine(p,24,10,24,18);using(var path=new System.Drawing.Drawing2D.GraphicsPath()){path.AddArc(7,11,6,6,180,90);path.AddArc(15,11,6,6,270,90);path.AddArc(15,19,6,6,0,90);path.AddArc(7,19,6,6,90,90);path.CloseFigure();g.DrawPath(p,path);}}else{g.DrawArc(p,7,7,18,18,45,285);g.DrawLines(p,new[]{new Point(20,6),new Point(25,8),new Point(24,13)});}}g.Restore(drawingState);if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,new Rectangle(2,2,Width-4,Height-4));}
    }
    sealed class ChatProcessButton:Button {
        public bool Expanded;public ChatProcessButton(){Text="处理过程";FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Hand;TextAlign=ContentAlignment.MiddleLeft;Height=32;AccessibleName="展开或收起处理过程";}
        protected override void OnPaint(PaintEventArgs e){var g=e.Graphics;g.Clear(BackColor);g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;using(var p=new Pen(Color.FromArgb(67,124,225),1.4f)){g.DrawEllipse(p,3,9,16,8);g.DrawEllipse(p,7,5,8,16);}TextRenderer.DrawText(g,Text,Font,new Point(29,Math.Max(0,(Height-Font.Height)/2)),Color.FromArgb(95,110,103),TextFormatFlags.NoPrefix);int x=Math.Min(Width-16,33+TextRenderer.MeasureText(Text,Font).Width);using(var p=new Pen(Color.FromArgb(100,112,106),1.4f)){if(Expanded)g.DrawLines(p,new[]{new Point(x,13),new Point(x+4,17),new Point(x+8,13)});else g.DrawLines(p,new[]{new Point(x+2,11),new Point(x+6,15),new Point(x+2,19)});}if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,new Rectangle(1,1,Width-2,Height-2));}
    }
    // Keep presentation channels separate at their source. Never infer answer boundaries from text tags.
    sealed class ChatOutputRouter {
        readonly Action<string> legacy,process,final;
        public ChatOutputRouter(Action<string> legacy,Action<string> process,Action<string> final){this.legacy=legacy;this.process=process;this.final=final;}
        public void Process(string text){if(legacy!=null)legacy(text);if(process!=null)process(text);}
        public void Final(string text){if(legacy!=null)legacy(text);if(final!=null)final(text);}
    }
    sealed partial class ChatMessageCard:Panel {
        static readonly Font MessageFont=new Font("Microsoft YaHei UI",11);
        public readonly string Role; public Message ConversationMessage;
        public readonly RichTextBox Body,Thought;internal readonly MarkdownView Markdown;bool richBody;
        readonly ChatProcessButton fold;readonly ChatIconButton copy,retry; readonly FlowLayoutPanel actions;readonly ToolTip hints=new ToolTip{ShowAlways=true,InitialDelay=350,ReshowDelay=100};
        readonly System.Diagnostics.Stopwatch watch=System.Diagnostics.Stopwatch.StartNew();bool completed,replyInProgress;
        bool ShowActions{get{return Role=="user"||(Role=="assistant"&&!replyInProgress&&!String.IsNullOrWhiteSpace(content));}}
        public void BeginResponse(){Diagnostics.Write("chat.actions","phase=generating visible=false");replyInProgress=true;completed=false;watch.Restart();SetRetry(false);Fit();}
        bool expanded; string reasoning="",content="";
        public Action<ChatMessageCard> Retry;public Action DataChanged;public string MessageId=Guid.NewGuid().ToString("N");public List<Attachment> SavedAttachments=new List<Attachment>();public List<string> AnswerVersions=new List<string>(),AnswerProcesses=new List<string>();public List<List<ChatPart>> AnswerParts=new List<List<ChatPart>>();public int AnswerVersion;ComboBox versionPicker;bool choosingVersion;
        void Changed(){if(DataChanged!=null)DataChanged();}
        public void LoadVersions(IEnumerable<string> versions,int selected,IEnumerable<string> processes=null,IEnumerable<List<ChatPart>> versionParts=null){AnswerParts=versionParts==null?new List<List<ChatPart>>():versionParts.ToList();AnswerProcesses=processes==null?new List<string>():processes.ToList();AnswerVersions=versions==null?new List<string>():versions.ToList();AnswerVersion=Math.Max(0,Math.Min(selected,AnswerVersions.Count-1));UpdateVersions();}
        void UpdateVersions(){if(versionPicker==null)return;choosingVersion=true;try{versionPicker.Items.Clear();for(int i=0;i<AnswerVersions.Count;i++)versionPicker.Items.Add("回答 "+(i+1)+" / "+AnswerVersions.Count);versionPicker.Visible=AnswerVersions.Count>1;if(AnswerVersions.Count>0)versionPicker.SelectedIndex=AnswerVersion;}finally{choosingVersion=false;}}
        public void CommitAnswer(string text,string process=null){if(AnswerVersions.Count==0){AnswerVersions.Add(Content);AnswerProcesses.Add(reasoning);AnswerParts.Add(SavedParts());}while(AnswerProcesses.Count<AnswerVersions.Count)AnswerProcesses.Add("");while(AnswerParts.Count<AnswerVersions.Count)AnswerParts.Add(new List<ChatPart>());AnswerVersions.Add(text);AnswerProcesses.Add(process??reasoning);AnswerParts.Add(new List<ChatPart>{new ChatPart{Kind="process",Text=process??reasoning},new ChatPart{Kind="answer",Text=text}});AnswerVersion=AnswerVersions.Count-1;Content=text;if(ConversationMessage!=null)ConversationMessage.content=text;UpdateVersions();Changed();}
        public string Content {get{return content;}set{if(!updatingParts)ClearParts();content=value??"";Body.Text=content.TrimEnd('\r','\n',' ','\t');richBody=Role=="assistant"&&ChatMarkdown.HasFormatting(content);if(richBody&&Markdown!=null)Markdown.SetMarkdown(content);Fit();Changed();}}
        public ChatMessageCard(string role,string text){
            Role=role;BackColor=Color.White;DoubleBuffered=true;
            Padding=new Padding(14);Margin=new Padding(0,8,0,14);
            Body=Reader();if(role=="user")Body.BackColor=Color.FromArgb(231,243,237);Thought=Reader();Thought.ForeColor=Color.FromArgb(95,110,103);Thought.Visible=false;
            fold=new ChatProcessButton{Visible=false,BackColor=Color.White};fold.Click+=delegate{expanded=!expanded;Fit();Diagnostics.Write("chat.process_toggle","expanded="+expanded);};
            actions=new FlowLayoutPanel{Height=26,WrapContents=false,BackColor=BackColor};
            copy=new ChatIconButton("copy","复制");hints.SetToolTip(copy,"复制");copy.Click+=delegate{try{if(Content.Length>0)Clipboard.SetText(Content);Diagnostics.Write("chat.copy","role="+Role);}catch(Exception e){MessageBox.Show(FindForm(),e.Message,"复制失败");}};actions.Controls.Add(copy);
            retry=new ChatIconButton("retry","重新回答");hints.SetToolTip(retry,"重新回答");retry.Visible=role=="assistant";retry.Enabled=false;retry.Click+=delegate{if(Retry!=null)Retry(this);};actions.Controls.Add(retry);
            versionPicker=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=114,Height=24,Margin=Padding.Empty,Visible=false,AccessibleName="选择回答版本"};versionPicker.SelectedIndexChanged+=delegate{if(choosingVersion||versionPicker.SelectedIndex<0)return;AnswerVersion=versionPicker.SelectedIndex;Content=AnswerVersions[AnswerVersion];reasoning=AnswerVersion<AnswerProcesses.Count?AnswerProcesses[AnswerVersion]:"";Thought.Text=reasoning;if(AnswerVersion<AnswerParts.Count)LoadParts(AnswerParts[AnswerVersion]);Fit();if(ConversationMessage!=null)ConversationMessage.content=Content;Changed();};actions.Controls.Add(versionPicker);
            Markdown=new MarkdownView{Visible=false};Markdown.ContentSizeChanged+=delegate{Markdown.UseContextMenu(Body.ContextMenuStrip);Fit();};Controls.AddRange(new Control[]{fold,Thought,Body,Markdown,actions});Content=text;SizeChanged+=delegate{Fit();};
        }
        protected override void OnVisibleChanged(EventArgs e){base.OnVisibleChanged(e);Fit();}
        public string Hint(Control control){return hints.GetToolTip(control);}
        protected override void Dispose(bool disposing){if(disposing)hints.Dispose();base.Dispose(disposing);}
        RichTextBox Reader(){return new ChatTextBox{ReadOnly=true,BorderStyle=BorderStyle.None,BackColor=BackColor,Font=MessageFont,DetectUrls=true,ScrollBars=RichTextBoxScrollBars.Vertical,WordWrap=true,TabStop=true};}
        public void SetRetry(bool enabled){retry.Enabled=enabled&&!replyInProgress&&Retry!=null;versionPicker.Enabled=enabled&&!replyInProgress;}
        public void AddReasoning(string text){if(String.IsNullOrEmpty(text))return;if(HasParts){AppendPart("process",text);return;}reasoning+=text;Thought.Text=reasoning;Fit();Changed();}
        public void CompleteProcess(){if(replyInProgress)Diagnostics.Write("chat.actions","phase=terminal bodyPresent="+!String.IsNullOrWhiteSpace(content));foreach(var v in partViews)if(v.Markdown!=null)v.Markdown.Flush();if(Markdown!=null)Markdown.Flush();if(richBody)Diagnostics.Write("chat.markdown","native=true characters="+content.Length+" codeCopy=true");completed=true;replyInProgress=false;watch.Stop();Fit();}
        public void ExpandReasoning(bool value){expanded=value;foreach(var view in partViews)view.Expanded=value;Fit();}
        public void ResetReasoning(){ClearParts();reasoning="";Thought.Clear();expanded=false;completed=false;watch.Restart();Fit();}
        public string Reasoning {get{return reasoning;}}
        static int HeightFor(RichTextBox box,int width){return ChatMarkdown.HeightFor(box,width);}


        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);if(Role!="user"||Body==null)return;var r=new Rectangle(0,0,Math.Max(24,Width-1),Body.Bottom+12);using(var path=new System.Drawing.Drawing2D.GraphicsPath()){int d=22;path.AddArc(r.Left,r.Top,d,d,180,90);path.AddArc(r.Right-d,r.Top,d,d,270,90);path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.Left,r.Bottom-d,d,d,90,90);path.CloseFigure();e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;using(var brush=new SolidBrush(Body.BackColor))e.Graphics.FillPath(brush,path);}}
        public void Fit(){if(parts.Count>0){FitParts();return;}FitBody();}
        void FitBody(){if(IsDisposed||Disposing||Body==null||actions==null||Width<50)return;int w=Math.Max(60,Width-28),y=Role=="user"?8:12;bool hasProcess=reasoning.Length>0,showProcess=expanded&&hasProcess,hasBody=Content.Length>0;bool displayRich=richBody;if(displayRich){Markdown.Fit(w);displayRich=Markdown.Height<=12000;}fold.Visible=hasProcess;Thought.Visible=showProcess;fold.Expanded=expanded;fold.Text=completed?"已处理（用时 "+Math.Max(1,(int)watch.Elapsed.TotalSeconds)+" 秒）":"正在思考与处理";fold.Invalidate();
            if(hasProcess){fold.SetBounds(14,y,Math.Min(w,TextRenderer.MeasureText(fold.Text,fold.Font).Width+58),32);y+=38;if(showProcess){Thought.SetBounds(14,y,w,HeightFor(Thought,w));y+=Thought.Height+12;}}
            Body.Visible=hasBody&&!displayRich;Markdown.Visible=hasBody&&displayRich;if(displayRich){Markdown.Location=new Point(14,y);Markdown.Fit(w);if(hasBody)y+=Markdown.Height+4;}else{Body.SetBounds(14,y,w,HeightFor(Body,w));if(hasBody)y+=Body.Height+(Role=="user"?16:4);}actions.Visible=ShowActions;int actionHeight=Math.Max(26,versionPicker!=null&&versionPicker.Visible?versionPicker.PreferredHeight:26);actions.SetBounds(14,y,w,actionHeight);int h=y+(ShowActions?actionHeight+12:12);if(Height!=h)Height=h;Invalidate();
        }
    }
    sealed class ConversationView:Panel {
        readonly Panel surface=new Panel();readonly List<ChatMessageCard> cards=new List<ChatMessageCard>();readonly List<int> cardOffsets=new List<int>();readonly VScrollBar scroll=new VScrollBar();ChatMessageCard active;bool arranging;int scrollOffset,contentHeight,wheelRemainder;
        public new Point AutoScrollPosition{get{return new Point(0,-scrollOffset);}set{SetScroll(value.Y);}}
        void SetScroll(int value){if(IsDisposed||Disposing||scroll.IsDisposed)return;int limit=Math.Min(Math.Max(0,contentHeight-Math.Max(1,ClientSize.Height)),Math.Max(0,scroll.Maximum-scroll.LargeChange+1));scrollOffset=Math.Max(0,Math.Min(value,limit));if(scroll.Value!=scrollOffset)scroll.Value=scrollOffset;PositionCards();}
        void PositionCards(){if(arranging||IsDisposed)return;arranging=true;try{for(int i=0;i<cards.Count&&i<cardOffsets.Count;i++){var c=cards[i];int top=cardOffsets[i]-scrollOffset;bool visible=top<ClientSize.Height&&top+c.Height>0;c.Visible=visible;c.Top=visible?top:0;}}finally{arranging=false;}}
        protected override void WndProc(ref System.Windows.Forms.Message m){if(m.Msg==0x020A){int delta=(short)((m.WParam.ToInt64()>>16)&65535);wheelRemainder+=delta;int steps=wheelRemainder/120;wheelRemainder%=120;int lines=SystemInformation.MouseWheelScrollLines;SetScroll(scrollOffset-steps*(lines<0?Math.Max(1,ClientSize.Height-40):lines*26));m.Result=IntPtr.Zero;return;}base.WndProc(ref m);}
        public event Action DataChanged;public Action<ChatMessageCard> BranchRequested;public IEnumerable<ChatMessageCard> Cards{get{return cards.ToArray();}}
        void Changed(){if(DataChanged!=null)DataChanged();}
        public ConversationView(){Diagnostics.Write("chat.layout","compactMessageFooter=true darkIcons=true preserveRawText=true balancedUserBubble=true fixedGreeting=false viewportRelativeLayout=true oversizedTextScrollable=true");AutoScroll=false;BackColor=Color.White;surface.BackColor=BackColor;Controls.Add(surface);Controls.Add(scroll);scroll.ValueChanged+=delegate{if(!arranging){scrollOffset=scroll.Value;PositionCards();}};SizeChanged+=delegate{Arrange(false);};}
        protected override void OnLayout(LayoutEventArgs e){Arrange(false);base.OnLayout(e);}
        public override string Text {get{return cards==null?"":String.Join("\n",cards.Select(x=>x.Content));}set{Clear();if(!String.IsNullOrEmpty(value))AddMessage("assistant",value);}}
        bool textWheelLogged;
        internal IntPtr ReceiveTextWheel(IntPtr keysAndDelta,IntPtr screenPosition){
            if(!textWheelLogged){textWheelLogged=true;Diagnostics.Write("chat.wheel_route","target=conversation native=true");}
            var wheel=System.Windows.Forms.Message.Create(Handle,0x020A,keysAndDelta,screenPosition);
            WndProc(ref wheel);return wheel.Result;
        }
        public int TextLength{get{return Text.Length;}}
        public ChatMessageCard AddMessage(string role,string text){var card=new ChatMessageCard(role,text);cards.Add(card);card.DataChanged=Changed;var menu=new ContextMenuStrip();menu.Items.Add("从这里开始新分支",null,(s,e)=>{if(BranchRequested!=null)BranchRequested(card);});card.Body.ContextMenuStrip=menu;card.Markdown.UseContextMenu(menu);card.Disposed+=delegate{menu.Dispose();};surface.Controls.Add(card);card.SizeChanged+=delegate{Arrange(false);};card.Body.LinkClicked+=OpenLink;card.Thought.LinkClicked+=OpenLink;active=card;Arrange(true);OnTextChanged(EventArgs.Empty);Changed();return card;}
        static void OpenLink(object sender,LinkClickedEventArgs e){Uri u;if(Uri.TryCreate(e.LinkText,UriKind.Absolute,out u)&&(u.Scheme=="https"||u.Scheme=="http"))try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u.AbsoluteUri){UseShellExecute=true});}catch(Exception ex){MessageBox.Show(ex.Message,"打开链接失败");}}
        public void AppendText(string text){if(active==null)AddMessage("assistant",text);else{bool follow=AutoScrollPosition.Y==0||-AutoScrollPosition.Y+ClientSize.Height>=contentHeight-60;if(active.HasParts)active.AppendPart("answer",text);else active.Content+=text;Arrange(follow);OnTextChanged(EventArgs.Empty);}}
        public void Reasoning(string text){if(active!=null){active.AddReasoning(text);Arrange(false);}}
        public void Clear(){if(cards==null)return;foreach(var card in cards.ToArray()){surface.Controls.Remove(card);card.Dispose();}cards.Clear();cardOffsets.Clear();active=null;contentHeight=0;SetScroll(0);OnTextChanged(EventArgs.Empty);Changed();}
        public ChatMessageCard LatestCompleted {get{return cards.LastOrDefault(c=>c.Role=="assistant"&&c.ConversationMessage!=null);}}
        public void EnableRetries(bool enabled){foreach(var c in cards)c.SetRetry(enabled);}
        public void Arrange(bool bottom){if(arranging||IsDisposed||Disposing||surface==null||cards==null)return;bool follow=bottom||(contentHeight>ClientSize.Height&&scrollOffset>=contentHeight-ClientSize.Height-8);arranging=true;try{int w=Math.Max(120,ClientSize.Width-SystemInformation.VerticalScrollBarWidth-8),y=8;surface.SetBounds(0,0,w,Math.Max(1,ClientSize.Height));scroll.SetBounds(Math.Max(0,ClientSize.Width-SystemInformation.VerticalScrollBarWidth),0,SystemInformation.VerticalScrollBarWidth,Math.Max(1,ClientSize.Height));cardOffsets.Clear();foreach(var c in cards){int cw=c.Role=="user"?Math.Min(Math.Max(100,(int)(w*.76)),Math.Max(140,TextRenderer.MeasureText(c.Content,c.Body.Font).Width+44)):w-12;c.SetBounds(c.Role=="user"?w-cw-4:4,0,cw,c.Height);c.Fit();cardOffsets.Add(y);y=checked(y+c.Height+16);}contentHeight=y;scroll.LargeChange=Math.Max(1,ClientSize.Height);scroll.SmallChange=26;scroll.Maximum=Math.Max(scroll.LargeChange-1,y-1);scroll.Enabled=y>ClientSize.Height;scroll.Visible=y>ClientSize.Height;scrollOffset=Math.Max(0,Math.Min(follow?Math.Max(0,y-Math.Max(1,ClientSize.Height)):scrollOffset,Math.Max(0,y-Math.Max(1,ClientSize.Height))));scroll.Value=scrollOffset;}finally{arranging=false;}PositionCards();}

    }
    static class VisibleReasoning {
        public static string FromMessage(Dictionary<string,object> message){return WebJson.S(message,"reasoning_content");}
        public static string FromNative(string provider,Dictionary<string,object> root){
            var result=new System.Text.StringBuilder();object raw;
            if(provider=="anthropic"){
                if(root.TryGetValue("delta",out raw)){var d=raw as Dictionary<string,object>;if(d!=null&&WebJson.S(d,"type")=="thinking_delta")result.Append(WebJson.S(d,"thinking"));}
                if(root.TryGetValue("content",out raw)&&raw is System.Collections.IEnumerable)foreach(var item in (System.Collections.IEnumerable)raw){var d=item as Dictionary<string,object>;if(d!=null&&WebJson.S(d,"type")=="thinking")result.Append(WebJson.S(d,"thinking"));}
            }else if(provider=="gemini"){
                if(root.TryGetValue("candidates",out raw)&&raw is System.Collections.IEnumerable)foreach(var item in (System.Collections.IEnumerable)raw){var c=item as Dictionary<string,object>;object body;if(c==null||!c.TryGetValue("content",out body))continue;var d=body as Dictionary<string,object>;object parts;if(d==null||!d.TryGetValue("parts",out parts)||!(parts is System.Collections.IEnumerable))continue;foreach(var part in (System.Collections.IEnumerable)parts){var p=part as Dictionary<string,object>;object thought;if(p!=null&&p.TryGetValue("thought",out thought)&&Object.Equals(thought,true))result.Append(WebJson.S(p,"text"));}break;}
            }else if(root.TryGetValue("choices",out raw)&&raw is System.Collections.IEnumerable)foreach(var item in (System.Collections.IEnumerable)raw){var c=item as Dictionary<string,object>;object m;if(c!=null&&(c.TryGetValue("delta",out m)||c.TryGetValue("message",out m))){var d=m as Dictionary<string,object>;if(d!=null)result.Append(FromMessage(d));}break;}
            return result.ToString();
        }
    }
    partial class ChatForm {
        async void Regenerate(ChatMessageCard card,List<Message> original){
            if(Busy)return;Busy=true;card.BeginResponse();OnlineControls();transcript.EnableRetries(false);input.Enabled=send.Enabled=settings.Enabled=character.Enabled=computer.Enabled=useMemory.Enabled=memorySettings.Enabled=false;stop.Enabled=true;cancellation=new System.Threading.CancellationTokenSource();status.Text="重新回答中（只生成文字）…";bool resume=explorer.Active&&!explorer.Paused;
            IDisposable generationSlot=null;SetChatState("排队中");var answer=new System.Text.StringBuilder();var thoughts=new System.Text.StringBuilder();string old=card.Content;
            try{generationSlot=await ChatExecutionCoordinator.Generation(cancellation.Token);SetChatState("回答中");await explorer.Pause();var config=Config.Copy();config.ExpressionContext=NaturalExpression.Context()+ContextWeave.Mood((chatOwner??this).PetStatus);config.ContextNotice=s=>thoughts.Append(s);config.Prompt+=ChatMarkdown.PromptHint;config.Prompt+="\n本轮只重新生成文字回答，不执行工具或电脑操作。之前的回答仅作参考，不把它当成新的执行回执；不声称重新执行任何操作。";var history=original.Select(m=>new Message(m.role,m.content)).ToList();if(useMemory.Checked&&memory!=null)history=await memory.Prepare(config,history,MemoryBudget.Plain(history.LastOrDefault(m=>m.role=="user")==null?"":history.Last(m=>m.role=="user").content),cancellation.Token);history.Add(new Message("assistant",old));history.Add(new Message("user","请重新回答本轮原问题，只生成文字，不重复执行电脑操作。"));Diagnostics.Write("chat.regenerate","tools=false");await API.Run(config,history,x=>{answer.Append(x);status.Text="正在生成新回答，原回答保留至成功";},cancellation.Token,x=>thoughts.Append(x),ChatClientFactory==null?null:ChatClientFactory());
                if(IsDisposed||card.IsDisposed)return;string cleanAnswer=AnswerDelivery.Separate(answer.ToString(),x=>thoughts.Append(x));answer.Clear();answer.Append(cleanAnswer);card.CommitAnswer(answer.ToString(),thoughts.ToString());if(card.ConversationMessage!=null&&messages.Contains(card.ConversationMessage))card.ConversationMessage.content=answer.ToString();card.ResetReasoning();card.AddReasoning(thoughts.ToString());card.LoadParts(card.AnswerParts[card.AnswerVersion]);card.CompleteProcess();status.Text="重新回答完成";Preview=answer.ToString();Notify();
                // Update the active in-memory branch only; durable original records and memories remain intact.
            }catch(Exception e){if(IsDisposed)return;status.Text=cancellation.IsCancellationRequested?"已停止重答，原回答保留":"重答失败，原回答保留";Diagnostics.Error("chat.regenerate",e);MessageBox.Show(this,Diagnostics.Describe(e),status.Text);}
            finally{if(!card.IsDisposed)card.CompleteProcess();if(generationSlot!=null)generationSlot.Dispose();SetChatState("空闲");Busy=false;cancellation.Dispose();cancellation=null;if(!IsDisposed){input.Enabled=send.Enabled=settings.Enabled=character.Enabled=computer.Enabled=useMemory.Enabled=memorySettings.Enabled=true;stop.Enabled=false;transcript.EnableRetries(true);OnlineControls();transcript.Arrange(false);if(resume&&explorer.Active&&explorer.Paused)explorer.Resume();Notify();}}
        }
    }
}
