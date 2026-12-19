using LectureQuick;
using System.Diagnostics;
using Microsoft.Win32;
using System.Text.Json;
using System.Globalization;

namespace Soak;

static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if(args.Length!=1)return;
        var dir=Path.GetFullPath(args[0]);Directory.CreateDirectory(dir);
        if(File.Exists(Path.Combine(dir,"progress.json")))return;
        try {ApplicationConfiguration.Initialize();Application.Run(new Trial(dir));}
        catch(Exception ex){File.WriteAllText(Path.Combine(dir,"error.txt"),ex.GetType().Name);}
    }
}

sealed class Trial : Form
{
    readonly string folder;
    readonly System.Windows.Forms.Timer timer=new(){Interval=1000};
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly DateTimeOffset start=DateTimeOffset.Now;
    TimingScenario? sim;
    readonly List<int> delays=[];
    long tick,previous,highest;
    int cycles,failed,locked,unlocked,resumed,gaps,whileLocked;
    volatile bool isLocked;
    public Trial(string dir)
    {
        folder=dir;ShowInTaskbar=false;WindowState=FormWindowState.Minimized;Opacity=0;
        Text="讲座快报 · 24h 离线检查";
        SystemEvents.SessionSwitch+=SessionChange;
        SystemEvents.PowerModeChanged+=Power;
        timer.Tick+=(_,_)=>Pulse();
        Shown+=(_,_)=>{WindowState=FormWindowState.Minimized;Pulse();timer.Start();};
    }
    void Power(object sender,PowerModeChangedEventArgs e)
    {
        if(e.Mode==PowerModes.Resume)Interlocked.Increment(ref resumed);
    }
    void SessionChange(object sender,SessionSwitchEventArgs e)
    {
        if(e.Reason==SessionSwitchReason.SessionLock){Interlocked.Increment(ref locked);isLocked=true;}
        if(e.Reason==SessionSwitchReason.SessionUnlock){Interlocked.Increment(ref unlocked);isLocked=false;}
    }
    void Pulse()
    {
        try
        {
            long elapsed=clock.ElapsedMilliseconds;
            if(tick>0){
                var gap=(int)Math.Min(int.MaxValue,elapsed-previous);
                delays.Add(gap);highest=Math.Max(highest,gap);if(gap>5000)gaps++;
            }
            previous=elapsed;tick++;
            if(isLocked)whileLocked++;
            if(sim==null)sim=new(Bjt.Now);else sim.Tick(Bjt.Now);
            if(sim.Finished){
                cycles++;if(sim.Engine.Data.Today is not {Tried:4,Confirmed:3} && Bjt.Time(Bjt.Now).TimeOfDay.TotalSeconds>=30)failed++;
                sim.Dispose();sim=null;
            }
            bool done=elapsed>=86400000;
            if(tick==1 || tick%60==0 || done){
                int[] ordered=delays.Order().ToArray();
                var p95=ordered.Length==0?0:ordered[(int)Math.Ceiling(ordered.Length*.95)-1];
                var rss=Environment.WorkingSet;
                var state=new {test="24 h offline, minimized WinForms + real timer + SQLite in memory, no school traffic",pid=Environment.ProcessId,
                started=start,updated=DateTimeOffset.Now,elapsedSeconds=elapsed/1000,iterations=tick,cycles,failed,minimized=WindowState==FormWindowState.Minimized,
                lastMinuteP95ms=p95,maxGapMs=highest,gapsOverFiveSeconds=gaps,sessionLocks=locked,sessionUnlocks=unlocked,ticksWhileLocked=whileLocked,resumes=resumed,workingSetBytes=rss,
                status=done?(failed==0&&gaps==0?"finished":"review"):"running"};
                var json=JsonSerializer.Serialize(state,new JsonSerializerOptions{WriteIndented=true});
                var target=Path.Combine(folder,"progress.json");
                File.WriteAllText(target+".tmp",json);File.Move(target+".tmp",target,true);
                File.AppendAllText(Path.Combine(folder,"minutes.csv"),$"{elapsed},{tick},{cycles},{failed},{rss},{p95},{highest},{locked},{whileLocked},{resumed}\n");
                delays.Clear();
            }
            if(done){timer.Stop();Close();}
        }
        catch(Exception ex){File.WriteAllText(Path.Combine(folder,"error.txt"),ex.GetType().Name);timer.Stop();Close();}
    }
}
