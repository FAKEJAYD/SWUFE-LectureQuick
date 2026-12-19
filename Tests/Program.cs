using LectureQuick;
using System.Diagnostics;
using System.Text.Json;

static class Suite
{
    const string Who="unit-a";
    static readonly long T=DateTimeOffset.Parse("2026-12-12T12:00:00+08:00").ToUnixTimeMilliseconds();
    static readonly Lecture A=new("A","离线样本",T+86400000,T+90000000,"光华楼","光华");
    static readonly Lecture B=A with{Id="B",Campus="线上"};
    static int passed=0;
    static void Check(bool condition,string name)
    {
        if(!condition)throw new Exception(name);
        Console.WriteLine($"PASS {++passed:00}  {name}");
    }
    static MonitorEngine Setup(Store db)
    {
        var e=new MonitorEngine(db,Who);e.Apply(Rules.Default,T);
        e.Roster(Who,[],T);e.List(Who,[],T);
        if(!e.Start(T))throw new Exception("无法开启");
        return e;
    }
    static void Case(Action<MonitorEngine,Store> test)
    {
        using var db=new Store(":memory:");test(Setup(db),db);
    }
    static void Throws(Action run,string name)
    {
        try{run();}catch(SchoolError){Check(true,name);return;}throw new Exception(name);
    }
    public static int Main(string[] args)
    {
        if(args.Length==2 && args[0]=="--report")return TimeTrial(args[1]);
        var filter=new Filter(Rules.Default);
        Check(filter.Reject(A with {Start=T+3600000},T)==null,"正好提前 60 分钟");
        Check(filter.Reject(A with {Start=T+3599999},T)!=null,"不足一小时");
        Check(filter.Reject(A with {Campus=""},T)==null,"校区信息缺失允许");
        Check(new Filter(Rules.Default with{Lead="tomorrow"}).Reject(A with{Start=T+3600000},T)!=null,"当日禁报");
        var slots=new Filter(Rules.Default with{Slots=[new Slot(6,720,750)]});
        Check(slots.Reject(A,T)!=null,"整场有重叠即过滤");
        Check(slots.Reject(A with{Start=A.Start+1800000},T)==null,"时段右端点");
        var cross=new Filter(Rules.Default with {Mode="allow",Slots=[new(6,1380,1440),new(0,0,60)]});
        var midnight=A with{Start=A.Start+11*3600000L,End=A.Start+13*3600000L};
        Check(cross.Reject(midnight,T)==null && cross.Reject(midnight with{End=midnight.End+1},T)!=null,"允许时段跨日及 1 毫秒边界");
        Check(!new Rules(["光华"],"allow","hour",[]).Valid,"拒绝空白允许区间");
        Case((e,db)=>{
            int sent=0;
            for(int i=1;i<=30;i++){
                var now=T+i*1000;
                e.List(Who,i>=9&&i<20?[A,B]:[],now);
                foreach(var row in e.Visible){
                    if(e.Reserve(row.Id,now) is not Work w)continue;
                    if(i!=9)throw new Exception("错误时间");
                    e.Sent(w,now+9);sent++;e.Finish(w,new(Outcome.Accepted,"ok"),now+150);
                }
            }
            Check(sent==2&&e.Data.Today.Tried==2,"11 秒开放窗口内同轮两场提交，各仅一次");
            Check(e.Data.Today.Confirmed==0,"服务端受理不算名单确认");
            e.Roster(Who,[A,B],T+31000);e.Roster(Who,[A,B],T+32000);
            Check(e.Data.Today.Confirmed==2,"本人名单确认，重复读取不重复计数");
            e.Roster(Who,[A with{Attended=true}],T+33000);
            e.List(Who,[A,B],T+33000);
            Check(e.Data.Entries["A"].State=="attended" && e.Reserve("B",T+33000)==null,"已签到及手动取消不重报");
        });
        Case((e,db)=>{
            e.List(Who,[A],T);var w=e.Reserve("A",T)!;e.Sent(w,T+1);e.Finish(w,new(Outcome.Full,""),T+2);
            foreach(int sec in new[]{30,61,301,901,1000}){
                long t=T+sec*1000;e.Roster(Who,[],t);e.List(Who,[A],t);
                var x=e.Reserve("A",t);
                Check((x!=null)==(sec is 61 or 301 or 901),$"满员有限重试 {sec}s");
                if(x!=null)e.Finish(x,new(Outcome.Full,""),t);
            }
            e.List(Who,[],T+1000100);e.List(Who,[A],T+1000200);
            Check(e.Reserve("A",T+1000200)!=null,"明确下架重开后捡漏");
        });
        Case((e,db)=>{
            e.List(Who,[A with{Seats=0}],T);Check(e.Reserve("A",T)==null,"已满不盲报");
            e.List(Who,[A with{Seats=2}],T+500);Check(e.Reserve("A",T+500)!=null,"余位明确增加，立即重试");
        });
        Case((e,db)=>{
            e.List(Who,[A,B],T);var x=e.Reserve("A",T)!;
            e.Sent(x,T);e.Finish(x,new(Outcome.Unknown,""),T+1000);
            Check(e.Reserve("A",T+1001)==null&&e.Reserve("B",T+1001)!=null,"未知结果隔离，不阻塞另一场");
            e.Finish(x,new(Outcome.Full,""),T+1100);
            Check(e.Data.Entries["A"].State=="full","迟到满额回执");
        });
        Case((e,db)=>{
            e.List(Who,[A],T);var x=e.Reserve("A",T)!;e.Pause(T);
            Check(!e.CanSend(x,T),"提交前暂停");
            e.Finish(x,new(Outcome.Unsent,"未调用"),T);
            Check(e.Data.Today.Tried==0,"未发出不计入次数");
            e.Start(T);e.List(Who,[A],T+6000);
            var retry=e.Reserve("A",T+6000)!;
            e.Finish(retry,new(Outcome.Refused,"拒绝"),T+6000);
            Check(e.Reserve("A",T+6000)==null,"学校拒绝不再重复");
        });
        Case((e,db)=>{
            e.List(Who,[A],T);var x=e.Reserve("A",T)!;
            var again=new MonitorEngine(db);
            Check(again.Data.Entries["A"].State=="unknown"&&!again.CanRead(T),"崩溃时的发送预留重启后进入核验");
            again.Roster(Who,[],T+500);again.List(Who,[A],T+500);
            Check(again.Reserve("A",T+500)==null,"重启不重复提交");
            again.Roster(Who,[A],T+2000);
            Check(again.Data.Today.Confirmed==1,"重启后迟到的名单确认");
            again.List("other",[A],T+3000);
            Check(!again.Data.Running && db.Load("other").Entries.Count==0,"换号暂停，数据隔离");
        });
        Case((e,db)=>{
            int alerts=0;e.Notify+=x=>alerts++;
            e.Fault("network","网络中断",T);e.List(Who,[A],T+500);
            Check(!e.CanRead(T+500)&&e.Reserve("A",T+500)==null,"断线后只读旧的本人名单不能提交");
            e.CheckAlert(T+300001);e.CheckAlert(T+310000);
            Check(alerts==1,"同一断网首条去重");
            e.Roster(Who,[],T+320000);e.List(Who,[A],T+320000);
            Check(e.Reserve("A",T+320000)!=null,"网络恢复后核对两份名单");
            e.Fault("auth","登录",T+330000);e.Fault("auth","登录",T+330010);
            Check(alerts==3,"网络恢复通知一次，新一轮本人验证立即提醒");
        });
        Case((e,db)=>{
            var messages=new List<string>();e.Notify+=n=>messages.Add(n.Kind);
            e.Fault("auth","等待本人验证",T);
            e.CheckAlert(T+299999);Check(messages.SequenceEqual(["需要登录"]),"本人验证首条立即提醒并去重");
            e.CheckAlert(T+300000);e.CheckAlert(T+300001);
            Check(messages.SequenceEqual(["需要登录","仍未恢复"]),"5 分钟再次提醒一次");
            var restart=new MonitorEngine(db,Who);restart.Notify+=n=>messages.Add(n.Kind);
            restart.Fault("auth","等待本人验证",T+600000);
            Check(messages.Count==2,"程序重启保留提醒进度");
            restart.CheckAlert(T+900000);restart.CheckAlert(T+4499999);
            Check(messages.Count==3,"第 15 分钟再次提醒，不频繁打扰");
            restart.CheckAlert(T+4500000);
            Check(messages.Count==4 && messages.Last()=="仍未恢复","持续未恢复每小时一次");
            restart.Roster(Who,[],T+4500010);
            Check(messages.Count==4,"只读到本人名单不发送恢复通知");
            restart.List(Who,[],T+4500020);restart.List(Who,[],T+4500030);
            Check(messages.Count==5 && messages.Last()=="连接已恢复","两份名单恢复后报平安一次");
            restart.Fault("auth","再次掉线",T+4500040);
            Check(messages.Count==6 && messages.Last()=="需要登录","短时再次掉线不漏提醒");
        });
        Case((e,db)=>{
            List<string> notes=[];e.Notify+=n=>notes.Add(n.Kind);
            e.Fault("network","中断",T);e.CheckAlert(T+29999);
            Check(notes.Count==0,"短暂抖动先自动恢复");
            e.CheckAlert(T+30000);
            Check(notes.SequenceEqual(["监控中断"]),"持续故障 30 秒提醒");
            e.Pause(T+31000);e.CheckAlert(T+400000);
            Check(notes.Count==1,"已暂停时停止继续提醒");
        });
        Case((e,db)=>{
            e.List(Who,[A],T);e.Exclude("A",T);e.List(Who,[A],T+1);
            Check(e.Reserve("A",T+1)==null,"用户排除优先");
            e.List(Who,[B],T+46000);
            Check(e.Reserve("B",T+46000)==null,"个人快照过期");
        });
        var policy=new DelayPolicy();
        Check(policy.Failure(T,true,100000)==T+100000,"尊重 Retry-After");
        policy.Success(100);Check(policy.Interval is >1000 and <30000,"限流后逐渐恢复");
        var raw="""{"success":true,"result":{"total":"1","current":1,"records":[{"id":"a","mc":"占位","jzsjks":"2026-12-13 12:00:00","jzsjjs":"2026-12-13 13:00","jzxs":"2"}]}}""";
        var pg=SchoolData.ReadPage(raw,false,1);
        Check(pg.Rows[0].Campus=="线上" && pg.Rows[0].Start==A.Start,"名单结构与北京时间");
        Throws(()=>SchoolData.ReadPage(raw,true,1),"缺少本人关联编号");
        Throws(()=>SchoolData.ReadPage(raw,false,2),"错误页码");
        Throws(()=>SchoolData.ReadPage("""{"success":false,"message":"登录已过期"}""",false,1),"登录过期");
        int? total=null;List<Lecture> result=[];
        Check(!SchoolData.Append(result,new(2,[A]),ref total),"部分分页无效");
        Throws(()=>SchoolData.Append(result,new(2,[A]),ref total),"重复记录阻断");
        Check(SchoolData.ReadReceipt("""{"success":false,"message":"报名人数已满"}""").Result==Outcome.Full,"满额回复");
        Check(SchoolData.ReadReceipt("""{"success":false,"message":"已报名"}""").Result==Outcome.Already,"已报名回复");
        using(var setupDb=new Store(":memory:")){
            var user=new MonitorEngine(setupDb,Who);
            user.Apply(Rules.Default,T,guided:true);
            Check(user.Data.SetupPending&&!user.Data.Running&&!user.Start(T),"向导应用条件后等待名单和确认");
            user=new MonitorEngine(setupDb,Who);
            Check(user.Data.SetupPending&&!new MonitorEngine(setupDb,"other").Data.SetupPending,"配置进度跨重启保留且按账号隔离");
            user.Roster(Who,[],T);user.List(Who,[],T);
            Check(user.Start(T)&&!new MonitorEngine(setupDb,Who).Data.SetupPending,"确认开启后结束配置");
        }
        using(var sim=new TimingScenario(T)){
            for(int s=1;s<=23;s++)sim.Tick(T+s*1000);
            Check(sim.Engine.Data.Today is {Confirmed:3,Tried:4},"重启、竞争、退位及超时的组合时序");
        }
        Console.WriteLine($"完成 {passed} 项检查，0 项失败。");return 0;
    }

    static int TimeTrial(string dest)
    {
        Directory.CreateDirectory(dest);
        var samples=new List<double>();var timer=Stopwatch.StartNew();
        var start=Environment.WorkingSet;
        for(int batch=0;batch<100;batch++){
            using var db=new Store(Path.Combine(dest,"timing.db"));
            var e=new MonitorEngine(db,"trial-"+batch);
            e.Apply(Rules.Default,T);e.Roster(e.Data.Account,[],T);e.List(e.Data.Account,[],T);e.Start(T);
            var sw=Stopwatch.StartNew();e.List(e.Data.Account,[A],T);
            var job=e.Reserve("A",T)!;
            if(!e.CanSend(job,T))throw new Exception();
            samples.Add(sw.Elapsed.TotalMilliseconds);
        }
        samples.Sort();
        Console.WriteLine(JsonSerializer.Serialize(new {runs=samples.Count,localDecisionP95ms=samples[94],maxMs=samples.Last(),elapsedMs=timer.ElapsedMilliseconds,workingSetBefore=start,workingSetAfter=Environment.WorkingSet}));
        return 0;
    }
}
