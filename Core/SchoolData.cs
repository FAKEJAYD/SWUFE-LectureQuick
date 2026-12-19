using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LectureQuick;

public sealed class SchoolError(string type, string message, long delayMs=0) : Exception(message)
{
    public string Kind {get;}=type;
    public long DelayMs {get;}=delayMs;
}

public sealed record PageResult(int Total, IReadOnlyList<Lecture> Rows);

public static class SchoolData
{
    public static SchoolError Invalid()=>new("format","学校返回的名单不完整或格式变化，已停止提交");
    static string Str(JsonElement e,string key)
    {
        if(!e.TryGetProperty(key,out var v))return "";
        return v.ValueKind is JsonValueKind.String or JsonValueKind.Number ? v.ToString().Trim():"";
    }
    static int Number(JsonElement e,string name)
        =>int.TryParse(Str(e,name),NumberStyles.None,CultureInfo.InvariantCulture,out int i)?i:throw Invalid();
    static long ParseTime(string value)
    {
        if(!DateTime.TryParseExact(value,["yyyy-MM-dd HH:mm:ss","yyyy-MM-dd HH:mm","yyyy-MM-dd'T'HH:mm:ss","yyyy-MM-dd'T'HH:mm","yyyy-MM-dd'T'HH:mm:ss'+08:00'"],
          CultureInfo.InvariantCulture,DateTimeStyles.None,out var dt))return 0;
        return new DateTimeOffset(dt,Bjt.Zone).ToUnixTimeMilliseconds();
    }
    static string Bound(string value,int n)=>value[..Math.Min(n,value.Length)];
    static void Guard(JsonElement root)
    {
        if(root.ValueKind!=JsonValueKind.Object||!root.TryGetProperty("success",out var flag)||
           flag.ValueKind is not (JsonValueKind.True or JsonValueKind.False))throw Invalid();
        if(flag.GetBoolean())return;
        string message=Str(root,"message");
        if(Regex.IsMatch(message,"未登录|请.{0,5}登录|登录.{0,4}(失效|过期)|token.{0,4}(失效|过期)|认证失效",RegexOptions.IgnoreCase))
            throw new SchoolError("expired","学校登录状态已失效");
        if(Regex.IsMatch(message,"频繁|频率限制|操作过快|访问过快"))throw new SchoolError("limited","学校要求降低频率");
    }
    public static PageResult ReadPage(string json,bool personal,int page)
    {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;Guard(root);
        if(!root.GetProperty("success").GetBoolean())throw new SchoolError("server","学校未允许查询名单");
        if(!root.TryGetProperty("result",out var body)||body.ValueKind!=JsonValueKind.Object ||
           !body.TryGetProperty("records",out var rows)||rows.ValueKind!=JsonValueKind.Array)throw Invalid();
        int total=Number(body,"total");
        if(total>10000 ||(Str(body,"current")!=""&&Number(body,"current")!=page))throw Invalid();
        var output=new List<Lecture>();
        foreach(var row in rows.EnumerateArray())
        {
            if(row.ValueKind!=JsonValueKind.Object)throw Invalid();
            var id=Str(row,personal?"xsjzId":"id");
            var title=Str(row,personal?"jzmc":"mc");
            if(!Regex.IsMatch(id,"^[a-zA-Z0-9_-]{1,100}$")||title.Length==0)throw Invalid();
            var start=ParseTime(Str(row,"jzsjks"));var end=ParseTime(Str(row,"jzsjjs"));
            var venue=Str(row,"jzdd");
            bool online=Str(row,"jzxs")=="2"||Str(row,"jzxs_dictText").Contains("线上")||venue.Contains("线上");
            var campus=online?"线上":venue.Contains("光华")?"光华":venue.Contains("柳林")?"柳林":"";
            int? seats=null;
            if(int.TryParse(Str(row,"remainingSeats"),out var remaining)&&remaining>=0)seats=remaining;
            var allowed=!row.TryGetProperty("canApply",out var can)||can.ValueKind!=JsonValueKind.False;
            output.Add(new(id,Bound(title,240),start,end,online?"线上":Bound(venue,140),campus,seats,allowed,
                       personal && (Str(row,"sfqd_dictText")=="是"||Str(row,"sfqd")=="1")));
        }
        return new(total,output);
    }
    public static bool Append(List<Lecture> all,PageResult page,ref int? total)
    {
        total??=page.Total;
        all.AddRange(page.Rows);
        if(total!=page.Total||all.Count>total||all.DistinctBy(x=>x.Id).Count()!=all.Count||
          (page.Rows.Count==0&&all.Count<total))throw Invalid();
        return all.Count==total;
    }
    public static Receipt ReadReceipt(string json)
    {
        using var doc=JsonDocument.Parse(json);var root=doc.RootElement;Guard(root);
        if(root.GetProperty("success").GetBoolean())return new(Outcome.Accepted,"学校返回成功");
        string message=Str(root,"message");
        if(Regex.IsMatch(message,"已满|满员|名额已用完|人数已达上限|无剩余名额"))return new(Outcome.Full,"名额已满");
        if(Regex.IsMatch(message,"已报名|重复报名|已报过|已经报名"))return new(Outcome.Already,"学校提示已报名");
        if(Regex.IsMatch(message,"系统异常|超时|网络|服务器|稍后重试")||message=="")return new(Outcome.Unknown,"无法确认");
        var safe=Bound(Regex.Replace(message,@"https?://\S+|[A-Za-z0-9_@./=-]{7,}|[\r\n\t]","…"),100);
        return new(Outcome.Refused,safe);
    }
}
