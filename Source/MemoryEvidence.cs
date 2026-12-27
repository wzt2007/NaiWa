using System.Text.RegularExpressions;
namespace Naiwa {
 static class MemoryEvidence {
  public static bool NonPersonal(string text){return Regex.IsMatch(text??"","角色扮演|请扮演|我们来扮演|假设我是|假如我是|在故事里|小说中的|剧本中的|设定里|仅本轮|只在这轮|只在本次|(?i:role.?play|in this fictional|pretend that I)");}
 }
}
