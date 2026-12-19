namespace LectureQuick;

// All mutations run on a single owner thread. A send reservation is committed
// before the page is asked to act. Only proven "never invoked" may release it.
public sealed class MonitorEngine
{
    static readonly long[] Backfill = [60000,300000,900000];
    readonly Store db;
    readonly List<LogItem> changes=[];
    readonly List<Notice> notices=[];
    public readonly List<LogItem> Recent;
    public readonly Queue<int> Intervals=new(), Latencies=new();
    public Profile Data {get;}
    public Filter Conditions {get;private set;}
    public long LastList {get;private set;}
    public long LastPersonal {get;private set;}
    public long HealthySince {get;private set;}
    public string Issue {get;private set;}="";
    public string FailureKind {get;private set;}="";
    public long Revision {get;private set;}
    public bool HasPending => Data.Entries.Values.Any(x=>x.OnHold);
    public IReadOnlyList<Lecture> Visible {get;private set;}=[];
    public event Action<Notice>? Notify;
    long savedAt;
    bool connected,ready;
    public MonitorEngine(Store store,string? account=null)
    {
        db=store;Data=db.Load(account);
        Conditions=new(Data.Rules);Recent=db.Read(Data.Account);
        foreach(var e in Data.Entries.Values.Where(x=>x.State=="sending"))
            Mark(e,"unknown","重启后仅核对名单，未重复发送",Bjt.Now);
        if(changes.Count!=0)Save(Bjt.Now);
    }
    void CountDay(long now)
    {
        string day=Bjt.Day(now);
        if(Data.Today.Date!=day)Data.Today=new(){Date=day};
    }
    void Log(long now,string kind,string text,Lecture? row=null)
    {
        var item=new LogItem(now,kind,text,row?.Id,row?.Title);
        changes.Add(item); Recent.Insert(0,item);
        if(Recent.Count>250) Recent.RemoveAt(250);
        Revision++;
    }
    public void Save(long now)
    {
        db.Save(Data,changes);changes.Clear();savedAt=now;
        var batch=notices.ToArray();notices.Clear();
        foreach(var n in batch)Notify?.Invoke(n);
    }
    public void Note(long now,string kind,string detail)
    {
        Log(now,kind,detail); Save(now);
    }
    void Mark(Entry e,string state,string reason,long now)
    {
        if(e.State==state && e.Reason==reason)return;
        e.State=state;e.Reason=reason;Log(now,"booking",reason,e.Row);
    }
    public void Apply(Rules rules,long now,bool guided=false)
    {
        if(guided)Data.SetupPending=true;
        Conditions=new Filter(rules);Data.Rules=rules;Data.Approved=true;
        Data.Running=false;
        Note(now,"settings","已应用报名条件，等待开启");
    }
    public bool Start(long now)
    {
        if(!Data.Approved||!CanRead(now))return false;
        Data.SetupPending=false;Data.Running=true;Note(now,"settings","已开启自动报名");return true;
    }
    public void Pause(long now,string message="已暂停自动报名")
    {
        Data.Running=false;Note(now,"settings",message);
    }
    public void Exclude(string id,long now)
    {
        if(!Data.Entries.TryGetValue(id,out var e) || e.EverRegistered || e.OnHold)return;
        Mark(e,"excluded","已手动排除",now);Save(now);
    }
    public bool Same(string account,long now)
    {
        if(string.IsNullOrWhiteSpace(account))return false;
        if(account==Data.Account)return true;
        if(Data.Running)Pause(now,"账号发生变化，已暂停");
        Invalidate();return false;
    }
    public bool CanRead(long now)=>connected && ready && LastPersonal>0 && LastList>0 &&
        now>=LastPersonal && now-LastPersonal<=45000 && now>=LastList && now-LastList<=10000 &&
        now>=Data.RetryAfter && Data.Account.Length>0;
    public void Invalidate()
    {
        ready=connected=false;HealthySince=0;
    }
    public void Fault(string kind,string text,long now,long retryAfter=0)
    {
        Invalidate();
        if(FailureKind!=kind || Issue!=text) Log(now,"fault",text);
        FailureKind=kind;Issue=text;
        if(retryAfter>Data.RetryAfter)Data.RetryAfter=retryAfter;
        if(Data.Disconnected==0)Data.Disconnected=now;
        CheckAlert(now);
        if(changes.Count>0||retryAfter>0||now-savedAt>15000)Save(now);
    }
    public void CheckAlert(long now)
    {
        if(!Data.Running || Data.Disconnected==0 || connected)return;
        bool auth=FailureKind=="auth";
        bool urgent=auth&&!Data.AuthWarned;
        var elapsed=Math.Max(0,(now-Data.Disconnected)/1000);
        if(!urgent){
            if(!Data.Warned && elapsed<30)return;
            if(Data.Warned && now<(Data.NextAlert==0?Data.Disconnected+300000:Data.NextAlert))return;
        }
        bool reminder=Data.Warned && !urgent;
        if(reminder)Data.Reminders++;
        else Data.Reminders=0;
        Data.Warned=true;
        if(auth)Data.AuthWarned=true;
        // First follow-up after five minutes, the second ten minutes later, then hourly.
        Data.NextAlert=now+(Data.Reminders switch{0=>300000,1=>600000,_=>3600000});
        string reason=auth?Issue+"。请打开讲座快报的「学校窗口」处理。":Issue;
        notices.Add(new(reminder?"仍未恢复":auth?"需要登录":"监控中断",
            $"从 {Bjt.Hm(Data.Disconnected)} 起尚未取得新名单，已暂停提交。{reason}"));
        Save(now);
    }
    static void Push(Queue<int> queue,long n)
    {
        queue.Enqueue((int)Math.Clamp(n,0,int.MaxValue));if(queue.Count>180)queue.Dequeue();
    }
    public static int Percentile(Queue<int> series)
        =>series.Count==0 ? -1:series.Order().ElementAt((int)Math.Ceiling(series.Count*.95)-1);
    public void Roster(string account,IReadOnlyList<Lecture> rows,long now)
    {
        if(!Same(account,now))return;
        CountDay(now); LastPersonal=now;ready=true;
        var ids=rows.Select(x=>x.Id).ToHashSet();
        foreach(var e in Data.Entries.Values.Where(e=>e.EverRegistered && !ids.Contains(e.Row.Id)))
            if(e.State is "registered" or "attended")
                Mark(e,"removed","已从本人名单消失，不自动补报",now);
        foreach(var row in rows)
        {
            if(!Data.Entries.TryGetValue(row.Id,out var e))
                Data.Entries[row.Id]=e=new(){Row=row,SeenAt=now};
            bool first=e.OnHold && !e.EverRegistered;
            e.EverRegistered=true;e.Row=row;
            if(first){
                Data.Today.Confirmed++;
                Log(now,"verified","学校本人名单已确认",row);
                notices.Add(new("报名成功",$"{row.Title}\n{Bjt.Hm(row.Start)} 至 {Bjt.Hm(row.End)} · {row.Venue}"));
            }
            Mark(e,row.Attended?"attended":"registered",row.Attended?"学校显示已签到":"本人名单已登记",now);
        }
        if(changes.Count>0)Save(now);
    }
    public void List(string account,IReadOnlyList<Lecture> rows,long now)
    {
        if(!Same(account,now))return;
        CountDay(now); Data.Today.Checks++;
        if(LastList>0)Push(Intervals,now-LastList);
        LastList=now;Visible=rows;
        if(ready && now-LastPersonal<=45000 && now>=Data.RetryAfter)
        {
            if(!connected){
                HealthySince=now;
                if(Data.Disconnected!=0){
                    long seconds=Math.Max(0,now-Data.Disconnected)/1000;
                    Log(now,"recovery",$"已恢复，两份名单已核对 · 中断 {seconds} 秒");
                    if(Data.Warned || (Data.Running&&Data.LoginStages!=0))
                        notices.Add(new("连接已恢复",$"中断 {seconds} 秒后已核对本人名单和可报名列表。"+
                           (Data.Running?"自动报名已恢复。":"正在只读检查，自动报名仍暂停。")));
                }else Log(now,"health","已取得两份学校名单");
                Data.Disconnected=0;Data.LoginTried=false;Data.LoginStages=Data.SessionSwitchStages=0;Data.LastLoginAttempt=0;
                Data.AuthWarned=Data.Warned=false;Data.NextAlert=0;Data.Reminders=0;
            }
            connected=true;Issue=FailureKind="";
        }
        var ids=rows.Select(x=>x.Id).ToHashSet();
        foreach(var e in Data.Entries.Values.Where(e=>e.Present&&!ids.Contains(e.Row.Id)))
        {
            e.Present=false;
            if(e.State=="full")e.Reopened=true;
            if(e.State is "new" or "eligible" or "unsent" or "skipped")
                Mark(e,"gone","已离开可报名列表，未提交",now);
        }
        foreach(var row in rows)
        {
            if(!Data.Entries.TryGetValue(row.Id,out var e)){
                Data.Entries[row.Id]=e=new(){Row=row,SeenAt=now};
                Data.Today.Found++;Log(now,"found","首次发现",row);
            }
            if(e.EverRegistered)continue;
            if(e.State=="full" && row.CanApply && row.Seats!=0 &&
              (!e.Row.CanApply || e.Row.Seats==0 || row.Seats>e.Row.Seats || (e.Row.Seats==null && row.Seats>0)))e.Reopened=true;
            e.Present=true;e.Row=row;
            if(e.OnHold || e.State is "excluded" or "rejected") continue;
            if(e.State=="full")continue;
            var reject=Conditions.Reject(row,now);
            if(reject!=null)Mark(e,"skipped",reject,now);
            else if(row.Seats==0)Mark(e,"full","学校显示已满，等待余位",now);
            else if(e.State!="unsent")Mark(e,"eligible",row.Campus==""?"校区未标明，按条件可尝试":"符合报名条件",now);
        }
        if(changes.Count>0 || now-savedAt>=15000)Save(now);
    }
    public bool Eligible(Entry e,long now)
    {
        if(!Data.Running || !Data.Approved || !CanRead(now) || now-LastList>5000 ||
           !e.Present || e.EverRegistered || e.Row.Seats==0 || Conditions.Reject(e.Row,now)!=null)return false;
        if(e.State=="full")return e.Reopened || (e.Row.Seats==null && e.FullSince>0 &&
            e.Retries<Backfill.Length && now-e.FullSince>=Backfill[e.Retries]);
        return e.State=="eligible" || (e.State=="unsent" && now-e.LastTry>=5000);
    }
    public Work? Reserve(string id,long now)
    {
        if(!Data.Entries.TryGetValue(id,out var e)||!Eligible(e,now))return null;
        if(e.State=="full" && e.Reopened){e.Retries=0;e.FullSince=0;}
        else if(e.State=="full")e.Retries++;
        e.Reopened=false;e.LastTry=now;e.DispatchMs=-1;
        e.Attempt=Guid.NewGuid().ToString("N");
        Mark(e,"sending","准备报名，尚未观察到网络请求",now);
        Save(now);
        return new(id,e.Attempt,LastList);
    }
    public bool CanSend(Work w,long now)=>Data.Running && CanRead(now) && now-w.SnapshotAt<=5000 &&
        Data.Entries.TryGetValue(w.Id,out var e)&&e.State=="sending"&&e.Attempt==w.Attempt &&
        !e.EverRegistered && Conditions.Reject(e.Row,now)==null;
    public void Sent(Work w,long now)
    {
        if(!Data.Entries.TryGetValue(w.Id,out var e)||e.Attempt!=w.Attempt||e.DispatchMs>=0)return;
        CountDay(now);Data.Today.Tried++;
        e.DispatchMs=Math.Max(0,now-w.SnapshotAt);Push(Latencies,e.DispatchMs);
        Log(now,"sent",$"已观察到报名请求 · 发现至发出 {e.DispatchMs} ms",e.Row);Save(now);
    }
    public void Finish(Work w, Receipt response,long now)
    {
        if(!Data.Entries.TryGetValue(w.Id,out var e)||e.Attempt!=w.Attempt||!e.OnHold)return;
        if(response.Result==Outcome.Unsent && e.DispatchMs<0)
        {
            Mark(e,"unsent","未发出 · "+response.Message,now);
        }
        else if(response.Result==Outcome.Full)
        {
            if(e.FullSince==0)e.FullSince=now;
            Mark(e,"full",e.Retries>=3?"学校回复已满，等待余位变化":"学校回复已满，等待捡漏",now);
        }
        else if(response.Result==Outcome.Refused)Mark(e,"rejected","学校拒绝 · "+response.Message,now);
        else if(response.Result is Outcome.Accepted or Outcome.Already)
            Mark(e,"pending",response.Result==Outcome.Already?"学校提示已报名，正在查名单":"学校返回成功，正在查本人名单",now);
        else Mark(e,"unknown","回执不明，只查名单，不重复发送",now);
        Save(now);
    }
}
