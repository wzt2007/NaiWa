using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
namespace Naiwa {
    sealed class PetAppearance {
        public int Contrast=114;public int SizePercent=0;public bool IdleActions=true;public bool SpeechBubble=true;public bool Wander=true;public string SkinId="";
        static string PathName {get{return Path.Combine(PetData.Root,"pet-appearance.json");}}
        internal static PetAppearance Load(){try{if(!File.Exists(PathName))return new PetAppearance();var value=new JavaScriptSerializer().Deserialize<PetAppearance>(File.ReadAllText(PathName,Encoding.UTF8));if(value==null)throw new Exception("外观配置为空");value.Contrast=Math.Max(100,Math.Min(140,value.Contrast));if(value.SkinId.Length>0&&!System.Text.RegularExpressions.Regex.IsMatch(value.SkinId,"^[a-f0-9]{32}$"))throw new Exception("皮肤标识无效");return value;}catch(Exception e){Diagnostics.Error("pet.appearance_load",e);return new PetAppearance();}}
        internal PetAppearance Copy(){return new PetAppearance{Contrast=Contrast,SizePercent=SizePercent,IdleActions=IdleActions,SpeechBubble=SpeechBubble,Wander=Wander,SkinId=SkinId};}
        internal void Save(){MemoryFiles.Write(PathName,new JavaScriptSerializer().Serialize(this));}
        internal string SkinPath {get{return Path.Combine(PetData.Root,"Skins",SkinId+".png");}}
    }
    static class PetSkins {
        internal static readonly string[] Names={"idle","run-right","run-left","wave","hop","sleepy","gesture","laugh","think","look"};
        internal static readonly string[] Titles={"待机","拖动向右跑","拖动向左跑","挥手","跳跃","困倦","手势","开心","思考","16方向注视"};
        internal static readonly int[] Counts={6,8,8,4,5,8,6,6,6,16};
        internal static int Row(int action,int frame){return action==9?9+frame/8:action>9?action+1:action;}
        internal static Bitmap Default(){using(var stream=System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("spritesheet.png"))using(var image=new Bitmap(stream)){var result=new Bitmap(image.Width,image.Height,PixelFormat.Format32bppArgb);using(var g=Graphics.FromImage(result)){g.CompositingMode=CompositingMode.SourceCopy;g.DrawImageUnscaled(image,0,0);}DefaultPetPalette.Apply(result);return result;}}
        static Bitmap Read(string path){var info=new FileInfo(path);if(info.Length>24000000)throw new Exception("单个动画文件不能超过24MB。");using(var image=Image.FromFile(path)){if(image.Width>8192||image.Height>4096||(long)image.Width*image.Height>16000000)throw new Exception("动画图尺寸过大。");return new Bitmap(image);}}
        internal static Bitmap Atlas(string path){var image=Read(path);try{Validate(image);if(image.Height==2912){var compatible=image.Clone(new Rectangle(0,0,1536,2288),PixelFormat.Format32bppArgb);image.Dispose();return compatible;}return image;}catch{image.Dispose();throw;}}
        internal static void Validate(Bitmap image){if(image.Width!=1536||(image.Height!=2288&&image.Height!=2912))throw new Exception("图集需1536×2288像素（8列×11行，每帧192×208）；兼容99版图集但忽略末三行，可导出模板查看排列。");for(int action=0;action<(image.Height==2288?10:Names.Length);action++)for(int frame=0;frame<Counts[action];frame++){int row=Row(action,frame),col=frame%8;bool content=false,clear=false;for(int y=0;y<208;y+=2)for(int x=0;x<192;x+=2){byte alpha=image.GetPixel(col*192+x,row*208+y).A;if(alpha>16)content=true;if(alpha==0)clear=true;}if(!content||!clear)throw new Exception(Titles[action]+"第"+(frame+1)+"帧为空或没有透明背景，请按模板提供透明动画。");}}
        internal static Bitmap Folder(string folder){var atlas=new Bitmap(1536,2288,PixelFormat.Format32bppArgb);try{using(var graphics=Graphics.FromImage(atlas)){graphics.Clear(Color.Transparent);graphics.CompositingMode=CompositingMode.SourceCopy;graphics.InterpolationMode=InterpolationMode.HighQualityBicubic;
                for(int action=0;action<Names.Length;action++){string png=Path.Combine(folder,Names[action]+".png"),gif=Path.Combine(folder,Names[action]+".gif");if(File.Exists(png)&&File.Exists(gif))throw new Exception(Names[action]+"同时存在PNG和GIF，请只保留一种。");string path=File.Exists(png)?png:gif;if(!File.Exists(path)&&action<3&&action>0){png=Path.Combine(folder,action==1?"walk-right.png":"walk-left.png");gif=Path.ChangeExtension(png,".gif");path=File.Exists(png)?png:gif;}if(!File.Exists(path))throw new Exception("缺少动作："+Titles[action]+"（"+Names[action]+".png 或 .gif）");if(new FileInfo(path).Length>24000000)throw new Exception("动画文件不能超过24MB。");
                    using(var image=Image.FromFile(path)){if(image.Width>8192||image.Height>4096||(long)image.Width*image.Height>16000000)throw new Exception("动画尺寸过大："+Names[action]);bool animated=path.EndsWith(".gif",StringComparison.OrdinalIgnoreCase);int count=Counts[action];if(animated){if(!image.FrameDimensionsList.Contains(FrameDimension.Time.Guid)||image.GetFrameCount(FrameDimension.Time)!=count)throw new Exception(Names[action]+".gif 需要"+count+"帧。");}else if(image.Width%count!=0)throw new Exception(Names[action]+".png 必须是"+count+"帧等宽横排图。");
                        int fw=animated?image.Width:image.Width/count,fh=image.Height;if(fw<32||fh<32||fw>1024||fh>1024)throw new Exception("单帧尺寸需32至1024像素。");
                        for(int frame=0;frame<count;frame++){if(animated)image.SelectActiveFrame(FrameDimension.Time,frame);int row=Row(action,frame),col=frame%8;double scale=Math.Min(192.0/fw,208.0/fh);int w=(int)Math.Round(fw*scale),h=(int)Math.Round(fh*scale);graphics.DrawImage(image,new Rectangle(col*192+(192-w)/2,row*208+208-h,w,h),new Rectangle(animated?0:frame*fw,0,fw,fh),GraphicsUnit.Pixel);}
                    }
                }
            }Validate(atlas);return atlas;}catch{atlas.Dispose();throw;}}
        internal static string Install(Bitmap atlas){Validate(atlas);string folder=Path.Combine(PetData.Root,"Skins");Directory.CreateDirectory(folder);string id=Guid.NewGuid().ToString("N"),path=Path.Combine(folder,id+".png");string temp=path+".tmp";try{atlas.Save(temp,ImageFormat.Png);File.Move(temp,path);}finally{if(File.Exists(temp))File.Delete(temp);}return id;}
        internal static string Template(string parent){string folder=Path.Combine(parent,"奶蛙皮肤模板-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,6));Directory.CreateDirectory(folder);using(var atlas=Default()){atlas.Save(Path.Combine(folder,"spritesheet.png"),ImageFormat.Png);for(int action=0;action<Names.Length;action++)using(var strip=new Bitmap(192*Counts[action],208,PixelFormat.Format32bppArgb)){using(var g=Graphics.FromImage(strip)){g.Clear(Color.Transparent);g.CompositingMode=CompositingMode.SourceCopy;for(int frame=0;frame<Counts[action];frame++){int row=Row(action,frame);g.DrawImage(atlas,new Rectangle(frame*192,0,192,208),new Rectangle(frame%8*192,row*208,192,208),GraphicsUnit.Pixel);}}strip.Save(Path.Combine(folder,Names[action]+".png"),ImageFormat.Png);}}
            File.WriteAllText(Path.Combine(folder,"皮肤制作说明.txt"),"每个动作使用同名透明PNG横排帧图，或GIF动画，不能同时提供两种。\r\n"+String.Join("\r\n",Names.Select((n,i)=>n+"："+Titles[i]+"，"+Counts[i]+"帧"))+"\r\n单帧32至1024像素，导入后等比例缩放到底部对齐192×208。动画约120毫秒一帧，GIF原延时不会沿用。look依次为上方开始顺时针16个方向，是方向静帧。也可直接修改spritesheet.png整张图集，保留1536×2288尺寸、行列和透明背景。目录导入读取上述10个动作文件，不读取spritesheet.png。run是拖动时的跑步。程序只读取图片，不执行脚本。",new UTF8Encoding(false));File.WriteAllText(Path.Combine(folder,"皮肤制作与分享指南.txt"),CreatorGuides.Read("skin.developer"),new UTF8Encoding(false));Diagnostics.Write("pet.skin_template_export","guideIncluded=true");return folder;}
    }
    sealed class PetSkinEntry {
        internal string Id,Name;public override string ToString(){return Name;}
    }
    static class PetSkinLibrary {
        static string Root{get{return Path.Combine(PetData.Root,"Skins");}}
        internal static PetSkinEntry[] List(){var items=new System.Collections.Generic.List<PetSkinEntry>();items.Add(new PetSkinEntry{Id="",Name="奶蛙 · 默认形象"});if(Directory.Exists(Root))foreach(var path in Directory.GetFiles(Root,"*.png").OrderBy(p=>p)){string id=Path.GetFileNameWithoutExtension(path);if(!System.Text.RegularExpressions.Regex.IsMatch(id,"^[a-f0-9]{32}$"))continue;string name="已导入皮肤 · "+id.Substring(0,6);try{string file=Path.Combine(Root,id+".name.txt");if(File.Exists(file))name=File.ReadAllText(file,Encoding.UTF8);}catch(Exception e){Diagnostics.Error("pet.skin_name_read",e);}items.Add(new PetSkinEntry{Id=id,Name=name});}return items.ToArray();}
        internal static void Rename(string id,string name){if(!System.Text.RegularExpressions.Regex.IsMatch(id??"","^[a-f0-9]{32}$"))throw new Exception("默认皮肤名称固定。");name=(name??"").Trim();if(name.Length==0||name.Length>40||name.Any(char.IsControl))throw new Exception("皮肤名称请填写1至40个字，不能包含换行。");MemoryFiles.Write(Path.Combine(Root,id+".name.txt"),name);Diagnostics.Write("pet.skin_rename","saved=true");}
    }
    sealed class PetAppearanceForm:StyledForm {
        readonly PetAppearance original;readonly Action<PetAppearance> apply;Bitmap candidate;readonly PictureBox preview;readonly ComboBox action;readonly Timer animation=new Timer{Interval=120};int frame;bool loading;
        internal PetAppearanceForm(PetAppearance settings,Action<PetAppearance> apply,string loadNotice=""){
            original=settings.Copy();this.apply=apply;Text="桌面形象 · 外观、动作与皮肤库";ClientSize=new Size(780,760);MinimumSize=new Size(620,520);Font=new Font("Microsoft YaHei UI",10);StartPosition=FormStartPosition.CenterParent;
            var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Padding=new Padding(20)};root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.AutoSize));var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true};var body=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1};body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));scroll.Controls.Add(body);root.Controls.Add(scroll,0,0);Controls.Add(root);
            var sizeLabel=new Label{Text="形象大小："+settings.SizePercent+"%",AutoSize=true};body.Controls.Add(sizeLabel);var size=new TrackBar{Minimum=50,Maximum=250,Value=Math.Max(50,Math.Min(250,settings.SizePercent)),TickFrequency=25,Dock=DockStyle.Top};body.Controls.Add(size);size.ValueChanged+=delegate{sizeLabel.Text="形象大小："+size.Value+"%（保存后应用）";};
            var label=new Label{Text="颜色对比度："+settings.Contrast+"%",AutoSize=true};body.Controls.Add(label);var contrast=new TrackBar{Minimum=100,Maximum=140,Value=settings.Contrast,TickFrequency=10,Dock=DockStyle.Top};body.Controls.Add(contrast);
            var wander=new CheckBox{Text="空闲时在桌面闲逛（使用奔跑动画）",Checked=settings.Wander,AutoSize=true};body.Controls.Add(wander);
            var idle=new CheckBox{Text="空闲时做动作（挥手、跳跃、困倦、手势、开心、思考、张望）",Checked=settings.IdleActions,AutoSize=true};body.Controls.Add(idle);
            var bubble=new CheckBox{Text="主动说话时在头顶显示气泡，稍后自动收起",Checked=settings.SpeechBubble,AutoSize=true,Margin=new Padding(0,0,0,12)};body.Controls.Add(bubble);
            body.Controls.Add(new Label{Text="我的皮肤 · 点击切换（立即保存）",AutoSize=true});var library=new ListBox{Dock=DockStyle.Top,Height=100,IntegralHeight=false};body.Controls.Add(library);
            body.Controls.Add(new Label{Text="所选皮肤名称（在“编辑所选皮肤”中修改）",AutoSize=true});var name=new TextBox{Dock=DockStyle.Top,MaxLength=40,ReadOnly=true};body.Controls.Add(name);
            var actions=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,WrapContents=true};body.Controls.Add(actions);
            action=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Top};action.Items.AddRange(PetSkins.Titles);action.SelectedIndex=0;body.Controls.Add(action);
            preview=new PictureBox{Height=220,Dock=DockStyle.Top,SizeMode=PictureBoxSizeMode.CenterImage,BackColor=Color.FromArgb(226,231,228),Margin=new Padding(0,12,0,12)};body.Controls.Add(preview);
            var info=new Label{Text=loadNotice,AutoSize=true,Dock=DockStyle.Top};body.Controls.Add(info);
            Action<string> refresh=id=>{loading=true;library.Items.Clear();foreach(var item in PetSkinLibrary.List())library.Items.Add(item);library.SelectedIndex=0;for(int i=0;i<library.Items.Count;i++)if(((PetSkinEntry)library.Items[i]).Id==id)library.SelectedIndex=i;name.Text=((PetSkinEntry)library.SelectedItem).Name;loading=false;};
            Action<string,Action> button=(title,run)=>{var b=new Button{Text=title,AutoSize=true};b.Click+=delegate{try{run();}catch(Exception e){Diagnostics.Error("pet.skin_library",e);MessageBox.Show(this,e.Message,"皮肤库");}};actions.Controls.Add(b);};
            Action<Bitmap> import=image=>{using(image){string title=name.Text.Trim();if(title.Length==0||title=="奶蛙 · 默认形象")title="我的皮肤 "+DateTime.Now.ToString("MM-dd HH:mm");string id=PetSkins.Install(image);PetSkinLibrary.Rename(id,title);refresh(original.SkinId);for(int i=0;i<library.Items.Count;i++)if(((PetSkinEntry)library.Items[i]).Id==id){library.SelectedIndex=i;break;}Diagnostics.Write("pet.skin_import","stored=true");}};
            Action<bool> editSkin=existing=>{var item=library.SelectedItem as PetSkinEntry;using(var editor=new SkinSlotForm(existing?item:null)){if(editor.ShowDialog(this)!=DialogResult.OK)return;string id=editor.SavedId;refresh(id);var selected=original.Copy();selected.SkinId=id;apply(selected);original.SkinId=id;var old=candidate;candidate=PetSkins.Atlas(Path.Combine(PetData.Root,"Skins",id+".png"));if(old!=null)old.Dispose();frame=0;info.Text="皮肤已保存并应用。";Render(contrast.Value);}};
            button("新建皮肤…",()=>editSkin(false));
            button("编辑所选皮肤…",()=>editSkin(true));
            button("制作与分享规则",()=>CreatorGuides.Show(this,"皮肤 · 制作与分享规则","skin.developer"));
            button("导出制作模板…",()=>{using(var folder=new FolderBrowserDialog{Description="选择模板导出位置"})if(folder.ShowDialog(this)==DialogResult.OK)MessageBox.Show(this,PetSkins.Template(folder.SelectedPath),"模板已导出");});
            refresh(original.SkinId);try{candidate=original.SkinId.Length>0?PetSkins.Atlas(original.SkinPath):PetSkins.Default();}catch{candidate=PetSkins.Default();}
            library.SelectedIndexChanged+=delegate{if(loading||library.SelectedItem==null)return;var item=(PetSkinEntry)library.SelectedItem;Bitmap next=null;try{next=item.Id.Length==0?PetSkins.Default():PetSkins.Atlas(Path.Combine(PetData.Root,"Skins",item.Id+".png"));var selected=original.Copy();selected.SkinId=item.Id;apply(selected);original.SkinId=item.Id;var old=candidate;candidate=next;next=null;old.Dispose();name.Text=item.Name;frame=0;info.Text="已切换并保存。名称、导入的皮肤和当前选择都会保留。";Diagnostics.Write("pet.skin_switch","custom="+(item.Id.Length>0));Render(contrast.Value);}catch(Exception e){if(next!=null)next.Dispose();refresh(original.SkinId);MessageBox.Show(this,e.Message,"未切换皮肤");}};
            var note=new Label{Text="大小、颜色与动作开关点击保存后应用。皮肤导入、命名和点击切换即时保存，关闭窗口不会撤销。闲逛与原地动作分别开关。闲逛使用拖动时的奔跑动画；原地动作随机播放，不连续重复同一动作。聊天、拖动和操作设置时暂停空闲行为。气泡可点击打开聊天，长内容在聊天中查看。全部动画在本地运行，不调用API。",AutoSize=true,Dock=DockStyle.Top,Margin=new Padding(0,14,0,12)};body.Controls.Add(note);body.SizeChanged+=delegate{info.MaximumSize=note.MaximumSize=new Size(Math.Max(200,body.ClientSize.Width-14),0);};
            var footer=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,FlowDirection=FlowDirection.RightToLeft};var save=new Button{Text="保存外观设置",AutoSize=true};var close=new Button{Text="关闭",AutoSize=true,DialogResult=DialogResult.Cancel};footer.Controls.Add(save);footer.Controls.Add(close);root.Controls.Add(footer,0,1);CancelButton=close;
            save.Click+=delegate{try{var result=original.Copy();result.SizePercent=size.Value;result.Contrast=contrast.Value;result.Wander=wander.Checked;result.IdleActions=idle.Checked;result.SpeechBubble=bubble.Checked;apply(result);DialogResult=DialogResult.OK;Close();}catch(Exception e){MessageBox.Show(this,e.Message,"外观未保存");}};
            contrast.ValueChanged+=delegate{label.Text="颜色对比度："+contrast.Value+"%";Render(contrast.Value);};action.SelectedIndexChanged+=delegate{frame=0;Render(contrast.Value);};animation.Tick+=delegate{frame++;Render(contrast.Value);};animation.Start();Render(contrast.Value);
            Disposed+=delegate{animation.Dispose();if(candidate!=null)candidate.Dispose();if(preview.Image!=null)preview.Image.Dispose();};
        }
        void Render(int contrast){if(candidate==null||action.SelectedIndex<0)return;int a=action.SelectedIndex,f=frame%PetSkins.Counts[a],row=PetSkins.Row(a,f);var image=new Bitmap(192,208,PixelFormat.Format32bppArgb);using(var g=Graphics.FromImage(image))using(var attributes=new ImageAttributes()){if(row*208>=candidate.Height){TextRenderer.DrawText(g,"此皮肤缺少该动作",Font,new Rectangle(0,60,192,80),Color.DimGray,TextFormatFlags.HorizontalCenter|TextFormatFlags.WordBreak);}else{PetSurface.Contrast(attributes,contrast);g.DrawImage(candidate,new Rectangle(0,0,192,208),f%8*192,row*208,192,208,GraphicsUnit.Pixel,attributes);}}var old=preview.Image;preview.Image=image;if(old!=null)old.Dispose();}
    }
    sealed class PetSpeechBubble:ComicBubbleForm {
        readonly Timer expiry=new Timer();readonly Action openChat;readonly Func<Point> head;
        internal PetSpeechBubble(Action openChat,Func<Point> head){this.openChat=openChat;this.head=head;expiry.Tick+=delegate{expiry.Stop();Hide();Diagnostics.Write("pet.speech_bubble","phase=hidden");};}
        protected override bool ShowWithoutActivation{get{return true;}}
        protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x08000000;return p;}}
        static string ShortSpeech(string text){string value=System.Text.RegularExpressions.Regex.Replace(text??"",@"\s+"," ").Trim();if(value.Length<=64)return value;int end=value.IndexOfAny(new[]{'。','！','？','!','?'});if(end>=12&&end<64)return value.Substring(0,end+1);int length=63;if(Char.IsHighSurrogate(value[length-1]))length--;return value.Substring(0,length)+"…";}
        internal void Present(Form owner,string text){expiry.Stop();string display=ShortSpeech(text);Content("",text,false,"点击打开聊天");Follow();if(!Visible)Show(owner);RenderBalloon();expiry.Interval=Math.Max(15000,Math.Min(30000,display.Length*480));expiry.Start();Diagnostics.Write("pet.speech_bubble","phase=shown style=alpha_comic characters="+display.Length+" autoSize=true durationMs="+expiry.Interval);}
        protected override void BodyClicked(){Hide();expiry.Stop();openChat();}
        internal void Follow(){PlaceAtHead(head());}
        protected override void Dispose(bool disposing){if(disposing)expiry.Dispose();base.Dispose(disposing);}
    }
}
