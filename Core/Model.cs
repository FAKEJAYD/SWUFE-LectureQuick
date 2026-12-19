using System.Text.Json;
using System.Text.RegularExpressions;

namespace LectureQuick;

public static class Bjt
{
    public static readonly TimeSpan Zone = TimeSpan.FromHours(8);
    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public static DateTime Time(long milliseconds) => DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).ToOffset(Zone).DateTime;
    public static string Day(long ms) => Time(ms).ToString("yyyy-MM-dd");
    public static string Hm(long ms) => Time(ms).ToString("MM-dd HH:mm");
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 32 };
}

public record Lecture(string Id, string Title, long Start, long End, string Venue, string Campus,
                      int? Seats = null, bool CanApply = true, bool Attended = false);
public record Slot(int Day, int Start, int End);
public sealed record Rules(string[] Campuses, string Mode, string Lead, Slot[] Slots)
{
    public static Rules Default => new(["光华","柳林","线上"], "block", "hour", []);
    public bool Valid => Campuses is {Length: >0 and <=3} && Campuses.All(x => x is "光华" or "柳林" or "线上")
        && Mode is "allow" or "block" && Lead is "hour" or "tomorrow" && Slots is {Length: <= 1000}
        && (Mode == "block" || Slots.Length>0) && Slots.All(x => x != null && x.Day is >=0 and <7
                       && x.Start >=0 && x.End <= 1440 && x.Start < x.End);
}

public sealed class Filter
{
    readonly Rules rules;
    readonly bool[] allowed = new bool[7*1440];
    public Filter(Rules policy)
    {
        if(!policy.Valid) throw new ArgumentException("请检查校区和时间范围。");
        rules=policy;
        Array.Fill(allowed, policy.Mode=="block");
        foreach(var s in policy.Slots) Array.Fill(allowed, policy.Mode=="allow", s.Day*1440+s.Start,s.End-s.Start);
    }

    public string? Reject(Lecture row, long now)
    {
        if (!row.CanApply) return "学校未开放报名";
        if (row.Campus is "光华" or "柳林" or "线上" && !rules.Campuses.Contains(row.Campus)) return "不在所选校区或形式";
        if(row.Start<=now) return "讲座已开始";
        if(row.End <= row.Start || row.End-row.Start>7*86400000L) return "无法核实讲座时间";
        var start=Bjt.Time(row.Start);
        if(rules.Lead=="hour" && row.Start-now<3600000) return "距开讲不足 60 分钟";
        if(rules.Lead=="tomorrow" && start.Date<=Bjt.Time(now).Date) return "只报明天及以后";
        var first=(((int)start.DayOfWeek+6)%7)*1440 + start.Hour*60+start.Minute;
        var span=((row.End-1)/60000 - row.Start/60000)+1;
        for(int k=0;k<span;k++)
            if(!allowed[(first+k)%allowed.Length]) return rules.Mode=="allow"?"整场未落在允许时段内":"与不报时段重叠";
        return null;
    }
}

public sealed class Entry
{
    public required Lecture Row {get;set;}
    public string State {get;set;}="new";
    public string Reason {get;set;}="";
    public bool EverRegistered {get;set;}
    public bool Present {get;set;}
    public bool Reopened {get;set;}
    public int Retries {get;set;}
    public long FullSince {get;set;}
    public string? Attempt {get;set;}
    public long LastTry {get;set;}
    public long SeenAt {get;set;}
    public long DispatchMs {get;set;}=-1;
    public bool OnHold => State is "pending" or "unknown" or "sending";
}
public sealed record LogItem(long At,string Kind,string Message,string? Id=null,string? Title=null);
public sealed class Totals
{
    public string Date {get;set;}="";
    public int Checks {get;set;}
    public int Found {get;set;}
    public int Tried {get;set;}
    public int Confirmed {get;set;}
}
public sealed class Profile
{
    public string Account {get;set;}="";
    public Rules Rules {get;set;}=Rules.Default;
    public bool Approved {get;set;}
    public bool SetupPending {get;set;}
    public bool Running {get;set;}
    public long RetryAfter {get;set;}
    public bool LoginTried {get;set;}
    public int LoginStages {get;set;}
    public long LastLoginAttempt {get;set;}
    public bool AllowSessionSwitch {get;set;}
    public int SessionSwitchStages {get;set;}
    public long Disconnected {get;set;}
    public long NextAlert {get;set;}
    public int Reminders {get;set;}
    public bool Warned {get;set;}
    public bool AuthWarned {get;set;}
    public Dictionary<string,Entry> Entries {get;set;}=new();
    public Totals Today {get;set;}=new();
}
public enum Outcome { Accepted, Full, Already, Refused, Unsent, Unknown }
public sealed record Receipt(Outcome Result,string Message);
public sealed record Work(string Id,string Attempt,long SnapshotAt);
public sealed record Notice(string Kind, string Content);
public sealed class DelayPolicy
{
    public int Interval { get; private set; }=1000;
    public int Failures {get; private set;}
    public void Success(long duration)
    {
        Failures=0;
        Interval=duration>900 ? (int)Math.Clamp(duration*2,1500,30000) : Math.Max(1000,(int)(Interval*0.8));
    }
    public long Failure(long now,bool limit=false,long retryMs=0)
    {
        Failures=Math.Min(10,Failures+1);
        Interval=limit?30000:Math.Min(30000,1000<<Failures);
        return now+Math.Max(retryMs,limit?Math.Min(900000,30000L<<Failures):Interval);
    }
}
