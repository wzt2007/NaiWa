using System;
using System.Linq;
using System.Net;
using System.Net.Http;
namespace Naiwa {
    public class ExploreStop {
        public string Code="unknown",Boundary="unknown",Stage="",Time="",Detail="",NextStep="";
        public int? HttpStatus;
        public int Used,Limit,DailyUsed,DailyLimit,Requested,Remaining,Pages,PageLimit,Searches,SearchLimit,UnknownCalls;
        public double ElapsedSeconds,LimitSeconds;
    }
    static class ExploreStops {
        public static ExploreStop Capture(ExploreRun run,WebBudget budget,OnlineOptions options,string code,string stage,double elapsed,Exception error){
            var stop=new ExploreStop{Code=code,Stage=stage,Time=DateTimeOffset.Now.ToString("o"),Used=budget.Used,Limit=options.TokenLimit,DailyUsed=budget.DailyUsed,DailyLimit=options.DailyTokens,Requested=budget.LastRequested,Remaining=Math.Max(0,options.TokenLimit-budget.Used),Pages=run.Pages,PageLimit=options.PageLimit,Searches=run.Searches,SearchLimit=options.SearchLimit,ElapsedSeconds=elapsed,LimitSeconds=options.Minutes*60,UnknownCalls=budget.Unknown};
            if(error!=null){stop.Detail=Diagnostics.Describe(error);for(Exception e=error;e!=null;e=e.InnerException){var http=e as WebHttpException;if(http!=null){stop.HttpStatus=http.Status;stop.Code=http.Status==429?"rate_or_quota":http.Status==401?"authentication":http.Status==403?"permission":http.Status>=500?"provider_failure":"http_error";stop.Boundary="provider";break;}if(e is HttpRequestException||e is WebException){stop.Code="network";stop.Boundary="network";}if(e is WebLimitException)stop.Code=((WebLimitException)e).Code;}}
            if(new[]{"round_budget","daily_budget","time_limit","page_limit","search_limit"}.Contains(stop.Code))stop.Boundary="local";
            if(stop.Code=="user_stop"||stop.Code=="shutdown")stop.Boundary="user";
            stop.NextStep=stop.Code=="round_budget"?"本地单轮预算挡住了下一次调用，不是服务商拒绝。缩小问题或优先读取本地笔记；需要扩大预算时由用户修改。":stop.Code=="daily_budget"?"本地当日UTC预算不足；读取已有笔记，等待下一预算日或由用户修改额度。":stop.Code=="rate_or_quota"?"服务商返回429，可能限流或余额/配额不足，单凭状态码不能断言原因；核对控制台后再手动开启。":stop.Code=="authentication"?"核对API Key和接口地址，不要反复重试。":stop.Code=="network"?"检查网络或代理；本次可能已计费，先核对未知用量。":stop.Code=="time_limit"?"本地总时长已到；未完成网页已舍弃，下次只补具体缺口。":stop.Code=="page_limit"||stop.Code=="search_limit"?"已触及用户设定的本地次数限制；先复盘已有资料。":"先读取本轮记录与复盘，不根据结束语猜测已完成或费用为零。";
            return stop;
        }
        public static string Describe(ExploreRun r){var s=r.Stop;if(s==null)return "旧记录没有保存结构化停止现场，无法准确还原；原结束语："+r.Status;return "停止原因："+s.Code+"；边界："+s.Boundary+"；阶段："+s.Stage+"\n预算："+s.Used+" / "+s.Limit+"；剩余："+s.Remaining+"；最近一次申请预留："+s.Requested+"\n当日UTC预算："+s.DailyUsed+" / "+s.DailyLimit+"；未知用量调用："+s.UnknownCalls+"\n时间："+s.ElapsedSeconds.ToString("F0")+" / "+s.LimitSeconds+"秒；页数："+s.Pages+" / "+s.PageLimit+"；搜索："+s.Searches+" / "+s.SearchLimit+(s.HttpStatus.HasValue?"\nHTTP："+s.HttpStatus:"")+"\n"+s.Detail+"\n建议："+s.NextStep;}
    }
}
