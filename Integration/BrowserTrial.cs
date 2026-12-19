using Microsoft.Win32;
using System.Diagnostics;
using System.Text.Json;

namespace LectureQuick;

sealed partial class SchoolWindow
{
    public long BrowserMemory()
    {
        long total=0;
        foreach(var info in core.Environment.GetProcessInfos()){
            try{
                using var item=Process.GetProcessById(info.ProcessId);
                total+=item.WorkingSet64;
            }catch(ArgumentException){}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        }
        return total;
    }
}

// This harness exists only in the LOCAL_PORTAL test binary. No AUTOSTART,
// credentials, external notification destinations or production profile are used.
sealed class BrowserTrial:Form
{
    readonly string root;
    readonly bool smoke;
    readonly Stopwatch clock=new();
    readonly System.Windows.Forms.Timer timer=new(){Interval=100};
    readonly Store db=new(":memory:");
    readonly Session session;
    readonly List<int> samples=[];
    DateTimeOffset start;
    int locks,unlocks,lockedReads,events,readFailures,renderFailures,recovered,stalls,over5,checks,maxGap,longestRecovery;
    long nextEvent,nextSave,lastRead,injected,lastTick;
    bool busy,locked,stopping;
    public BrowserTrial(string folder,bool quick)
    {
        root=folder;smoke=quick;
        if(File.Exists(Path.Combine(root,"browser.json")))throw new IOException("Choose a fresh directory");
        var fresh=Path.Combine(Path.GetTempPath(),"LectureQuickBrowserTrial-"+Guid.NewGuid().ToString("N"));
        session=new Session(db,SystemIcons.Application,fresh,true);
        ShowInTaskbar=false;Opacity=0;WindowState=FormWindowState.Minimized;
        Text="讲座快报 · 本地模拟学校";
        SystemEvents.SessionSwitch+=SessionChanged;
        timer.Tick+=Tick;
        Shown+=async(_,_)=>{
            try{
                WindowState=FormWindowState.Minimized;
                await session.Open(false);
                for(int i=0;i<150&&!session.Engine.CanRead(Bjt.Now);i++){
                    await session.Pulse();await Task.Delay(100);
                }
                session.Engine.Apply(Rules.Default,Bjt.Now);
                if(!session.Start())throw new Exception("The simulated portal did not connect");
                start=DateTimeOffset.Now;clock.Start();
                nextEvent=quick?4500:90000;
                timer.Start();
            }catch(Exception ex){Fail(ex);}
        };
        FormClosed+=(_,_)=>{
            SystemEvents.SessionSwitch-=SessionChanged;
            timer.Stop();timer.Dispose();session.Dispose();db.Dispose();
        };
    }
    void SessionChanged(object sender,SessionSwitchEventArgs ev)
    {
        if(ev.Reason==SessionSwitchReason.SessionLock){locked=true;Interlocked.Increment(ref locks);}
        if(ev.Reason==SessionSwitchReason.SessionUnlock){locked=false;Interlocked.Increment(ref unlocks);}
    }
    void Fail(Exception ex)
    {
        stopping=true;
        File.WriteAllText(Path.Combine(root,"browser-error.txt"),ex.GetType().Name+" "+ex.Message);
        Environment.ExitCode=1;Close();
    }
    async void Tick(object? sender,EventArgs ev)
    {
        if(stopping)return;
        try{
            var elapsed=clock.ElapsedMilliseconds;
            if(lastTick>0&&elapsed-lastTick>5000)stalls++;
            lastTick=elapsed;
            session.ObserveTimer(Bjt.Now);
            if(busy)return;
            busy=true;
            try{
                if(elapsed>=nextEvent && injected==0 && session.Engine.CanRead(Bjt.Now) && session.Window!=null){
                    injected=elapsed;events++;
                    if(events%2==1){session.Window.FailOneRead=true;readFailures++;}
                    else {session.Window.SimulateRenderFailure();renderFailures++;}
                    session.Wake();
                    nextEvent+=smoke?9500:3600000;
                }
                await session.Pulse();
                if(stopping)return;
                if(session.Fatal||!session.Engine.Data.Running)throw new Exception("Scheduler stopped");
                long now=clock.ElapsedMilliseconds;
                long read=session.Engine.LastList;
                if(read!=lastRead && session.Engine.CanRead(Bjt.Now)){
                    if(lastRead>0){
                        int gap=checked((int)(read-lastRead));
                        samples.Add(gap);maxGap=Math.Max(maxGap,gap);
                        if(gap>5000)over5++;
                    }
                    lastRead=read;checks++;
                    if(locked)lockedReads++;
                    if(injected>0 && session.Window is {FailOneRead:false}){
                        longestRecovery=Math.Max(longestRecovery,(int)(now-injected));
                        recovered++;injected=0;
                    }
                }
                bool done=now>=(smoke?22000:86400000);
                if(now>=nextSave || done){
                    Save(now,done);
                    nextSave=now+(smoke?3000:60000);
                }
                if(done){stopping=true;timer.Stop();Close();}
            }finally{busy=false;}
        }catch(Exception ex){Fail(ex);}
    }
    void Save(long ms,bool done)
    {
        long rss=Environment.WorkingSet,browserRss=0;
        try{browserRss=session.Window?.BrowserMemory()??0;}catch{ /* no browser during recovery */ }
        int p95=MonitorEngine.Percentile(new Queue<int>(samples));
        var profile=session.Engine.Data;
        var requests=session.Engine.Recent.Count(x=>x.Kind=="sent");
        var verified=session.Engine.Recent.Count(x=>x.Kind=="verified");
        bool ok=events==recovered && recovered>=(smoke?2:24) && profile.Entries.Count==2 && requests==2 && verified==2 &&
            session.Engine.CanRead(Bjt.Now) && over5==0 && stalls==0 && checks>=(smoke?8:72000);
        var state=new {
            test=smoke?"smoke":"24h",portal="loopback fixture only",started=start,updated=DateTimeOffset.Now,
            elapsedMs=ms,checks,requests,verified,readFailures,renderFailures,recovered,longestRecoveryMs=longestRecovery,
            recentP95ms=p95,maxGapMs=maxGap,gapsOver5s=over5,timerStalls=stalls,locks,unlocks,lockedReads,
            minimized=WindowState==FormWindowState.Minimized,appWorkingSet=rss,browserWorkingSet=browserRss,
            status=done?(ok?"finished":"review"):"running"
        };
        var path=Path.Combine(root,"browser.json");
        File.WriteAllText(path+".tmp",JsonSerializer.Serialize(state,new JsonSerializerOptions{WriteIndented=true}));
        File.Move(path+".tmp",path,true);
        File.AppendAllText(Path.Combine(root,"browser.csv"),
            $"{ms},{checks},{readFailures},{renderFailures},{recovered},{p95},{maxGap},{over5},{stalls},{locks},{lockedReads},{rss},{browserRss}\n");
        if(samples.Count>0)File.AppendAllText(Path.Combine(root,"intervals.csv"),string.Join(",",samples)+"\n");
        samples.Clear();
    }
}
