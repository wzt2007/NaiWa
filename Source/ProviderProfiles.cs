using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
namespace Naiwa {
    sealed class ProviderProfile {
        public bool Tools=true,Streaming=true;public string NativeSearch="unknown",Images="unknown",Reasoning="provider",OutputField="max_tokens";
        public int ContextTokens,OutputTokens,ThinkingBudget=2048,ToolRounds=20;
    }
    static class ProviderProfiles {
        static readonly object gate=new object();static readonly string path=Path.Combine(PetData.Root,"provider-profiles.json");
        static Dictionary<string,ProviderProfile> profiles;static string loadError="";static readonly HashSet<string> observed=new HashSet<string>();
        public static string Key(Config c){return WebJson.Hash(c.Provider+"|"+c.Endpoint().AbsoluteUri+"|"+c.Model);}
        static void Load(){if(profiles!=null)return;try{profiles=File.Exists(path)?MemoryFiles.Json().Deserialize<Dictionary<string,ProviderProfile>>(File.ReadAllText(path,Encoding.UTF8)):new Dictionary<string,ProviderProfile>();if(profiles==null)throw new Exception("配置为空");}catch(Exception e){profiles=new Dictionary<string,ProviderProfile>();loadError="接口能力配置读取失败，原文件保留："+e.GetType().Name;Diagnostics.Write("api.profile_load","failed=true");}}
        public static ProviderProfile Get(Config c){lock(gate){Load();ProviderProfile value;if(profiles.TryGetValue(Key(c),out value)&&value!=null)return MemoryFiles.Json().Deserialize<ProviderProfile>(MemoryFiles.Json().Serialize(value));return new ProviderProfile{Reasoning=c.Provider=="deepseek"?"off":"provider"};}}
        public static void Observed(Config c,bool tools){lock(gate)observed.Add(Key(c)+(tools?":tools":":text"));}
        public static object Status(Config c){var p=Get(c);lock(gate)return new{protocol=c.Provider,model=c.Model,profileKey=Key(c),toolsConfigured=p.Tools,toolsObservedThisSession=observed.Contains(Key(c)+":tools"),responseObservedThisSession=observed.Contains(Key(c)+":text"),streaming=p.Streaming&&c.Provider!="responses",images=p.Images,nativeSearch=p.NativeSearch,reasoning=p.Reasoning,contextTokens=p.ContextTokens==0?c.Memory.ContextTokens:p.ContextTokens,outputTokens=p.OutputTokens==0?c.Memory.OutputReserveTokens:p.OutputTokens,toolRounds=p.ToolRounds,loadNotice=loadError,notice="配置或协议支持不代表该地址/模型已实测；未知兼容接口按服务商文档填写。不自动付费探测，不静默重试写操作。"};}
        public static void Show(Form owner,Config c){var p=Get(c);using(var f=new StyledForm{Text="当前接口与模型 · 能力配置",ClientSize=new Size(780,700),MinimumSize=new Size(650,550),StartPosition=FormStartPosition.CenterParent,Font=new Font("Microsoft YaHei UI",10)}){
            var panel=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,AutoScroll=true,Padding=new Padding(18)};
            panel.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(700,0),Text=c.Provider+" / "+c.Model+"\n配置只作用于当前地址、协议和模型。未知能力需按服务商文档填写，保存不会调用API。"});
            var tools=new CheckBox{Text="支持函数工具调用（关闭后只能文字回答）",Checked=p.Tools,AutoSize=true};var stream=new CheckBox{Text="支持流式文字回复",Checked=p.Streaming&&c.Provider!="responses",Enabled=c.Provider!="responses",AutoSize=true};panel.Controls.Add(tools);panel.Controls.Add(stream);
            Func<string,string[],string,ComboBox> choice=(label,values,selected)=>{panel.Controls.Add(new Label{Text=label,AutoSize=true});var x=new ComboBox{Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList};x.Items.AddRange(values);x.SelectedItem=selected;if(x.SelectedIndex<0)x.SelectedIndex=0;panel.Controls.Add(x);return x;};
            var images=choice("图片能力：unknown=未确认，yes=支持，no=不支持",new[]{"unknown","yes","no"},p.Images);
            var search=choice("服务商原生联网搜索：unknown=未确认，yes=按文档确认支持，no=不支持；与MCP搜索独立",new[]{"unknown","yes","no"},p.NativeSearch);
            string[] reasoning=c.Provider=="responses"?new[]{"provider","openai-low","openai-medium","openai-high"}:c.Provider=="anthropic"?new[]{"provider","off","claude-adaptive","claude-budget"}:c.Provider=="gemini"?new[]{"provider","gemini-budget","gemini-low","gemini-high"}:c.Provider=="qwen"?new[]{"provider","qwen-on","qwen-off"}:c.Provider=="deepseek"?new[]{"provider","off","deepseek"}:new[]{"provider","openai-low","openai-medium","openai-high","deepseek","deepseek-off"};
            var thinking=choice("推理参数：provider=服务商默认；其余仅用于明确支持的模型",reasoning,p.Reasoning);
            var output=choice("输出上限字段（Responses固定max_output_tokens；Claude/Gemini按原生协议转换）",new[]{"max_tokens","max_completion_tokens"},p.OutputField);output.Enabled=c.Provider!="responses";
            Func<string,int,int,int,NumericUpDown> num=(label,value,min,max)=>{panel.Controls.Add(new Label{Text=label,AutoSize=true});var n=new NumericUpDown{Minimum=min,Maximum=max,Value=Math.Max(min,Math.Min(max,value)),Dock=DockStyle.Top};panel.Controls.Add(n);return n;};
            var context=num("模型上下文上限（0沿用记忆设置；填写服务商实际值）",p.ContextTokens,0,2000000);var reserve=num("输出预算（0沿用记忆设置）",p.OutputTokens,0,32768);var budget=num("显式思考预算（Claude/Gemini budget模式使用）",p.ThinkingBudget,1024,30000);var rounds=num("每轮任务工具交互上限（不是必须用完的次数）",p.ToolRounds,1,60);
            panel.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(700,0),Text="未确认能力不冒充已支持。启用思考可能增加费用；不支持的参数会明确报错，不自动换协议重发。图片未知时由接口返回实际结果。工具运行使用完整非流式结果，避免执行半截参数。"});
            var buttons=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true};var save=new Button{Text="保存当前模型配置",AutoSize=true};buttons.Controls.Add(save);save.Click+=delegate{try{lock(gate){if(loadError.Length>0)throw new Exception(loadError);var value=new ProviderProfile{Tools=tools.Checked,Streaming=stream.Checked,Images=Convert.ToString(images.SelectedItem),NativeSearch=Convert.ToString(search.SelectedItem),Reasoning=Convert.ToString(thinking.SelectedItem),OutputField=Convert.ToString(output.SelectedItem),ContextTokens=(int)context.Value,OutputTokens=(int)reserve.Value,ThinkingBudget=(int)budget.Value,ToolRounds=(int)rounds.Value};int window=value.ContextTokens==0?c.Memory.ContextTokens:value.ContextTokens,answer=value.OutputTokens==0?c.Memory.OutputReserveTokens:value.OutputTokens;if(window<8192||answer<1024||answer+4096>=window)throw new Exception("上下文至少8192，输出至少1024，且需保留4096以上输入空间");if(value.Reasoning=="claude-budget"&&value.ThinkingBudget>=answer)throw new Exception("Claude思考预算必须小于输出预算");var next=new Dictionary<string,ProviderProfile>(profiles);next[Key(c)]=value;Directory.CreateDirectory(Path.GetDirectoryName(path));string tmp=path+".tmp";File.WriteAllText(tmp,MemoryFiles.Json().Serialize(next),new UTF8Encoding(false));if(File.Exists(path))File.Replace(tmp,path,path+".bak");else File.Move(tmp,path);profiles=next;}Diagnostics.Write("api.profile","saved=true protocol="+c.Provider+" model="+c.Model);f.Close();}catch(Exception e){MessageBox.Show(f,e.Message);}};f.Controls.Add(panel);f.Controls.Add(buttons);f.ShowDialog(owner);
        }}
    }
}
