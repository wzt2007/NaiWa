using System;using System.Text;
namespace Naiwa {
 // Incremental protocol marker handling. Literal markers in fenced code remain ordinary answer text.
 sealed class TaggedReply {
  readonly Action<string> answer,process;readonly StringBuilder pending=new StringBuilder();bool hidden,fenced;public int AnswerCharacters;
  public TaggedReply(Action<string> answer,Action<string> process){this.answer=answer;this.process=process;}
  public void Push(string text){pending.Append(text);Drain(false);}
  public void Complete(){Drain(true);}
  void Drain(bool end){var shown=new StringBuilder();var thought=new StringBuilder();Action flush=()=>{if(thought.Length>0){if(process!=null)process(thought.ToString());thought.Clear();}if(shown.Length>0){AnswerCharacters+=shown.Length;if(answer!=null)answer(shown.ToString());shown.Clear();}};
   while(pending.Length>0){string s=pending.ToString();string tag=hidden?"</think>":"<think>";
    if(!fenced&&s.StartsWith(tag,StringComparison.OrdinalIgnoreCase)){flush();pending.Remove(0,tag.Length);hidden=!hidden;continue;}
    if(!hidden&&s.StartsWith("```",StringComparison.Ordinal)){fenced=!fenced;shown.Append("```");pending.Remove(0,3);continue;}
    if(!end&&((!fenced&&tag.StartsWith(s,StringComparison.OrdinalIgnoreCase))||(!hidden&&"```".StartsWith(s,StringComparison.Ordinal))))break;
    (hidden?thought:shown).Append(pending[0]);pending.Remove(0,1);
   }flush();
  }
 }
}
