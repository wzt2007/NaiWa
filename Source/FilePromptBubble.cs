using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
namespace Naiwa {
    sealed class BatchEatBubble:ComicBubbleForm {
        readonly Func<Point> head;readonly string[] paths;readonly TaskCompletionSource<bool> answer=new TaskCompletionSource<bool>();
        internal BatchEatBubble(Func<Point> position,string[] selected){head=position;paths=selected;}
        internal async Task<bool> Ask(Form owner,CancellationToken token){
            Content("这些都吃掉吗？",paths.Length+" 个项目，将逐项移入回收站。文件夹包含里面全部内容。\r\n"+String.Join("\r\n",paths),true,"");PlaceAtHead(head());Show(owner);RenderBalloon();Activate();
            Diagnostics.Write("pet.eat.batch","phase=awaiting_confirmation count="+paths.Length);
            using(token.Register(()=>{try{BeginInvoke(new Action(()=>answer.TrySetCanceled()));}catch(ObjectDisposedException){}catch(InvalidOperationException){}}))return await answer.Task;
        }
        protected override string YesCaption{get{return "是，都吃掉";}}
        protected override string NoCaption{get{return "不是";}}
        protected override void Accepted(){answer.TrySetResult(true);}
        protected override void Rejected(){answer.TrySetResult(false);}
        protected override void OnFormClosing(FormClosingEventArgs e){if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Rejected();}base.OnFormClosing(e);}
    }
    // Native edit surface is owned by the layered balloon: preserves IME and opaque text.
    sealed class FilePromptBubble:ComicBubbleForm {
        readonly Func<Point> head;readonly string[] paths;readonly FileSortRecord record;readonly bool undo;
        readonly TaskCompletionSource<string> answer=new TaskCompletionSource<string>();
        Form input;TextBox field;Rectangle inputArea;string title,body;bool finishing;
        internal FilePromptBubble(Func<Point> position,string[] selection){head=position;paths=selection;title="包裹叫什么名字？";body=selection.Length+" 件物品 · ZIP 放在原处，原文件保留。";
            input=new Form{FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,TopMost=true,BackColor=Paper,Padding=new Padding(6,3,6,3),AutoScaleMode=AutoScaleMode.None};
            field=new TextBox{BorderStyle=BorderStyle.None,Dock=DockStyle.Fill,Font=Font,BackColor=Paper,ForeColor=Color.FromArgb(57,45,22),MaxLength=100,Text="奶蛙的包裹 "+DateTime.Now.ToString("yyyyMMdd-HHmmss")};input.Controls.Add(field);
            field.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Accepted();}else if(e.KeyCode==Keys.Escape){e.SuppressKeyPress=true;Rejected();}};
            input.FormClosing+=delegate(object sender,FormClosingEventArgs e){if(!finishing&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Rejected();}};
        }
        internal FilePromptBubble(Func<Point> position,FileSortRecord plan,bool restore){head=position;record=plan;undo=restore;title=restore?"把它们放回去？":"这样收拾，好不好？";var entries=plan.Entries.Where(e=>!restore||e.State=="moved"||e.State=="moving"||e.State=="restoring").ToArray();
            body=(restore?(plan.RecoveryNotice.Length>0?plan.RecoveryNotice+"\r\n":"")+"按原记录放回，冲突项目会保留。":plan.Analysis+"\r\n保留原位的文件夹："+plan.KeptFolders.Count+" 个；复用分类目录："+plan.ReusedFolders.Count+" 个。")+"\r\n"+String.Join("\r\n",entries.GroupBy(e=>Path.GetDirectoryName(restore?e.Source:e.Target)).Select(g=>Path.GetFileName(g.Key)+" · "+g.Count()+" 件"))+"\r\n\r\n完整清单：\r\n"+String.Join("\r\n",entries.Select(e=>Path.GetFileName(e.Source)+" → "+(restore?e.Source:e.Target)));
        }
        protected override int ExtraHeight{get{return paths==null?0:48;}}
        protected override string YesCaption{get{return paths!=null?"打包带走":undo?"放回原处":"就这样整理";}}
        protected override string NoCaption{get{return "先不了";}}
        protected override void DrawExtra(Rectangle area){inputArea=area;PositionInput();}
        void PositionInput(){if(input==null||input.IsDisposed||inputArea.Width<1)return;input.Bounds=new Rectangle(Left+inputArea.X,Top+inputArea.Y+4,inputArea.Width,field.PreferredHeight+6);}
        internal async Task<string> Ask(Form owner,CancellationToken token){Content(title,body,true,"");PlaceAtHead(head());Show(owner);RenderBalloon();if(input!=null){PositionInput();input.Show(this);field.Focus();field.SelectAll();}else Activate();
            Diagnostics.Write("pet.file_prompt","phase=awaiting_choice kind="+(paths!=null?"pack_name":undo?"restore":"sort_plan")+" surface=comic_bubble");
            using(token.Register(()=>{try{BeginInvoke(new Action(()=>answer.TrySetCanceled()));}catch(ObjectDisposedException){}catch(InvalidOperationException){}}))return await answer.Task;
        }
        protected override void OnLocationChanged(EventArgs e){base.OnLocationChanged(e);PositionInput();}
        protected override void Accepted(){if(answer.Task.IsCompleted)return;if(paths!=null){try{string name=FileInteractionStore.ZipName(field.Text);if(FileInteractionStore.Exists(Path.Combine(Path.GetDirectoryName(paths[0]),name)))throw new IOException("这个包裹名已被使用，换一个吧。");answer.TrySetResult(name);}catch(Exception e){Content(title,e.Message,true,"");PlaceAtHead(head());field.Focus();return;}}else answer.TrySetResult("yes");}
        protected override void Rejected(){answer.TrySetResult(null);}
        protected override void OnFormClosing(FormClosingEventArgs e){if(!finishing&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Rejected();}base.OnFormClosing(e);}
        protected override void Dispose(bool disposing){finishing=true;if(disposing&&input!=null){input.Dispose();input=null;}base.Dispose(disposing);}
    }
}
