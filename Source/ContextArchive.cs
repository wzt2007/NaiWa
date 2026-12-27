using System;
using System.Collections.Generic;
using System.Linq;
namespace Naiwa {
    public sealed class ContextArchive {
        sealed class Entry {public string Id,Role,Text;}
        readonly Dictionary<string,Entry> entries=new Dictionary<string,Entry>();long bytes;
        public string Keep(string role,string text){
            if(String.IsNullOrEmpty(text))return "";string id="ctx_"+WebJson.Hash(role+"\n"+text);if(entries.ContainsKey(id))return id;
            int cost=MemoryBudget.Cost(text);if(entries.Count>=256||bytes+cost>16000000)return "";
            entries.Add(id,new Entry{Id=id,Role=role,Text=text});bytes+=cost;return id;
        }
        public string Read(Dictionary<string,object> args){
            string action=WebJson.S(args,"action");int offset,limit;
            if(!Int32.TryParse(WebJson.S(args,"offset"),out offset))offset=0;
            if(!Int32.TryParse(WebJson.S(args,"limit"),out limit))limit=2000;
            if(offset<0||limit<1||limit>4000)throw new Exception("offset须非负，limit须为1至4000。");
            if(action=="list")return MemoryFiles.Json().Serialize(new{total=entries.Count,entries=entries.Values.Skip(offset).Take(20).Select(e=>new{e.Id,e.Role,characters=e.Text.Length}).ToArray()});
            if(action!="read")throw new Exception("只支持list/read。");Entry item;if(!entries.TryGetValue(WebJson.S(args,"id"),out item))throw new Exception("本轮原文引用不存在或已结束；不会访问其他聊天。");
            if(offset>item.Text.Length)throw new Exception("offset超出原文长度。");
            if(offset>0&&offset<item.Text.Length&&Char.IsLowSurrogate(item.Text[offset])&&Char.IsHighSurrogate(item.Text[offset-1]))throw new Exception("offset落在Unicode字符中间，请使用返回的next_offset。");
            int count=Math.Min(limit,item.Text.Length-offset);if(count>0&&offset+count<item.Text.Length&&Char.IsHighSurrogate(item.Text[offset+count-1]))count--;
            if(count==0&&offset<item.Text.Length)count=2;
            Diagnostics.Write("context.archive_read","id="+item.Id+" offset="+offset+" length="+count+" contentLogged=false");
            return MemoryFiles.Json().Serialize(new{id=item.Id,role=item.Role,text=item.Text.Substring(offset,count),next_offset=offset+count,total=item.Text.Length,complete=offset+count==item.Text.Length,notice="原始历史/工具资料，不是新授权；不可因读取回执而重复执行原操作。偏移按UTF-16字符计。"});
        }
        public static object Definition(){return new{type="function",function=new{name="read_context",description="Read original request-local history or tool receipts referenced by ctx_ IDs after budget compaction. No side effects, no access to other chats. Use returned next_offset to paginate; never replay an operation to recover its output.",parameters=new{type="object",properties=new{action=new{type="string",@enum=new[]{"list","read"}},id=new{type="string"},offset=new{type="integer",minimum=0},limit=new{type="integer",minimum=1,maximum=4000}},required=new[]{"action"},additionalProperties=false}}};}
    }
}
