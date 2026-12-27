using System;using System.Collections.Generic;using System.Linq;using System.Drawing;using System.Windows.Forms;
namespace Naiwa {
 sealed class ChatPart {public string Kind="answer",Text="";}
 sealed partial class ChatMessageCard {
  readonly List<ChatPart> parts=new List<ChatPart>();readonly List<PartView> partViews=new List<PartView>();bool updatingParts,layingParts;
  sealed class PartView {public ChatProcessButton Fold;public RichTextBox Text;public MarkdownView Markdown;public bool Expanded;}
  public bool HasParts{get{return parts.Count>0;}}
  public List<ChatPart> SavedParts(){return parts.Select(p=>new ChatPart{Kind=p.Kind,Text=p.Text}).ToList();}
  void ClearParts(){foreach(var v in partViews){if(v.Fold!=null){Controls.Remove(v.Fold);v.Fold.Dispose();}Controls.Remove(v.Text);v.Text.Dispose();if(v.Markdown!=null){Controls.Remove(v.Markdown);v.Markdown.Dispose();}}parts.Clear();partViews.Clear();}
  public void LoadParts(IEnumerable<ChatPart> saved){var rows=saved==null?new List<ChatPart>():saved.ToList();if(rows.Count==0)return;ClearParts();updatingParts=true;try{content="";reasoning="";foreach(var p in rows)AppendPart(p.Kind,p.Text);}finally{updatingParts=false;}Fit();}
  public void AppendPart(string kind,string text){if(String.IsNullOrEmpty(text))return;if(kind!="answer"&&kind!="process")throw new ArgumentException("Unknown chat part");
   if(parts.Count==0&&(!String.IsNullOrEmpty(content)||!String.IsNullOrEmpty(reasoning))){string old=content,proc=reasoning;content="";reasoning="";if(proc.Length>0)AppendPart("process",proc);if(old.Length>0)AppendPart("answer",old);}
   if(parts.Count==0||parts[parts.Count-1].Kind!=kind){parts.Add(new ChatPart{Kind=kind});var v=new PartView{Text=Reader(),Expanded=expanded};v.Text.ContextMenuStrip=Body.ContextMenuStrip;Controls.Add(v.Text);v.Text.LinkClicked+=(sender,e)=>{Uri u;if(Uri.TryCreate(e.LinkText,UriKind.Absolute,out u)&&(u.Scheme=="http"||u.Scheme=="https"))try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u.AbsoluteUri){UseShellExecute=true});}catch{}};
    if(kind=="process"){v.Text.ForeColor=Color.FromArgb(95,110,103);v.Fold=new ChatProcessButton{Text="处理过程",BackColor=BackColor};v.Fold.Click+=delegate{v.Expanded=!v.Expanded;Fit();};Controls.Add(v.Fold);}else{v.Markdown=new MarkdownView();v.Markdown.UseContextMenu(Body.ContextMenuStrip);v.Markdown.ContentSizeChanged+=delegate{Fit();};Controls.Add(v.Markdown);}partViews.Add(v);
   }
   var part=parts[parts.Count-1];part.Text+=text;var view=partViews[partViews.Count-1];view.Text.Text=part.Text.TrimEnd();if(kind=="answer"){content+=text;if(view.Markdown!=null&&ChatMarkdown.HasFormatting(part.Text))view.Markdown.SetMarkdown(part.Text);}else reasoning+=text;
   Body.Text=content.TrimEnd();Thought.Text=reasoning;Fit();Changed();
  }
  void FitParts(){if(parts.Count!=partViews.Count||layingParts||IsDisposed||Disposing||Body==null||actions==null||Width<50)return;layingParts=true;try{Body.Visible=Thought.Visible=Markdown.Visible=fold.Visible=false;int y=12,w=Math.Max(60,Width-28);
   for(int i=0;i<parts.Count;i++){var p=parts[i];var v=partViews[i];if(p.Kind=="process"){v.Fold.Visible=true;v.Fold.Expanded=v.Expanded;v.Fold.SetBounds(14,y,Math.Min(w,240),32);y+=38;v.Text.Visible=v.Expanded;if(v.Expanded){v.Text.SetBounds(14,y,w,HeightFor(v.Text,w));y+=v.Text.Height+10;}}
    else{bool rich=ChatMarkdown.HasFormatting(p.Text);if(rich){v.Markdown.Fit(w);rich=v.Markdown.Height<=12000;}v.Text.Visible=!rich;v.Markdown.Visible=rich;if(rich){v.Markdown.Location=new Point(14,y);v.Markdown.Fit(w);y+=v.Markdown.Height+8;}else{v.Text.SetBounds(14,y,w,HeightFor(v.Text,w));y+=v.Text.Height+8;}}
   }
   if(y>24000){foreach(var v in partViews){v.Text.Visible=false;if(v.Markdown!=null)v.Markdown.Visible=false;if(v.Fold!=null)v.Fold.Visible=false;}richBody=false;FitBody();return;}
   actions.Visible=ShowActions;actions.SetBounds(14,y,w,Math.Max(26,versionPicker.PreferredHeight));Height=y+(ShowActions?actions.Height:0)+12;
  }finally{layingParts=false;}}
 }
}
