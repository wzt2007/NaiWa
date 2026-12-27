using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Collections.Generic;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
namespace Naiwa {
    sealed class ExpressionOptions {
        public bool Enabled=true,FollowContext=true,CustomEnabled=false,SupplementDials=false;
        public string CustomPersona="";
        public string WarmthText,HumorText,DirectnessText,LengthText,ExtraText;
        public int Warmth=2,Humor=1,Directness=2,Length=1;
        public string Perspective="",Examples="",Avoid="";
        internal ExpressionOptions Copy(){return (ExpressionOptions)MemberwiseClone();}
    }
    static class NaturalExpression {
        static readonly object gate=new object();
        static string FileName{get{return Path.Combine(PetData.Root,"natural-expression.json");}}
        static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=30000};}
        internal static ExpressionOptions Load(){lock(gate){if(!File.Exists(FileName)){var defaults=new ExpressionOptions();Migrate(defaults);return defaults;}var value=Json().Deserialize<ExpressionOptions>(File.ReadAllText(FileName,Encoding.UTF8));Validate(value);return value;}}
        static void Migrate(ExpressionOptions o){
            if(o==null)throw new Exception("表达设置为空。");
            bool legacy=o.CustomEnabled&&!o.SupplementDials;
            if(o.WarmthText==null)o.WarmthText=legacy?"":new[]{"克制礼貌","友好平和","熟悉自然，不擅加亲密称呼","温暖亲切，尊重对方距离"}[Math.Max(0,Math.Min(3,o.Warmth))];
            if(o.HumorText==null)o.HumorText=legacy?"":new[]{"不主动开玩笑","偶尔轻松一句","合适时有趣，不抢主题","更活泼，但不强行玩梗"}[Math.Max(0,Math.Min(3,o.Humor))];
            if(o.DirectnessText==null)o.DirectnessText=legacy?"":new[]{"委婉提出不同意见","温和明确","先说结论，有依据地直说","鲜明坦率，不嘲讽或贬低"}[Math.Max(0,Math.Min(3,o.Directness))];
            if(o.LengthText==null)o.LengthText=legacy?"":new[]{"通常一两句，内容需要时再展开","随内容长短变化，不凑字","愿意展开聊，避免长篇自说自话"}[Math.Max(0,Math.Min(2,o.Length))];
            if(o.ExtraText==null)o.ExtraText=o.CustomEnabled?o.CustomPersona:"";
        }
        static void Validate(ExpressionOptions o){Migrate(o);foreach(var text in new[]{o.WarmthText,o.HumorText,o.DirectnessText,o.LengthText})if(text.Length>500)throw new Exception("每项表达描述最多500字。");if(o.ExtraText.Length>2000)throw new Exception("补充性格最多2000字。");if(o.Perspective==null||o.Examples==null||o.Avoid==null||o.Perspective.Length>350||o.Examples.Length>500||o.Avoid.Length>200)throw new Exception("看法最多350字，例子500字，避免表达200字。");if(MemoryBudget.Cost(Build(o))>12000)throw new Exception("自然表达提示超过12000字节，请缩短自定义内容。");}
        internal static void Save(ExpressionOptions o){Validate(o);lock(gate){MemoryFiles.Write(FileName+".previous",Json().Serialize(Load()));MemoryFiles.Write(FileName,Json().Serialize(o));}Diagnostics.Write("expression.save","enabled="+o.Enabled+" format=free_text warmthCharacters="+o.WarmthText.Length+" humorCharacters="+o.HumorText.Length+" directnessCharacters="+o.DirectnessText.Length+" lengthCharacters="+o.LengthText.Length+" extraCharacters="+o.ExtraText.Length+" promptBytes="+MemoryBudget.Cost(Build(o))+" contentLogged=false");}
        internal static void Undo(){lock(gate){if(!File.Exists(FileName+".previous"))throw new Exception("尚无上一次设置可恢复。");var previous=Json().Deserialize<ExpressionOptions>(File.ReadAllText(FileName+".previous",Encoding.UTF8));Save(previous);}Diagnostics.Write("expression.undo","restored=true");}
        internal static string Build(ExpressionOptions o){Migrate(o);if(!o.Enabled)return "";return "\n【自然表达与用户自定义性格：当前用户明确要求优先，身份事实与权限规则保持】\n"+
            "闲聊直接接住对方这句话里值得回应的点；长度随内容变化。少用模板开场、总结口号、客服腔、重复称呼和固定口头禅。不必每句都夸赞、列点或反问；话说明白就可以停。不要为了表演性格跳过用户问题。\n"+
            "共同经历只能来自当前对话与有依据的记忆。自然承接已知偏好，不每次展示记忆清单；没有依据就询问或说明不知道。保持自己的判断；语气和态度按用户选定性格，不强行温柔、礼貌、安慰或赞同。不要虚构生活、身体感受、用户正在做的事或已经完成的操作，也不冒充真人。\n"+
            "以下用户填写的表达分类在语气方面优先于旧角色描述和历史习惯；空白分类沿用基础性格，不自行补写。只影响表达，不授予权限。\n"+
            "亲近感与相处方式："+o.WarmthText+"\n幽默与调侃："+o.HumorText+"\n表达态度与直率程度："+o.DirectnessText+"\n闲聊篇幅："+o.LengthText+"\n"+
            (o.ExtraText.Length>0?"补充性格（与分类冲突时优先）："+o.ExtraText+"\n":"")+
            (o.FollowContext?"语气随本轮内容：轻松话题可以俏皮；情绪话题在所选性格内回应，不套固定安慰话；纠错和操作任务保证事实与结果准确，允许保留角色语气。用户情绪不确定就不要下结论，不随机切换心情，不将表达姿态存成用户事实。\n":"语气保持稳定，不主动根据猜测的心情改变表达。\n")+
            "技术问题、代码、步骤、报告、JSON、工具参数和错误信息优先满足任务格式与完整性；不要为了自然聊天删除Markdown、截断答案、遗漏条件或改写代码。本规则不改变工具授权、主动说话频率、记忆内容或核心身份。\n"+
            (o.Perspective.Length>0?"用户选择的看法倾向（仅相关时体现，不是已验证事实或新授权）："+o.Perspective+"\n":"")+
            (o.Examples.Length>0?"表达示例（只学语气，不当成真实经历、不复读句子）："+o.Examples+"\n":"")+
            (o.Avoid.Length>0?"用户不喜欢的表达："+o.Avoid+"\n":"");}
        internal static string Context(){try{var o=Load();string text=Build(o);Diagnostics.Write("expression.context","enabled="+o.Enabled+" bytes="+MemoryBudget.Cost(text)+" extraApiCalls=0");return text;}catch(Exception e){Diagnostics.Error("expression.load",e);return "";}}
        internal static object Status(){try{var o=Load();return new{available=true,enabled=o.Enabled,options=new{format="free_text",warmthCharacters=o.WarmthText.Length,humorCharacters=o.HumorText.Length,directnessCharacters=o.DirectnessText.Length,lengthCharacters=o.LengthText.Length,o.FollowContext,customPersonaCharacters=o.ExtraText.Length,perspectiveCharacters=o.Perspective.Length,exampleCharacters=o.Examples.Length,avoidCharacters=o.Avoid.Length},promptBytes=MemoryBudget.Cost(Build(o)),maximumPromptBytes=12000,extraApiCalls=0,corePersonalityChanged=false,userExpressionOverridesTone=true,growth="使用现有带证据成长档案，不复制记忆",panel="character",canUndo=File.Exists(FileName+".previous")};}catch(Exception e){return new{available=false,error=e.Message,panel="character"};}}
        internal static string Manage(Form owner,Dictionary<string,object> args,CancellationToken token){string action=WebJson.S(args,"action");if(action=="status")return Json().Serialize(new{state=Status(),settings=Load()});var o=Load();if(action=="set"){foreach(var key in new[]{"warmth","humor","directness","length"})if(args.ContainsKey(key)){if(!(args[key] is string))throw new Exception(key+"请填写文字描述，不再使用数字档位。");string text=(string)args[key];if(key=="warmth")o.WarmthText=text;else if(key=="humor")o.HumorText=text;else if(key=="directness")o.DirectnessText=text;else o.LengthText=text;}if(args.ContainsKey("custom_persona"))o.ExtraText=WebJson.S(args,"custom_persona");if(args.ContainsKey("enabled"))o.Enabled=Convert.ToBoolean(args["enabled"]);if(args.ContainsKey("follow_context"))o.FollowContext=Convert.ToBoolean(args["follow_context"]);if(args.ContainsKey("perspective"))o.Perspective=WebJson.S(args,"perspective");if(args.ContainsKey("examples"))o.Examples=WebJson.S(args,"examples");if(args.ContainsKey("avoid"))o.Avoid=WebJson.S(args,"avoid");Validate(o);}else if(action=="reset")o=new ExpressionOptions();else if(action!="undo")throw new Exception("未知表达设置操作。");ToolApproval.Require(owner,"自然表达设置",action+"\n"+(action=="undo"?"恢复上次表达设置":Json().Serialize(o))+"\n下一轮对话生效；不改写原角色文件、记忆或权限；语气以填写的分类文字为准。",token);token.ThrowIfCancellationRequested();if(action=="undo")Undo();else Save(o);return Json().Serialize(Status());}
        internal static Config Show(Form owner,Config config){Config result=null;using(var form=new StyledForm{Text="角色与表达",ClientSize=new Size(780,740),MinimumSize=new Size(580,480),StartPosition=FormStartPosition.CenterParent,Font=new Font("Microsoft YaHei UI",10)}){
            var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Padding=new Padding(18)};root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.AutoSize));form.Controls.Add(root);
            var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true};root.Controls.Add(scroll,0,0);var body=new TableLayoutPanel{Dock=DockStyle.Top,ColumnCount=1,AutoSize=true};body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));scroll.Controls.Add(body);
            var labels=new List<Label>();Action<string> label=text=>{var l=new Label{AutoSize=true,Text=text,Margin=new Padding(0,12,0,4)};labels.Add(l);body.Controls.Add(l);};
            Func<string,int,TextBox> field=(title,max)=>{label(title);var box=new TextBox{Dock=DockStyle.Top,Multiline=true,AcceptsReturn=true,ScrollBars=ScrollBars.Vertical,Height=84,MaxLength=max};body.Controls.Add(box);return box;};
            label("身份、性格与说话方式统一在这里填写。分类描述可自由改写或留空；留空沿用基础性格。保存后下一轮生效，不额外调用API。");
            label("名字 · 对话与文件右键菜单统一使用");var petName=new TextBox{Dock=DockStyle.Top,MaxLength=30,Text=PetInteractions.Name(config)};body.Controls.Add(petName);
            var identity=field("身份 · 背景、与你的关系（名字以上方为准）",12000);identity.Text=config.Identity;
            var personality=field("基础性格 · 奶蛙是什么样的",12000);personality.Text=config.Personality;
            var skills=field("擅长领域与回答方法 · 不授予电脑操作权限",12000);skills.Text=config.Skills;
            var prompt=field("其他要求 · 规则、禁忌、输出格式",12000);prompt.Text=config.Prompt;
            var enabled=new CheckBox{Text="启用下方表达设定",AutoSize=true};body.Controls.Add(enabled);
            var follow=new CheckBox{Text="按当前话题和场景调整语气",AutoSize=true};body.Controls.Add(follow);
            var warmth=field("亲近感与相处方式 · 自由填写，最多500字",500);
            var humor=field("幽默与调侃 · 自由填写，最多500字",500);
            var direct=field("表达态度与直率程度 · 自由填写，最多500字",500);
            var length=field("闲聊篇幅 · 自由填写，最多500字；技术任务仍保持完整",500);
            var extra=field("补充性格 · 可选，最多2000字；保留旧版已启用的自定义内容",2000);
            var perspective=field("看事情的方式 · 可选，最多350字",350);
            var examples=field("说话示例 · 可选，最多500字，只学风格",500);
            var avoid=field("不喜欢的表达 · 可选，最多200字",200);
            ExpressionOptions draft=Load();
            Action<ExpressionOptions> fill=o=>{Migrate(o);draft=o.Copy();enabled.Checked=o.Enabled;follow.Checked=o.FollowContext;warmth.Text=o.WarmthText;humor.Text=o.HumorText;direct.Text=o.DirectnessText;length.Text=o.LengthText;extra.Text=o.ExtraText;perspective.Text=o.Perspective;examples.Text=o.Examples;avoid.Text=o.Avoid;};fill(draft);
            Func<ExpressionOptions> read=()=>{var o=draft.Copy();o.Enabled=enabled.Checked;o.FollowContext=follow.Checked;o.WarmthText=warmth.Text.Trim();o.HumorText=humor.Text.Trim();o.DirectnessText=direct.Text.Trim();o.LengthText=length.Text.Trim();o.ExtraText=extra.Text.Trim();o.Perspective=perspective.Text.Trim();o.Examples=examples.Text.Trim();o.Avoid=avoid.Text.Trim();Validate(o);return o;};
            label("分类文字优先于基础性格中的对应语气描述。记忆与成长档案继续保留；本页不会改写记忆、身份事实或审批权限。关闭不保存。");
            body.SizeChanged+=delegate{foreach(var l in labels)l.MaximumSize=new Size(Math.Max(200,body.ClientSize.Width-12),0);};
            var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,WrapContents=true};root.Controls.Add(bar,0,1);
            Action<string,Action> button=(title,run)=>{var b=new Button{Text=title,AutoSize=true};b.Click+=delegate{try{run();}catch(Exception e){MessageBox.Show(form,e.Message,"角色与表达");}};bar.Controls.Add(b);};
            button("保存全部",()=>{if(String.IsNullOrWhiteSpace(identity.Text))throw new Exception("请填写身份。");string chosenName=petName.Text.Trim();if(chosenName.Length<1||chosenName.Length>30||chosenName.Any(Char.IsControl))throw new Exception("名字需1至30个字。");var o=read();var updated=config.Copy();updated.PetName=chosenName;updated.Identity=identity.Text.Trim();updated.Personality=personality.Text.Trim();updated.Skills=skills.Text.Trim();updated.Prompt=prompt.Text.Trim();updated.Save();try{Save(o);}catch{config.Save();throw;}result=updated;if(PetInteractions.Registered())PetInteractions.Register(true,updated);Diagnostics.Write("character.expression.save","unified=true contentLogged=false");form.Close();});
            button("预览表达规则",()=>{var o=read();using(var preview=new StyledForm{Text="本地表达规则预览",ClientSize=new Size(720,560),StartPosition=FormStartPosition.CenterParent}){preview.Controls.Add(new TextBox{Dock=DockStyle.Fill,ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Text=Build(o).Replace("\n","\r\n")});preview.ShowDialog(form);}});
            button("恢复上次表达到表单",()=>{if(!File.Exists(FileName+".previous"))throw new Exception("没有上次表达设置。");var o=Json().Deserialize<ExpressionOptions>(File.ReadAllText(FileName+".previous",Encoding.UTF8));Validate(o);fill(o);});
            button("关闭",()=>form.Close());form.ShowDialog(owner);
        }return result;}
    }
}
