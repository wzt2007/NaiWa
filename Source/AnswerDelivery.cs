using System;using System.Collections.Generic;using System.Linq;using System.Text;using System.Text.RegularExpressions;
namespace Naiwa {
 static class AnswerDelivery {
  public const string Rule="【结果交付】正式回答必须直接给用户所需结果。工具输出、处理过程不是已经发给用户的正文。要清单就列清单，不用‘如上/已经发过’代替结果。用户指出遗漏时先核对并补发，复用已有结果，不重新执行有副作用的操作。调用工具前后的面向用户文字都属于正文，工具代码/参数/内部核对说明只写入工具通道。不要在正文展示内部推理。用户要求的代码正常给出。只有watch_task或真实命令会话已登记通知，才能承诺后台回报；普通查询在当前轮查完并交付，不说完‘等我’就结束。";
  public static string Separate(string text,Action<string> process){
   if(String.IsNullOrEmpty(text))return text??"";
   // Only explicit protocol markers outside code fences; never guess from prose or remove requested code.
   var result=new StringBuilder();bool fence=false,thinking=false;var hidden=new StringBuilder();
   foreach(string line in Regex.Split(text,"(?<=\\n)")){if(!thinking&&line.TrimStart().StartsWith("```")){fence=!fence;result.Append(line);continue;}if(fence){result.Append(line);continue;}int pos=0;while(pos<line.Length){string marker=thinking?"</think>":"<think>";int at=line.IndexOf(marker,pos,StringComparison.OrdinalIgnoreCase);if(at<0){(thinking?hidden:result).Append(line.Substring(pos));break;}(thinking?hidden:result).Append(line.Substring(pos,at-pos));pos=at+marker.Length;thinking=!thinking;}}
   if(hidden.Length>0&&process!=null)process(hidden.ToString());return result.ToString();
  }
  public static string Problem(string goal,string answer,string delivered,bool hasWatch,bool usedTools){
   string all=(delivered??"")+answer;
   if(String.IsNullOrWhiteSpace(all))return "没有给出正式结果，请直接回答用户原问题；没有结果则明确失败原因。";
   if(!hasWatch&&Regex.IsMatch(answer??"",@"(等我|稍后|查完|完成后|跑完).{0,18}(回复你|告诉你|通知你|给你|发给你)|我先去查"))return "没有建立后台任务或通知。请现在继续完成查询并给出结果；无法执行就如实说明，不承诺结束本轮后自动工作。";
   if(usedTools&&!Regex.IsMatch(goal??"",@"代码|脚本|源码|原始|日志|命令|配置|SQL|JSON|code|script",RegexOptions.IgnoreCase)&&Regex.IsMatch(answer??"",@"(?is)^\s*(?:```(?:powershell|ps1|json|xml|shell|bash)[^\n]*\n[\s\S]*```|\{\s*""(?:receipt_id|session_id|tool_calls|exit_code)""[\s\S]*\}|退出码[：:][\s\S]*标准输出[：:][\s\S]*)\s*$"))return "用户要的是操作结果，不是脚本、回执或原始日志。请依据已有工具结果直接给出清单或结论；不能重复执行。";
   if(usedTools&&Regex.IsMatch(answer??"",@"(清单|列表).{0,12}(上面|上条|上一条|照旧)|上[面条].{0,12}(清单|列表)")&&!Regex.IsMatch(delivered??"",@"(?m)^\s*(?:[-*•]|\d+[.、])\s*\S"))return "用户尚未收到清单。请从真实工具结果整理出具体项目，直接列在正文；不要说‘上面那些’。";
   return "";
  }
 }
}
