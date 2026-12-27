using System;using System.Collections.Generic;using System.Drawing;using System.IO;using System.Linq;using System.Text;using System.Threading;using System.Threading.Tasks;using System.Windows.Forms;
namespace Naiwa {
 sealed class ChatConversationList:ListBox {}
 sealed class ChatSearchBox:TextBox {
  [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,string text);
  protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);SendMessage(Handle,0x1501,new IntPtr(1),"搜索聊天标题");}
 }
 partial class ChatForm {
  internal Func<System.Net.Http.HttpClient> ChatClientFactory;
  readonly ChatForm chatOwner;ChatForm selectedChat;ChatRecord chatRecord;ChatRepository chatRepository;
  readonly Dictionary<string,ChatForm> chatEngines=new Dictionary<string,ChatForm>();
  Panel chatEngineHost;ListBox chatList;TextBox chatSearch;ComboBox chatFilter,approvalMode;CheckBox mcpEnabled;
  bool loadingChat,chatDirty,listRefreshing,chatShutdown,hadBackground;DateTime chatChangedAt;
  readonly System.Windows.Forms.Timer chatSaveTimer=new System.Windows.Forms.Timer{Interval=650};
  internal ChatForm ActiveChat{get{return chatOwner==null&&selectedChat!=null?selectedChat:this;}}
  bool HasBackground{get{return chatRecord!=null&&(CommandSessions.ActiveScope("chat:"+chatRecord.Id)||TaskWatches.Active("chat:"+chatRecord.Id));}}
  internal bool AnyChatBusy{get{return Busy||HasBackground||(chatOwner==null&&chatEngines.Values.Any(x=>x.Busy||x.HasBackground));}}
  public bool DisplayBusy{get{return ActiveChat.Busy;}}public string DisplayPreview{get{return ActiveChat.Preview;}}
  internal ChatRecord Conversation{get{return chatRecord;}}
  bool DeliverWatch(TaskWatch watch){
   string id=watch.Scope.StartsWith("chat:")?watch.Scope.Substring(5):"";if(id.Length!=32)return true;
   if(chatRepository==null)return false;ChatForm engine;chatEngines.TryGetValue(id,out engine);if(engine!=null&&engine.Busy)return false;
   if(chatRepository.IsPurged(id))return true;string text="【任务通知 · "+watch.Title+"】\n"+watch.Result;
   if(engine!=null){if(engine.chatRecord.Deleted.HasValue)return true;if(engine.transcript.Cards.Any(c=>c.MessageId==watch.Id)){engine.FlushChat();return !engine.chatDirty;}
    var card=engine.transcript.AddMessage("assistant",text);if(!String.IsNullOrEmpty(watch.Output))card.AppendPart("process","工作输出（原始资料）：\n"+watch.Output);card.MessageId=watch.Id;var message=new Message("assistant",text);card.ConversationMessage=message;card.CompleteProcess();engine.messages.Add(message);engine.chatRecord.Unread=ActiveChat!=engine||!Visible;engine.MarkChatDirty();engine.FlushChat();if(engine.chatDirty)return false;engine.Preview=text;engine.Notify();
   }else{ChatRecord record;try{record=chatRepository.Load(id);}catch(FileNotFoundException){return true;}catch(DirectoryNotFoundException){return true;}if(record.Deleted.HasValue)return true;if(record.Messages.Any(m=>m.Id==watch.Id))return true;record.Messages.Add(new ChatSavedMessage{Id=watch.Id,Role="assistant",Text=text,Process=watch.Output});record.Unread=true;record.State="收到任务通知";chatRepository.Save(record);}
   RefreshChatList();if(ProactiveSpoken!=null)ProactiveSpoken("任务「"+MemoryBudget.Clip(watch.Title,30)+"」有结果了，完整内容已发回原聊天。");return true;
  }
  void SyncGlobalConfig(){var host=chatOwner??this;var updated=Config;host.Config=updated.Copy();foreach(var engine in host.chatEngines.Values){engine.Config=updated.Copy();engine.workspace.UpdateModel(updated.Model);}}
  void DisableSharedMemories(){var host=chatOwner??this;foreach(var engine in host.chatEngines.Values){engine.useMemory.Checked=false;engine.memory=null;engine.Preview="长期记忆清除中，聊天记录保留。";engine.Notify();}MemoryStore.ReloadChatStores();}
  void ReloadSharedMemories(){MemoryStore.ReloadChatStores();var host=chatOwner??this;foreach(var engine in host.chatEngines.Values)if(engine.memory!=null)engine.memory.Store=MemoryStore.ForChat(engine.Config.Memory);}
  MemorySession CreateChatMemory(){if(chatRecord!=null&&chatRecord.Temporary)throw new InvalidOperationException("临时聊天不读取或写入长期记忆。");return chatRecord==null?new MemorySession(Config.Memory):new MemorySession(Config.Memory,Path.Combine(PetData.Root,"Chats",chatRecord.Id));}
  public void StopCurrent(){ActiveChat.StopOwn();}
  void StopOwn(){if(chatRecord!=null)try{TaskWatches.StopScope("chat:"+chatRecord.Id);}catch(Exception e){Diagnostics.Error("watch.stop",e);}if(chatRecord!=null)CommandSessions.CancelScope("chat:"+chatRecord.Id);if(cancellation!=null){SetChatState("停止中");cancellation.Cancel();}if(approvalConnect!=null)approvalConnect.Cancel();}
  void MarkChatDirty(){if(loadingChat||chatRecord==null||chatShutdown)return;chatDirty=true;chatChangedAt=DateTime.UtcNow;}
  void SetChatState(string state){if(IsDisposed||chatShutdown)return;if(InvokeRequired){BeginInvoke((Action)(()=>SetChatState(state)));return;}if(chatRecord!=null){chatRecord.State=state;if((chatOwner??this).ActiveChat!=this)chatRecord.Unread=true;}MarkChatDirty();(chatOwner??this).RefreshChatList();}
  void ChildChanged(ChatForm child){if(Changed!=null)Changed();}
  bool checkingChatServices;
  async Task TickChatServices(){if(checkingChatServices||chatShutdown||chatEngines.Values.Any(x=>x.OwnedForms.Any(f=>f.Visible)))return;checkingChatServices=true;try{
   var engines=chatEngines.Values.Where(x=>!x.IsDisposed&&x.memory!=null&&!x.chatRecord.Temporary&&!x.chatRecord.Deleted.HasValue).ToArray();
   foreach(var store in engines.Select(x=>x.memory.Store).Distinct()){MemoryEdits.Expire(store);DailyTasks.Check(store);}
   foreach(var engine in engines.Where(x=>!x.Busy&&!x.OwnedForms.Any(f=>f.Visible))){var due=DailyTasks.Due(engine.memory.Store);if(due!=null){using(new ChatRunScope("daily:"+due.Id,"每日任务 · "+due.Title,false,engine.SetChatState))await engine.RunDaily(due);return;}}
   var pending=engines.FirstOrDefault(x=>!x.Busy&&!x.explorer.Active&&x.memory.HasPending&&DateTime.UtcNow-x.lastMemoryActivity>TimeSpan.FromMinutes(2));if(pending!=null)await pending.MaintainMemory();
  }catch(Exception e){Diagnostics.Error("chat.services",e);}finally{checkingChatServices=false;}}
  void FlushChat(){if(chatShutdown||IsDisposed||chatRecord==null||loadingChat||!chatDirty)return;try{
   chatRecord.Draft=input.Text;chatRecord.Options=new ChatOptions{Memory=useMemory.Checked,Web=webSearch.Checked,PowerShell=computer.Checked,Mcp=mcpEnabled.Checked,AllApproved=ApproveAllOperations};chatRecord.DraftAttachments=attachments.ToList();
   chatRecord.Messages=transcript.Cards.Select(c=>new ChatSavedMessage{Id=c.MessageId,Role=c.Role,Text=c.Content,Process=c.Reasoning,Parts=c.SavedParts(),VersionParts=c.AnswerParts,Versions=c.AnswerVersions.ToList(),VersionProcesses=c.AnswerProcesses.ToList(),SelectedVersion=c.AnswerVersion,Attachments=c.SavedAttachments.ToList()}).ToList();
   if(!chatRecord.Named&&!chatRecord.Temporary){var first=chatRecord.Messages.FirstOrDefault(x=>x.Role=="user");if(first!=null){string line=(first.Text??"").Replace("\r"," ").Replace("\n"," ").Trim();chatRecord.Title=MemoryBudget.Clip(line,84);}}
   if(chatRecord.Placeholder&&(chatRecord.Messages.Count>0||!String.IsNullOrWhiteSpace(chatRecord.Draft)||chatRecord.DraftAttachments.Count>0)){chatRecord.Placeholder=false;Diagnostics.Write("chat.placeholder.promoted","id="+chatRecord.Id);}
   workspace.UpdateConversation(chatRecord.Title);(chatOwner??this).chatRepository.Save(chatRecord);if(!chatRecord.Temporary)foreach(var card in transcript.Cards)foreach(var attachment in card.SavedAttachments)if(!String.IsNullOrEmpty(attachment.StorageId))attachment.Data="";chatDirty=false;(chatOwner??this).RefreshChatList();
  }catch(Exception e){status.Text="聊天保存未完成，内容仍在窗口中："+e.Message;Diagnostics.Write("chat.save.failed","type="+e.GetType().Name);}}
  void FlushChatTree(){FlushChat();if(chatOwner==null)foreach(var engine in chatEngines.Values.Where(x=>x!=this))engine.FlushChat();}
  internal bool PrepareChatExit(){FlushChatTree();var host=chatOwner??this;return !host.chatEngines.Values.Any(x=>x.chatDirty&&x.chatRecord!=null&&!x.chatRecord.Temporary);}
  void ShutdownChatChildren(){if(chatShutdown)return;if(chatRecord!=null)CommandSessions.CancelScope("chat:"+chatRecord.Id);if(cancellation!=null)cancellation.Cancel();FlushChatTree();chatShutdown=true;chatSaveTimer.Stop();chatSaveTimer.Dispose();if(chatOwner==null)foreach(var engine in chatEngines.Values.Where(x=>x!=this).ToArray()){engine.Shutdown();engine.Dispose();}}
  void InitializeChatWorkspace(){
   transcript.DataChanged+=MarkChatDirty;input.TextChanged+=delegate{MarkChatDirty();};foreach(var box in new[]{useMemory,webSearch,computer,mcpEnabled})box.CheckedChanged+=delegate{MarkChatDirty();};approvalMode.SelectedIndexChanged+=delegate{MarkChatDirty();};
   chatSaveTimer.Tick+=async delegate{if(chatOwner==null){await TaskWatches.Tick(DeliverWatch);if(TaskWatches.LoadNotice.Length>0)status.Text=TaskWatches.LoadNotice;}bool background=HasBackground;if(background!=hadBackground){hadBackground=background;if(!Busy)SetChatState(background?"后台任务或监控运行中":"后台任务或监控已结束");}stop.Enabled=Busy||background;if(chatDirty)FlushChat();};chatSaveTimer.Start();
   workspace.HideSidebar();
   if(chatOwner!=null){MinimumSize=Size.Empty;FormBorderStyle=FormBorderStyle.None;TopLevel=false;Dock=DockStyle.Fill;return;}
   chatRepository=new ChatRepository(Path.Combine(PetData.Root,"Chats"));
   var shell=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty,BackColor=ModernUi.Canvas};shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,236));shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
   var side=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=6,Padding=new Padding(12,18,12,12),BackColor=Color.White,Margin=Padding.Empty};side.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
   side.RowStyles.Add(new RowStyle(SizeType.Absolute,46));side.RowStyles.Add(new RowStyle(SizeType.Absolute,42));side.RowStyles.Add(new RowStyle(SizeType.Absolute,38));side.RowStyles.Add(new RowStyle(SizeType.Absolute,38));side.RowStyles.Add(new RowStyle(SizeType.Percent,100));side.RowStyles.Add(new RowStyle(SizeType.Absolute,132));
   side.Controls.Add(new Label{Text="奶蛙",Font=new Font("Microsoft YaHei UI",20,FontStyle.Bold),ForeColor=ModernUi.Accent,Dock=DockStyle.Fill},0,0);
   var create=new Button{Text="＋ 新聊天",Dock=DockStyle.Fill};create.Click+=delegate{CreateConversation(false);};var createMenu=new ContextMenuStrip();createMenu.Items.Add("新建临时聊天",null,(s,e)=>CreateConversation(true));create.ContextMenuStrip=createMenu;var tip=new ToolTip();tip.SetToolTip(create,"新建聊天；右键可新建临时聊天");Disposed+=delegate{tip.Dispose();createMenu.Dispose();};var creation=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty};creation.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));creation.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,36));creation.Controls.Add(create,0,0);var moreCreate=new Button{Text="▾",Dock=DockStyle.Fill,Padding=Padding.Empty};moreCreate.Click+=delegate{createMenu.Show(moreCreate,new Point(0,moreCreate.Height));};creation.Controls.Add(moreCreate,1,0);side.Controls.Add(creation,0,1);
   chatSearch=new ChatSearchBox{Dock=DockStyle.Fill,AccessibleName="搜索聊天标题"};side.Controls.Add(chatSearch,0,2);chatSearch.TextChanged+=delegate{RefreshChatList();};
   chatFilter=new ComboBox{Dock=DockStyle.Fill,DropDownStyle=ComboBoxStyle.DropDownList};chatFilter.Items.AddRange(new object[]{"最近聊天","运行中的聊天","已归档","已删除"});chatFilter.SelectedIndex=0;side.Controls.Add(chatFilter,0,3);chatFilter.SelectedIndexChanged+=delegate{RefreshChatList();};
   chatList=new ChatConversationList{Dock=DockStyle.Fill,IntegralHeight=false,BorderStyle=BorderStyle.None,DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=56,BackColor=Color.White};side.Controls.Add(chatList,0,4);
   chatList.DrawItem+=delegate(object sender,DrawItemEventArgs e){if(e.Index<0)return;var item=(ChatHeader)chatList.Items[e.Index];bool selected=(e.State&DrawItemState.Selected)!=0;using(var b=new SolidBrush(selected?Color.FromArgb(231,243,237):Color.White))e.Graphics.FillRectangle(b,e.Bounds);var title=new Rectangle(e.Bounds.X+8,e.Bounds.Y+7,e.Bounds.Width-16,23);TextRenderer.DrawText(e.Graphics,(item.Pinned?"★ ":"")+(item.Unread?"● ":"")+item.Title,Font,title,ModernUi.Ink,TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);title.Y+=25;title.Height=18;TextRenderer.DrawText(e.Graphics,item.State,Font,title,ModernUi.Muted,TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);};
   chatList.SelectedIndexChanged+=delegate{if(!listRefreshing&&chatList.SelectedItem!=null)OpenConversation(((ChatHeader)chatList.SelectedItem).Id);};
   chatList.MouseDown+=delegate(object s,MouseEventArgs e){if(e.Button==MouseButtons.Right){int at=chatList.IndexFromPoint(e.Location);if(at>=0)chatList.SelectedIndex=at;}};
   var menu=new ContextMenuStrip();menu.Items.Add("重命名",null,(s,e)=>RenameConversation());menu.Items.Add("置顶 / 取消置顶",null,(s,e)=>ChangeConversation(r=>r.Pinned=!r.Pinned));menu.Items.Add("归档 / 取消归档",null,(s,e)=>ChangeConversation(r=>r.Archived=!r.Archived));menu.Items.Add("导出聊天…",null,(s,e)=>ExportConversation());menu.Items.Add("停止这段聊天",null,(s,e)=>ActiveChat.StopOwn());menu.Items.Add("删除 / 恢复聊天",null,async(s,e)=>await DeleteConversation());var purgeItem=menu.Items.Add("彻底删除…",null,(s,e)=>{var h=chatList.SelectedItem as ChatHeader;if(h!=null)PurgeConversation(h.Id);});menu.Items.Add("从备份恢复…",null,(s,e)=>RecoverConversation());menu.Opening+=delegate(object sender,System.ComponentModel.CancelEventArgs e){var selected=chatList.SelectedItem as ChatHeader;bool ready=selected!=null&&ActiveChat.chatRecord!=null&&selected.Id==ActiveChat.chatRecord.Id;for(int i=0;i<menu.Items.Count-1;i++)menu.Items[i].Enabled=ready;menu.Items[menu.Items.Count-1].Enabled=selected!=null&&!chatRepository.IsPurged(selected.Id);bool canPurge=selected!=null&&selected.Deleted.HasValue;purgeItem.Available=canPurge;purgeItem.Enabled=canPurge;menu.Items[5].Text=selected!=null&&selected.Deleted.HasValue?"恢复聊天":"移到已删除";};Disposed+=delegate{menu.Dispose();};chatList.ContextMenuStrip=menu;
   var nav=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=3};nav.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));nav.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));for(int row=0;row<3;row++)nav.RowStyles.Add(new RowStyle(SizeType.Percent,100f/3));string[] pages={"chat","tools","memory","tasks","settings","activity"},labels={"对话","工具","记忆","任务","设置","运行记录"};for(int i=0;i<pages.Length;i++){string page=pages[i];var button=new Button{Text=labels[i],Dock=DockStyle.Fill,Margin=new Padding(2),FlatStyle=FlatStyle.Flat};button.FlatAppearance.BorderSize=0;button.Click+=delegate{ActiveChat.workspace.SelectPage(page);};nav.Controls.Add(button,i%2,i/2);}side.Controls.Add(nav,0,5);
   chatEngineHost=new Panel{Dock=DockStyle.Fill};Controls.Remove(workspace);chatEngineHost.Controls.Add(workspace);shell.Controls.Add(side,0,0);shell.Controls.Add(chatEngineHost,1,0);Controls.Add(shell);shell.BringToFront();
   var rows=chatRepository.List();ChatRecord first=null;foreach(var row in rows.Where(x=>!x.Deleted.HasValue&&!x.Archived)){try{first=chatRepository.Load(row.Id);break;}catch(Exception e){Diagnostics.Write("chat.open.failed","id="+row.Id+" type="+e.GetType().Name);}}
   if(first==null){first=new ChatRecord{Placeholder=true};if(rows.Count==0)MigrateLegacy(first);}
   chatEngines[first.Id]=this;selectedChat=this;ApplyConversation(first);RefreshChatList();
   featurePanels["chat_new"]=()=>CreateConversation(false);featurePanels["chat_temporary"]=()=>CreateConversation(true);featurePanels["chat_running"]=()=>{chatFilter.SelectedIndex=1;};
   Diagnostics.Write("chat.workspace","deleteCreatesChat=false purgeMenuState=record clearConversation=false multiChat=true lazyLoad=true independentApproval=true temporarySupported=true");
  }
  void MigrateLegacy(ChatRecord target){try{
   // Read the old continuation directly. Do not construct a memory store or save any legacy files.
   Func<string,string> part=text=>{using(var sha=System.Security.Cryptography.SHA256.Create())return String.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(text??"")).Take(12).Select(x=>x.ToString("x2")));};
   string path=Path.Combine(Path.GetFullPath(Config.Memory.Folder),part(Config.Memory.User),part(Config.Memory.Project),"continuity.json");if(!File.Exists(path))return;
   if(new FileInfo(path).Length>1000000)throw new IOException("旧续聊文件过大，原件保留。");var legacy=new System.Web.Script.Serialization.JavaScriptSerializer{MaxJsonLength=1000000}.Deserialize<ContinuityData>(File.ReadAllText(path,Encoding.UTF8));if(legacy==null||legacy.Version!=1||legacy.Lines==null||legacy.Lines.Any(x=>x==null||x.Text==null||!(x.Role=="user"||x.Role=="assistant")))throw new IOException("旧续聊格式无效，原件保留。");
   if(legacy.Lines.Count==0)return;target.Title="原有聊天";target.Named=true;target.Messages=legacy.Lines.Select(x=>new ChatSavedMessage{Role=x.Role,Text=x.Text}).ToList();chatRepository.Save(target);Diagnostics.Write("chat.migrate","legacyPreserved=true messages="+target.Messages.Count);
  }catch(Exception e){target.State="旧聊天未导入，原件保留；查看运行记录";chatRepository.Save(target);status.Text="旧聊天未导入："+e.Message;Diagnostics.Write("chat.migrate.failed","type="+e.GetType().Name);}}
  void ApplyConversation(ChatRecord record){loadingChat=true;try{
   chatRecord=record;workspace.UpdateConversation(record.Title);ChatRepository.MarkInterrupted(record);record.Options.AllApproved=false;ApproveAllOperations=false;approvalMode.SelectedIndex=0;webSearch.Checked=record.Options.Web;computer.Checked=record.Options.PowerShell;mcpEnabled.Checked=record.Options.Mcp;
   useMemory.Enabled=!record.Temporary;useMemory.Checked=record.Options.Memory&&!record.Temporary;useMemory.Text=record.Temporary?"临时聊天不使用长期记忆":"使用本地记忆";
   memory=useMemory.Checked?CreateChatMemory():null;messages.Clear();transcript.Clear();foreach(var saved in record.Messages){var card=transcript.AddMessage(saved.Role,saved.Text);card.MessageId=saved.Id;card.SavedAttachments=saved.Attachments.ToList();card.LoadVersions(saved.Versions,saved.SelectedVersion,saved.VersionProcesses,saved.VersionParts);card.AddReasoning(saved.Process);card.LoadParts(saved.Parts);card.CompleteProcess();if(saved.Role=="user"||saved.Role=="assistant"){var message=new Message(saved.Role,saved.Text);if(saved.Role=="assistant"&&messages.Any(x=>x.role=="user")){var context=messages.Skip(Math.Max(0,messages.Count-30)).Select(x=>new Message(x.role,MemoryBudget.Plain(x.content))).ToList();card.ConversationMessage=message;card.Retry=c=>Regenerate(c,context);card.SetRetry(true);}messages.Add(message);}}
   input.Text=record.Draft;attachments.Clear();attachments.AddRange(record.DraftAttachments);Preview=record.Messages.LastOrDefault(x=>x.Role=="assistant")==null?"":record.Messages.Last(x=>x.Role=="assistant").Text;status.Text=record.Temporary?"临时聊天 · 关闭软件后清除，不读写长期记忆":record.State;record.Unread=false;
   transcript.BranchRequested=card=>{if(record.Temporary&&MessageBox.Show(this,"分支会成为普通聊天，所选消息及之前的文字将保存到本机。继续吗？","保存临时聊天的分支",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;FlushChat();var branch=(chatOwner??this).chatRepository.Branch(record,card.MessageId);(chatOwner??this).OpenConversation(branch.Id);};
  }finally{loadingChat=false;}MarkChatDirty();FlushChat();}
  void CopyPetCallbacks(ChatForm child){child.PetFeeling=PetFeeling;child.PetFeature=PetFeature;child.PetStatus=PetStatus;child.PetManage=PetManage;child.SetChatBar=SetChatBar;child.ShowSizeSettings=ShowSizeSettings;}
  void CreateConversation(bool temporary){if(chatOwner!=null){chatOwner.CreateConversation(temporary);return;}try{ActiveChat.FlushChat();var record=chatRepository.New(temporary,ActiveChat.chatRecord.Options);if(temporary){var child=new ChatForm(this);CopyPetCallbacks(child);child.ApplyConversation(record);chatEngines[record.Id]=child;chatEngineHost.Controls.Add(child);}chatFilter.SelectedIndex=0;OpenConversation(record.Id);}catch(Exception e){MessageBox.Show(this,e.Message,"新聊天未创建");}}
  void OpenConversation(string id){if(chatOwner!=null){chatOwner.OpenConversation(id);return;}if(chatRepository.IsPurged(id))return;try{
   ActiveChat.FlushChat();ChatForm engine;if(!chatEngines.TryGetValue(id,out engine)){var record=chatRepository.Load(id);engine=new ChatForm(this);CopyPetCallbacks(engine);engine.ApplyConversation(record);chatEngines[id]=engine;chatEngineHost.Controls.Add(engine);}
   selectedChat=engine;foreach(var entry in chatEngines.Values){if(entry==this)workspace.Visible=entry==engine;else if(entry!=engine)entry.Hide();}if(engine!=this){engine.Show();engine.BringToFront();}else workspace.BringToFront();engine.chatRecord.Unread=false;engine.MarkChatDirty();engine.workspace.SelectPage("chat");RefreshChatList();TrimIdleChatEngines();if(Changed!=null)Changed();
  }catch(Exception e){MessageBox.Show(this,e.Message+"\n记录未覆盖，可通过右键菜单恢复备份。","聊天未打开");}}
  void TrimIdleChatEngines(){if(chatOwner!=null)return;foreach(var idle in chatEngines.Values.Where(x=>x!=this&&x!=ActiveChat&&!x.ApproveAllOperations&&!x.Busy&&!x.HasBackground&&!x.chatRecord.Temporary&&!x.explorer.Active&&(x.memory==null||!x.memory.HasPending)&&!x.OwnedForms.Any()).OrderBy(x=>x.chatChangedAt).ToArray()){if(chatEngines.Count<=8)break;idle.FlushChat();if(idle.chatDirty)continue;chatEngines.Remove(idle.chatRecord.Id);idle.Shutdown();chatEngineHost.Controls.Remove(idle);idle.Dispose();}}
  void RefreshChatList(){if(chatShutdown||IsDisposed)return;if(chatOwner!=null){chatOwner.RefreshChatList();return;}if(chatList==null||chatRepository==null||listRefreshing)return;listRefreshing=true;try{
   var all=chatRepository.List().ToDictionary(x=>x.Id);foreach(var h in all.Values)if(!chatEngines.ContainsKey(h.Id)&&ChatRepository.WasRunning(h.State))h.State="上次中断，未自动重试";foreach(var engine in chatEngines.Values)if(engine.chatRecord!=null&&!engine.chatRecord.Placeholder)all[engine.chatRecord.Id]=ChatHeader.From(engine.chatRecord);
   int mode=chatFilter.SelectedIndex;string q=chatSearch.Text.Trim();var rows=all.Values.Where(x=>(mode==3?x.Deleted.HasValue:!x.Deleted.HasValue)&&(mode==0?!x.Archived:mode==1?chatEngines.ContainsKey(x.Id)&&(chatEngines[x.Id].Busy||chatEngines[x.Id].HasBackground):mode==2?x.Archived:true)&&x.Title.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0).OrderByDescending(x=>x.Pinned).ThenByDescending(x=>x.Updated).ToArray();
   string id=ActiveChat.chatRecord==null?"":ActiveChat.chatRecord.Id;chatList.BeginUpdate();chatList.Items.Clear();chatList.Items.AddRange(rows);for(int i=0;i<rows.Length;i++)if(rows[i].Id==id)chatList.SelectedIndex=i;chatList.EndUpdate();
  }finally{listRefreshing=false;}}
  bool SelectedConversationReady(){var header=chatList.SelectedItem as ChatHeader;return header!=null&&ActiveChat.chatRecord!=null&&header.Id==ActiveChat.chatRecord.Id;}
  void ChangeConversation(Action<ChatRecord> action){if(!SelectedConversationReady())return;var engine=ActiveChat;if(engine.chatRecord==null)return;action(engine.chatRecord);engine.MarkChatDirty();engine.FlushChat();RefreshChatList();}
  static string ChatName(Form owner,string title,string initial){using(var f=new StyledForm{Text=title,ClientSize=new Size(440,138),StartPosition=FormStartPosition.CenterParent,Font=owner.Font}){var text=new TextBox{Text=initial,Left=18,Top=20,Width=402,MaxLength=80};var ok=new Button{Text="保存",Left=240,Top=72,Width=82,DialogResult=DialogResult.OK};var cancel=new Button{Text="取消",Left=332,Top=72,Width=82,DialogResult=DialogResult.Cancel};f.Controls.AddRange(new Control[]{text,ok,cancel});f.AcceptButton=ok;f.CancelButton=cancel;return f.ShowDialog(owner)==DialogResult.OK?text.Text.Trim():null;}}
  void RenameConversation(){if(!SelectedConversationReady())return;string title=ChatName(this,"聊天名称",ActiveChat.chatRecord.Title);if(!String.IsNullOrWhiteSpace(title))ChangeConversation(r=>{r.Title=title;r.Named=true;});}
  void ExportConversation(){if(!SelectedConversationReady())return;ActiveChat.FlushChat();using(var picker=new SaveFileDialog{Filter="Markdown 聊天记录|*.md",FileName="奶蛙聊天.md"})if(picker.ShowDialog(this)==DialogResult.OK)try{File.WriteAllText(picker.FileName,ChatRepository.Export(ActiveChat.chatRecord),new UTF8Encoding(true));}catch(Exception e){MessageBox.Show(this,e.Message,"导出失败");}}
  async Task DeleteConversation(){if(!SelectedConversationReady())return;var engine=ActiveChat;var record=engine.chatRecord;if(record.Deleted.HasValue){ChangeConversation(r=>r.Deleted=null);return;}if(MessageBox.Show(this,"聊天将移到“已删除”，可恢复。已有长期记忆会保留，可在“记忆与资料”中管理。正在运行的请求会先停止；已完成的电脑操作不会撤销。","删除这段聊天？",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;engine.StopOwn();while((engine.Busy||CommandSessions.ActiveScope("chat:"+record.Id))&&!IsDisposed)await Task.Delay(100);if(IsDisposed)return;record.Deleted=DateTime.UtcNow;engine.MarkChatDirty();engine.FlushChat();if(!engine.chatDirty)SelectAfterConversationDeletion();}


  void SelectAfterConversationDeletion(){
   // Reuse an existing conversation, or show an unsaved page. Deletion never creates a stored chat.
   var next=chatRepository.List().FirstOrDefault(x=>!x.Deleted.HasValue&&!x.Archived);
   if(next!=null){OpenConversation(next.Id);return;}
   var empty=chatEngines.Values.FirstOrDefault(x=>!x.IsDisposed&&x.chatRecord.Placeholder&&!x.Busy);
   if(empty==null){empty=new ChatForm(this);CopyPetCallbacks(empty);empty.ApplyConversation(new ChatRecord{Placeholder=true});chatEngines[empty.chatRecord.Id]=empty;chatEngineHost.Controls.Add(empty);}
   OpenConversation(empty.chatRecord.Id);
  }
  void PurgeConversation(string id){
   if(chatOwner!=null){chatOwner.PurgeConversation(id);return;}
   var header=chatRepository.List().FirstOrDefault(h=>h.Id==id);if(header==null||!header.Deleted.HasValue){MessageBox.Show(this,"请先将这段聊天移到“已删除”，再选择彻底删除。");return;}
   ChatForm engine;chatEngines.TryGetValue(id,out engine);
   if(engine!=null&&(engine.Busy||engine.HasBackground||engine.explorer.Active||engine.OwnedForms.Any()||engine.approvalConnect!=null)){MessageBox.Show(this,"这段聊天仍有请求、后台操作或设置窗口，请先停止或关闭后再删除。其他聊天可以继续运行。","暂不能彻底删除");return;}
   if(MessageBox.Show(this,"彻底删除“"+header.Title+"”？\n\n将清除这段聊天的消息、草稿、回答版本、附件副本和聊天内部恢复备份，无法在奶蛙中恢复。\n\n原始附件文件、其他聊天、独立长期记忆及你导出的文件不会删除。外部备份或云同步副本不在本次范围内。","彻底删除聊天",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
   try{PermanentlyRemoveConversation(id);}catch(Exception e){Diagnostics.Write("chat.purge.failed","id="+id+" type="+e.GetType().Name);MessageBox.Show(this,e.Message,"彻底删除未完成");}
  }
  void PermanentlyRemoveConversation(string id){
   ChatForm engine;chatEngines.TryGetValue(id,out engine);
   if(engine!=null&&(engine.Busy||engine.HasBackground||engine.explorer.Active||engine.OwnedForms.Any()||engine.approvalConnect!=null))throw new InvalidOperationException("聊天仍在运行，未删除。");
   ChatRecord replacement=engine==this?new ChatRecord{Placeholder=true}:null;
   if(engine!=null){engine.chatSaveTimer.Stop();engine.chatShutdown=true;}
   Exception failure=null;try{chatRepository.Purge(id);}catch(Exception e){failure=e;Diagnostics.Write("chat.purge.failed","id="+id+" type="+e.GetType().Name);}
   bool removed=chatRepository.IsPurged(id);
   if(removed){chatEngines.Remove(id);if(engine==this){chatShutdown=false;chatDirty=false;ApplyConversation(replacement);chatEngines[replacement.Id]=this;selectedChat=this;workspace.Show();chatSaveTimer.Start();}
    else{if(engine!=null){engine.memory=null;engine.Shutdown();chatEngineHost.Controls.Remove(engine);engine.Dispose();}selectedChat=this;}
    SelectAfterConversationDeletion();chatFilter.SelectedIndex=3;RefreshChatList();
   }else if(engine!=null){engine.chatShutdown=false;engine.chatSaveTimer.Start();}
   if(failure!=null)MessageBox.Show(this,(removed?"部分内容可能尚未删除；已禁止重新保存，请在已删除列表右键重试。\n":"聊天未删除。\n")+failure.Message,"彻底删除未完成");
  }
  void RecoverConversation(){var header=chatList.SelectedItem as ChatHeader;if(header==null)return;if(chatEngines.ContainsKey(header.Id)&&(chatEngines[header.Id].Busy||chatEngines[header.Id].HasBackground)){MessageBox.Show(this,"请先停止该聊天。");return;}if(MessageBox.Show(this,"用上一份有效备份恢复？当前文件会另存为损坏现场，最近部分内容可能缺失。","恢复聊天",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;try{var record=chatRepository.RecoverBackup(header.Id);ChatForm engine;if(chatEngines.TryGetValue(header.Id,out engine))engine.ApplyConversation(record);OpenConversation(record.Id);}catch(Exception e){MessageBox.Show(this,e.Message,"恢复失败");}}
 }
}
