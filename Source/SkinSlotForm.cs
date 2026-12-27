using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;
namespace Naiwa {
    // Slots retain normalized frames, not references to the user's source files.
    sealed class SkinSlotForm:StyledForm {
        readonly Bitmap[] slots=new Bitmap[10];readonly PictureBox[] previews=new PictureBox[10];readonly Label[] states=new Label[10];
        readonly string originalId;readonly TextBox name;readonly Label status;readonly Timer animation=new Timer{Interval=120};int frame;
        internal string SavedId;
        static readonly string[] Descriptions={"平时站立、等待时的动作。","拖动、闲逛和执行文件任务时，向右奔跑。","向左奔跑，与向右动作方向相反。","空闲时挥手打招呼。","原地跳跃，注意脚底位置一致。","困倦、打瞌睡时的动作。","空闲时的表情或手势。","开心，也用于自定义皮肤被摸头的反应。","思考与等待回答时的动作。","从朝上开始顺时针的16个注视方向；一张静态图会用于所有方向。"};
        internal SkinSlotForm(PetSkinEntry existing){
            originalId=existing==null?null:existing.Id;Text=existing==null?"新建皮肤存档":"编辑皮肤 · "+existing.Name;ClientSize=new Size(760,760);MinimumSize=new Size(620,460);StartPosition=FormStartPosition.CenterParent;Font=new Font("Microsoft YaHei UI",10);
            var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(18)};root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.AutoSize));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.AutoSize));Controls.Add(root);
            var header=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1};header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));header.Controls.Add(new Label{AutoSize=true,Text="皮肤名称",Margin=new Padding(0,0,0,6)});name=new TextBox{Dock=DockStyle.Top,MaxLength=40,Text=existing==null?"":existing.Id.Length==0?"我的新皮肤":existing.Name};header.Controls.Add(name);var intro=new Label{AutoSize=true,Dock=DockStyle.Top,Text="逐项填入透明 PNG 图片或 GIF 动图。支持单张图片、GIF 自动取帧、PNG 横排帧图；不必自己拼整张图集。编辑时只替换需要改的动作，其余保留。",Margin=new Padding(0,8,0,12)};header.Controls.Add(intro);root.Controls.Add(header,0,0);
            var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true};var body=new TableLayoutPanel{ColumnCount=1,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Location=Point.Empty};body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));scroll.Controls.Add(body);root.Controls.Add(scroll,0,1);
            scroll.SizeChanged+=delegate{body.Width=Math.Max(400,scroll.ClientSize.Width-SystemInformation.VerticalScrollBarWidth-4);intro.MaximumSize=new Size(Math.Max(300,header.Width-10),0);};
            Bitmap initial=null;if(existing!=null)initial=existing.Id.Length==0?PetSkins.Default():PetSkins.Atlas(Path.Combine(PetData.Root,"Skins",existing.Id+".png"));
            try{for(int i=0;i<slots.Length;i++){
                int index=i;if(initial!=null){slots[i]=new Bitmap(192*PetSkins.Counts[i],208,PixelFormat.Format32bppArgb);using(var g=Graphics.FromImage(slots[i]))for(int f=0;f<PetSkins.Counts[i];f++)g.DrawImage(initial,new Rectangle(f*192,0,192,208),new Rectangle(f%8*192,PetSkins.Row(i,f)*208,192,208),GraphicsUnit.Pixel);}
                var card=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,Padding=new Padding(12),Margin=new Padding(0,0,0,12),BackColor=Color.White};card.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,112));card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));body.RowStyles.Add(new RowStyle(SizeType.AutoSize));body.Controls.Add(card,0,body.RowCount++);
                previews[i]=new PictureBox{Size=new Size(96,104),SizeMode=PictureBoxSizeMode.Zoom,BackColor=ModernUi.Canvas,Margin=new Padding(0,5,12,0)};card.Controls.Add(previews[i],0,0);
                var content=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1};content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));card.Controls.Add(content,1,0);content.Controls.Add(new Label{AutoSize=true,Text=(i+1).ToString("00")+"  "+PetSkins.Titles[i]+" · 必填",Margin=new Padding(0,0,0,6)});
                var description=new Label{AutoSize=true,Dock=DockStyle.Top,Text=Descriptions[i]+"  目标 "+PetSkins.Counts[i]+" 帧。",Margin=new Padding(0,0,0,8)};content.Controls.Add(description);content.SizeChanged+=delegate{description.MaximumSize=new Size(Math.Max(220,content.ClientSize.Width-8),0);if(states[index]!=null)states[index].MaximumSize=description.MaximumSize;};
                var mode=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Top};mode.Items.AddRange(new object[]{"单张 PNG / GIF 动图（自动取帧）","PNG 横排帧图（按目标帧数切分）"});mode.SelectedIndex=0;content.Controls.Add(mode);
                states[i]=new Label{AutoSize=true,Dock=DockStyle.Top,Text=slots[i]==null?"尚未选择文件":"已有动作 · 不替换则保留",Margin=new Padding(0,6,0,6)};content.Controls.Add(states[i]);var choose=new Button{Text="选择文件…",AutoSize=true,Margin=new Padding(0)};content.Controls.Add(choose);choose.Click+=delegate{using(var file=new OpenFileDialog{Filter="动作图片或动图|*.png;*.gif",Title="选择 · "+PetSkins.Titles[index]})if(file.ShowDialog(this)==DialogResult.OK){try{var next=ReadSlot(file.FileName,index,mode.SelectedIndex==1);var old=slots[index];slots[index]=next;if(old!=null)old.Dispose();states[index].Text=Path.GetFileName(file.FileName);status.Text="已填入“"+PetSkins.Titles[index]+"”，点击保存后才会写入皮肤库。";Render();}catch(Exception e){status.Text=PetSkins.Titles[index]+"："+e.Message;}}};
            }}finally{if(initial!=null)initial.Dispose();}
            var footer=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1};footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));status=new Label{AutoSize=true,Dock=DockStyle.Top,MaximumSize=new Size(650,0),Text="吃文件、打包、整理等专用交互动画仍使用内置奶蛙；这里配置桌面皮肤的10个基础动作。",Margin=new Padding(0,6,0,8)};footer.Controls.Add(status);footer.SizeChanged+=delegate{status.MaximumSize=new Size(Math.Max(280,footer.ClientSize.Width-8),0);};var buttons=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,FlowDirection=FlowDirection.RightToLeft};var save=new Button{Text=existing==null||existing.Id.Length==0?"确认创建":"保存修改",AutoSize=true};var cancel=new Button{Text="取消",AutoSize=true,DialogResult=DialogResult.Cancel};buttons.Controls.Add(save);buttons.Controls.Add(cancel);footer.Controls.Add(buttons);root.Controls.Add(footer,0,2);CancelButton=cancel;
            save.Click+=delegate{try{SaveSkin();DialogResult=DialogResult.OK;}catch(Exception e){Diagnostics.Error("pet.skin_slots.save",e);status.Text=e.Message;}};
            animation.Tick+=delegate{frame++;Render();};animation.Start();Shown+=delegate{var area=Screen.FromControl(this).WorkingArea;Height=Math.Min(Height,area.Height-30);Render();};
        }
        static Bitmap ReadSlot(string path,int action,bool strip){
            if(new FileInfo(path).Length>24000000)throw new Exception("文件不能超过24MB。");using(var image=Image.FromFile(path)){
                if(image.Width>16384||image.Height>4096||(long)image.Width*image.Height>16000000)throw new Exception("图片尺寸过大。");int count=PetSkins.Counts[action];bool gif=image.FrameDimensionsList.Contains(FrameDimension.Time.Guid);int sourceCount=gif?image.GetFrameCount(FrameDimension.Time):strip?count:1;
                if(sourceCount<1||sourceCount>500)throw new Exception("GIF 帧数需在1～500之间。");if(!gif&&strip&&image.Width%count!=0)throw new Exception("横排图宽度必须能被 "+count+" 整除。");int fw=!gif&&strip?image.Width/count:image.Width,fh=image.Height;if(fw<32||fh<32||fw>2048||fh>2048)throw new Exception("单帧宽高需32～2048像素。");
                var result=new Bitmap(192*count,208,PixelFormat.Format32bppArgb);try{using(var g=Graphics.FromImage(result)){g.Clear(Color.Transparent);g.CompositingMode=CompositingMode.SourceCopy;g.InterpolationMode=InterpolationMode.HighQualityBicubic;double scale=Math.Min(192.0/fw,208.0/fh);int w=Math.Max(1,(int)Math.Round(fw*scale)),h=Math.Max(1,(int)Math.Round(fh*scale));for(int f=0;f<count;f++){if(gif)image.SelectActiveFrame(FrameDimension.Time,Math.Min(sourceCount-1,f*sourceCount/count));g.DrawImage(image,new Rectangle(f*192+(192-w)/2,208-h,w,h),new Rectangle(!gif&&strip?f*fw:0,0,fw,fh),GraphicsUnit.Pixel);}}
                    for(int f=0;f<count;f++){bool visible=false,clear=false;for(int y=0;y<208;y+=2)for(int x=0;x<192;x+=2){byte a=result.GetPixel(f*192+x,y).A;visible|=a>16;clear|=a==0;}if(!visible||!clear)throw new Exception("每帧需有可见角色和透明背景。");}return result;
                }catch{result.Dispose();throw;}
            }
        }
        void Render(){for(int i=0;i<slots.Length;i++){if(slots[i]==null)continue;var image=new Bitmap(96,104);using(var g=Graphics.FromImage(image)){g.Clear(Color.Transparent);g.DrawImage(slots[i],new Rectangle(0,0,96,104),new Rectangle(frame%PetSkins.Counts[i]*192,0,192,208),GraphicsUnit.Pixel);}var old=previews[i].Image;previews[i].Image=image;if(old!=null)old.Dispose();}}
        void SaveSkin(){
            string title=name.Text.Trim();if(title.Length<1||title.Length>40||title.Any(Char.IsControl))throw new Exception("请填写1～40个字的皮肤名称。");var missing=Enumerable.Range(0,slots.Length).Where(i=>slots[i]==null).Select(i=>PetSkins.Titles[i]).ToArray();if(missing.Length>0)throw new Exception("还没有填写："+String.Join("、",missing));
            using(var atlas=new Bitmap(1536,2288,PixelFormat.Format32bppArgb)){using(var g=Graphics.FromImage(atlas)){g.Clear(Color.Transparent);g.CompositingMode=CompositingMode.SourceCopy;for(int i=0;i<slots.Length;i++)for(int f=0;f<PetSkins.Counts[i];f++)g.DrawImage(slots[i],new Rectangle(f%8*192,PetSkins.Row(i,f)*208,192,208),new Rectangle(f*192,0,192,208),GraphicsUnit.Pixel);}PetSkins.Validate(atlas);
                string id=String.IsNullOrEmpty(originalId)?Guid.NewGuid().ToString("N"):originalId,root=Path.Combine(PetData.Root,"Skins");Directory.CreateDirectory(root);string imagePath=Path.Combine(root,id+".png"),namePath=Path.Combine(root,id+".name.txt"),temporary=Path.Combine(root,id+"."+Guid.NewGuid().ToString("N")+".tmp");string oldName=File.Exists(namePath)?File.ReadAllText(namePath,Encoding.UTF8):null;
                try{atlas.Save(temporary,ImageFormat.Png);string backup=null;if(File.Exists(imagePath)){string backupFolder=Path.Combine(root,"Backups",id+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,6));Directory.CreateDirectory(backupFolder);backup=Path.Combine(backupFolder,"skin.png");File.Copy(imagePath,backup);if(File.Exists(namePath))File.Copy(namePath,Path.Combine(backupFolder,"name.txt"));}
                    PetSkinLibrary.Rename(id,title);try{if(File.Exists(imagePath))File.Replace(temporary,imagePath,null);else File.Move(temporary,imagePath);}catch{if(oldName!=null)MemoryFiles.Write(namePath,oldName);else if(File.Exists(namePath))File.Delete(namePath);throw;}
                    SavedId=id;Diagnostics.Write("pet.skin_slots.save","existing="+(!String.IsNullOrEmpty(originalId))+" slots=10 backup="+(backup!=null));
                }finally{if(File.Exists(temporary))File.Delete(temporary);}
            }
        }
        protected override void Dispose(bool disposing){if(disposing){animation.Dispose();foreach(var image in slots)if(image!=null)image.Dispose();foreach(var picture in previews)if(picture!=null&&picture.Image!=null)picture.Image.Dispose();}base.Dispose(disposing);}
    }
}
