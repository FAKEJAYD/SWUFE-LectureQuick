namespace LectureQuick;

// No school adapter, real profile or notification sender can be passed to this test.
public sealed class TimingScenario : IDisposable
{
    readonly Store memory=new(":memory:");
    const string Owner="scenario";
    public MonitorEngine Engine {get;private set;}
    public int Step {get;private set;}=-1;
    public bool Finished=>Step>=23;
    readonly Lecture a,b,c,d;
    public TimingScenario(long start)
    {
        Engine=new(memory,Owner);
        a=new("scenario-a","从星空到宇宙的尺度",start+86400000,start+91800000,"光华 · 研讨厅","光华");
        b=a with{Id="scenario-b",Title="城市经济学与成都的街巷",Campus="线上",Venue="线上"};
        c=a with{Id="scenario-c",Title="统计学里的直觉与陷阱",Campus="柳林",Venue="柳林 · 学术厅"};
        d=a with{Id="scenario-d",Title="影像如何记录时代",Start=start+172800000,End=start+177000000};
        Engine.Apply(new(["线上","光华"],"block","hour",[]),start);
        Tick(start);
    }
    public void Tick(long now)
    {
        if(Finished)return;
        ++Step;
        if(Step is >=10 and <=13){
            Engine.Fault("network","时序测试断网 · 等待连接恢复",now);return;
        }
        if(Step==17) { Engine.Save(now);Engine=new(memory,Owner);Engine.Note(now,"recovery","模拟进程重启，读取持久记录"); }
        List<Lecture> mine=[];List<Lecture> available=[];
        if(Step>=2)available.Add(c);
        if(Step is >=3 and <6)available.Add(a);
        if(Step>=5)mine.Add(a);
        if(Step is >=3 and <8 || Step is >=15 and <19)available.Add(b);
        if(Step>=18)mine.Add(b);
        if(Step>=16)available.Add(d);
        if(Step>=21)mine.Add(d);
        Engine.Roster(Owner,mine,now);Engine.List(Owner,available,now);
        if(Step==0)Engine.Start(now);
        foreach(var row in available)
        {
            if(Engine.Reserve(row.Id,now) is not Work w)continue;
            Engine.Sent(w,now);
            if(row==d)Engine.Finish(w,new(Outcome.Unknown,"超时"),now);
            else if(row==b && Step<8)Engine.Finish(w,new(Outcome.Full,"满员"),now);
            else Engine.Finish(w,new(Outcome.Accepted,"成功"),now);
        }
        if(Finished){
            bool ok=Engine.Data.Today is {Confirmed:3,Tried:4} && Engine.Data.Entries[c.Id].State=="skipped";
            Engine.Pause(now,ok?"离线时序测试通过 · 3 场确认，1 场被条件过滤":"离线时序测试未通过，请查看日志");
        }
    }
    public void Dispose()=>memory.Dispose();
}
