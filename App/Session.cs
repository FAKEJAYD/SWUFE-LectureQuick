using System.Net.NetworkInformation;
using System.Text.Json;

namespace LectureQuick;

// Runs from one WinForms message loop. A slow operation owns the one flight;
// timer ticks never enqueue additional work.
sealed class Session : IDisposable
{
    readonly Store store;
    readonly Icon icon;
    readonly string root;
    readonly DelayPolicy rate=new();
    public readonly Integrations Options;
    public MonitorEngine Engine {get;private set;}
    public SchoolWindow? Window {get;private set;}
    public bool Busy {get;private set;}
    public bool PendingLogin {get;private set;}
    public bool Connected => Window!=null;
    public bool Fatal {get;private set;}
    public string? ChangedAccount {get;private set;}
    public string Status {get;private set;}="请先连接学校";
    public int Period=>rate.Interval;
    public bool HasBot {get;private set;}
    public bool Startup {get;private set;}
    public bool AutoLogin {get;private set;}
    public event Action<Notice>? LocalNotice;
    bool enabled,disposed,building,rebuild,forceRoster=true;
    long next,opened,lastReturn,lastReload,lastTryLogin,lastTest,forcedHold,started;
    int generation,landingVisits,wrongPageRefreshes,verificationStage;
    bool navigationWaited,retryRecovery;
    long retryRouteAfter;
    long lastTimer;
    public Session(Store storage,Icon brand,string dir,bool testing)
    {
        store=storage;icon=brand;root=dir;Options=new(store);
        Engine=new(store);Attach();
        AutoLogin=Options.AutoLogin;
        Startup=!testing && Integrations.Startup;
        if(Engine.Data.Running)Status="正在恢复上次监控";
    }
    void Attach()
    {
        HasBot=Options.Read(Engine.Data.Account)!=null;
        retryRecovery=HasBot && Engine.Data.Running && Engine.Data.Disconnected==0 &&
            MissedRecovery(Engine.Recent,Bjt.Now);
        Engine.Notify+=Send;
    }
    // The previous process may have been unable to reach Feishu. Only a definite
    // connection failure is safe to retry, and only after fresh, matching reads.
    internal static bool MissedRecovery(IEnumerable<LogItem> newestFirst,long now)
    {
        bool failed=false;
        foreach(var log in newestFirst){
            if(now-log.At is <0 or >3600000 || log.Kind is "fault" or "settings")return false;
            if(log.Kind=="recovery" && log.Message.StartsWith("已恢复，两份名单已核对"))return failed;
            if(log.Kind!="notice")continue;
            if(log.Message=="飞书补送 · 连接已恢复")return false;
            if(!failed){
                if(log.Message!="连接已恢复 · 飞书暂时不可用 · 连接失败")return false;
                failed=true;
            }
        }
        return false;
    }
    void Send(Notice n)=>Send(n,false);
    async void Send(Notice n,bool replay)
    {
        if(disposed)return;
        var current=Engine;
        try{
            if(!replay)try{LocalNotice?.Invoke(n);}catch{ /* The desktop channel does not block Feishu. */ }
            var b=Options.Read(current.Data.Account);
            if(b==null){current.Note(Bjt.Now,"notice",n.Kind+" · 未配置可用的飞书机器人");return;}
            long incident=current.Data.Disconnected;
            for(int attempt=0;attempt<3;attempt++){
                if(attempt>0){
                    await Task.Delay(attempt==1?15000:60000);
                    if(disposed||current!=Engine||Options.Read(current.Data.Account)!=b)return;
                    if(n.Kind!="报名成功" && (incident!=current.Data.Disconnected||!current.Data.Running))return;
                }
                current.Note(Bjt.Now,"notice",(attempt>0?"飞书重试 · ":replay?"飞书补送 · ":"飞书待发送 · ")+n.Kind);
                var result=(await Integrations.Send(b,n)).Message;
                if(disposed||Engine!=current)return;
                current.Note(Bjt.Now,"notice",n.Kind+" · "+result);
                if(!Integrations.Retryable(result))return;
            }
        }catch{ /* A notification issue must not stop registration. */ }
    }
    public async Task<Delivery> TestBot()
    {
        if(Bjt.Now-lastTest<60000)return "一分钟内只能测试一次";
        if(Options.Read(Engine.Data.Account) is not Bot bot)return "请先连接账号并保存设置";
        lastTest=Bjt.Now;var e=Engine;
        var text=await Integrations.Send(bot,new("消息测试","这是手动测试，与真实报名无关。"));
        if(!disposed&&e==Engine)e.Note(Bjt.Now,"notice","测试 · "+text.Message);
        return text;
    }
    public string SaveBot(Bot? bot)
    {
        if(!Options.Save(Engine.Data.Account,bot))return "请先连接学校账号，检查飞书机器人地址和签名密钥";
        retryRecovery=false;
        HasBot=bot!=null;return HasBot?"已加密保存到本机":"已清除当前账号的机器人";
    }
    public void Preferences(bool startup,bool auto)
    {
        if(Startup!=startup)Integrations.Startup=startup;
        Startup=Integrations.Startup;
        Options.AutoLogin=auto;AutoLogin=auto;
        if(Window!=null){Window.AutoLogin=auto;Window.Remember(auto);}
    }
    public void SetSessionSwitch(bool allow)
    {
        if(Engine.Data.Account==""||ChangedAccount!=null)return;
        Engine.Data.AllowSessionSwitch=allow;
        Engine.Note(Bjt.Now,"settings",allow?"已允许在学校单处登录提示中结束旧电脑会话":"单处登录改为由本人确认");
        Wake();
    }
    public async Task Open(bool show)
    {
        if(disposed||building||Fatal)return;
        enabled=true;
        if(Window is {Crashed:false} && !rebuild){if(show)Window.Reveal();Wake();return;}
        building=true;int ticket=++generation;
        var previous=Window;
        bool reveal=show||previous?.Visible==true;
        SchoolWindow? page=null;
        try{
            // Keep the old controller alive until another WebView2 using this profile
            // exists. Closing the last controller can end an in-memory browser session.
            Engine.Invalidate();forceRoster=true;
            rebuild=false;opened=Bjt.Now;lastReturn=0;
            page=Window=new SchoolWindow(icon){AutoLogin=AutoLogin};
            Status="正在打开学校 WebVPN";
            page.PageChanged+=()=>{if(page!=Window||disposed)return;navigationWaited=false;opened=Bjt.Now;ChangedAccount=null;Engine.Invalidate();Wake();};
            page.Died+=()=>{if(page!=Window||disposed)return;rebuild=true;Engine.Invalidate();Status="学校窗口无响应，正在重建";next=Bjt.Now+1000;};
            page.Limited+=ms=>{if(page!=Window||disposed)return;forcedHold=Math.Max(forcedHold,Bjt.Now+Math.Max(60000,ms));};
            await page.Init(Path.Combine(root,"SchoolBrowser"),reveal,AutoLogin).WaitAsync(TimeSpan.FromSeconds(30));
            if(disposed||generation!=ticket)return;
            if(previous!=null)Engine.Note(Bjt.Now,"recovery","新学校窗口已接管，正在重新核对两份名单");
            Wake();
        }
        catch(Microsoft.Data.Sqlite.SqliteException){FailClosed();}
        catch{
            if(!disposed&&generation==ticket){
                Window=previous;previous=null;page?.Dispose();
                rebuild=true;next=Bjt.Now+15000;Fault("page","无法建立学校窗口，稍后重试");
            }
        }
        finally{previous?.Dispose();building=false;}
    }
    public void Wake()
    {
        next=0;forceRoster=true;
    }
    public void OnResume()
    {
        if(!enabled)return;
        Engine.Invalidate();Wake();
    }
    public void ObserveTimer(long time)
    {
        long delta=time-lastTimer;
        if(lastTimer>0 && delta>5000 && enabled && !disposed && !Fatal && Engine.Data.Running){
            Engine.Invalidate();
            // Re-read both lists on the next tick. Wake() never shortens a server limit.
            Wake();
            Engine.Note(time,"health",$"本机计时间隔 {delta} 毫秒，已停止使用旧名单");
        }
        lastTimer=time;
    }
    public void Reenter()
    {
        if(Window==null||Busy||building||Fatal||disposed||ChangedAccount!=null || !enabled)return;
        if(Bjt.Now<Math.Max(Engine.Data.RetryAfter,forcedHold))return;
        landingVisits=wrongPageRefreshes=0;retryRouteAfter=0;PendingLogin=false;lastReload=opened=Bjt.Now;
        Engine.Invalidate();Wake();
        if(Window.Crashed)rebuild=true;
        else {Window.Reveal();Window.Enter();}
        Engine.Note(Bjt.Now,"recovery","手动重开讲座页，等待重新核对名单");
    }
    public void AcceptAccount()
    {
        if(ChangedAccount is not string nextUser||Window?.Account!=nextUser||Busy)return;
        Engine.Notify-=Send;
        Engine=new(store,nextUser);Attach();
        Engine.Data.Approved=false;
        Engine.Pause(Bjt.Now,"已切换到独立账号，需要重新确认报名条件");
        ChangedAccount=null;Wake();
    }
    public void Pause()
    {
        retryRecovery=false;
        Engine.Pause(Bjt.Now); Status="已暂停报名，只读检查";
    }
    public bool Start()
    {
        if(Fatal || ChangedAccount!=null || !Engine.Start(Bjt.Now))return false;
        next=0;return true;
    }
    public void Disconnect()
    {
        generation++;enabled=false;rebuild=false;
        Window?.Dispose();Window=null;Engine.Invalidate();PendingLogin=false;ChangedAccount=null;
        landingVisits=wrongPageRefreshes=0;retryRouteAfter=0;
        Status="学校窗口已关闭";
    }
    public async Task Forget()
    {
        if(Busy || building)throw new InvalidOperationException();
        Pause();enabled=false;
        try{
            if(Window==null){await Open(false);enabled=false;}
            if(Window==null || Window.Crashed)throw new InvalidOperationException();
            await Window.ClearProfile();Engine.Data.LoginTried=false;Engine.Data.LoginStages=Engine.Data.SessionSwitchStages=0;
            Engine.Data.AllowSessionSwitch=false;Engine.Save(Bjt.Now);
        }finally{Disconnect();}
    }
    void Fault(string kind,string text,long hold=0)
    {
        retryRecovery=false;
        Status=text;forceRoster=true;
        Engine.Fault(kind,text,Bjt.Now,hold);
    }
    public void FailClosed()
    {
        Fatal=true;Engine.Data.Running=false;enabled=false;
        Engine.Invalidate();Status="本地数据无法保存，报名已停止。请检查磁盘、权限后重启。";
    }
    void LoginNeeded(string cause)
    {
        PendingLogin=true;
        if(Engine.FailureKind!="auth" || Engine.Issue!=cause)Fault("auth",cause);
        next=Bjt.Now+3000;
    }
    void Reconnecting(string reason,long now)
    {
        PendingLogin=false;Status=reason;
        if(Engine.Data.Running && (Engine.FailureKind!="recovering"||Engine.Issue!=reason))Fault("recovering",reason);
    }
    async Task HandleLogin(SchoolWindow win,long now,int current)
    {
        // WebVPN, then the graduate portal, can each present their own CAS form.
        // Never submit on the graduate portal's unrelated /user/login page.
        bool automatic=AutoLogin&&Engine.Data.Running&&Engine.Data.Account!="";
        long age=now-opened;
        if(win.VerificationPage){
            LoginNeeded("学校要求二次验证，请打开学校窗口完成验证");return;
        }
        if(win.AtWrongLogin||win.VpnEntry){
            if(!automatic){LoginNeeded("请刷新学校窗口，返回学校统一认证页");return;}
            if(age<1200 || now<retryRouteAfter){next=now+400;return;}
            bool refresh=wrongPageRefreshes%2==0;
            string note=refresh?"已到过渡登录页，刷新后返回学校统一认证":"刷新后仍停留在过渡页，重新进入学生讲座入口";
            Reconnecting(note,now);
            wrongPageRefreshes++;retryRouteAfter=now+(wrongPageRefreshes>=4?120000:3200);
            if(refresh)win.RefreshSignIn();else win.Enter();
            next=now+600;return;
        }
        if(win.AtLanding){
            if(age<1600||now-lastReturn<3500){next=now+500;return;}
            if(landingVisits>=3 && now-lastReturn<120000){
                LoginNeeded("学校停留在工作台，请在学校窗口进入「查看学术讲座」");return;
            }
            landingVisits++;lastReturn=now;
            Reconnecting("正在从工作台返回讲座页",now);win.Enter();next=now+800;return;
        }
        var step=win.Step;
        if(step==SchoolWindow.LoginStep.None){
            if(age<4500){Status="等待学校跳转";next=now+500;return;}
            LoginNeeded("当前页面不属于已确认的学校登录入口，请查看学校窗口");return;
        }
        string stage=step==SchoolWindow.LoginStep.Vpn?"WebVPN":"研究生系统";
        if(!automatic){
            if(age<2000){next=now+400;return;}
            LoginNeeded($"请在学校窗口完成{stage}登录");return;
        }
        int bit=(int)step;
        bool already=(Engine.Data.LoginStages&bit)!=0 ||
            (Engine.Data.LoginStages==0 && Engine.Data.LoginTried && step==SchoolWindow.LoginStep.Graduate);
        if(verificationStage==bit){
            LoginNeeded("学校要求本人验证，请在学校窗口完成后继续");return;
        }
        if(age<1100){next=now+300;return;}
        var ready=await win.LoginReadiness();
        if(current!=generation||disposed||win!=Window||!AutoLogin||!Engine.Data.Running||!win.IsReady||win.Step!=step)return;
        // Some existing profiles persisted a click but had no single-session handler or attempt timestamp.
        // Give an interrupted upgrade one fresh pass on a verified, autofilled form.
        if(already && ready=="ready" && Engine.Data.LoginStages!=0 && Engine.Data.LastLoginAttempt==0 &&
            Engine.Data.Disconnected>0 && now-Engine.Data.Disconnected>60000){
            already=false;
        }
        if(ready=="single"){
            if(!Engine.Data.AllowSessionSwitch){
                LoginNeeded("单处登录提示，需要本人确认是否结束旧电脑会话");return;
            }
            if(!already || (Engine.Data.SessionSwitchStages&bit)!=0){
                if(now-lastTryLogin<10000){next=now+700;return;}
                LoginNeeded("单处登录仍需本人确认，未重复结束其他会话");return;
            }
            Engine.Data.SessionSwitchStages|=bit;lastTryLogin=now;
            Reconnecting($"按本机授权继续{stage}单处登录",now);
            Engine.Note(now,"recovery",$"识别到{stage}单处登录提示，准备按授权结束旧电脑会话");
            try{
                if(await win.ContinueSingleLogin(step)){
                    if(current==generation&&!disposed)Engine.Note(Bjt.Now,"recovery",$"已点击{stage}单处登录确认，等待学校跳转");
                    next=Bjt.Now+600;return;
                }
            }catch(SchoolError ex)when(ex.Kind=="page"){next=Bjt.Now+400;return;}
            LoginNeeded("登录页面已变化，请在学校窗口确认");return;
        }
        if(already&&ready is not ("challenge" or "rejected")){
            if(now-lastTryLogin<10000){Status="等待学校自动登录结果";next=now+600;return;}
            LoginNeeded($"{stage}已尝试过登录，请在学校窗口完成验证");return;
        }
        if(ready!="ready"){
            if(ready is "challenge" or "rejected")verificationStage=bit;
            if(verificationStage!=bit&&age<12000){
                Reconnecting($"正在等待浏览器自动填入{stage}登录信息",now);next=now+600;return;
            }
            LoginNeeded(ready switch{
                "challenge"=>"学校需要交互验证，请在学校窗口完成后继续",
                "rejected"=>"学校提示登录失败，请本人检查后重新登录",
                "unfilled"=>$"{stage}的密码尚未自动填入，请在学校窗口确认",
                _=>$"无法确认{stage}的登录按钮，请在学校窗口手动登录"
            });
            return;
        }
        // Save the stage before clicking, including during an application restart.
        // If a previous version had already attempted the graduate form, preserve that.
        var data=Engine.Data;
        if(data.LoginTried&&data.LoginStages==0)data.LoginStages=(int)SchoolWindow.LoginStep.Graduate;
        data.LoginStages|=bit;data.LoginTried=true;data.LastLoginAttempt=now;
        Reconnecting($"浏览器已自动填好，正在点击{stage}登录",now);
        Engine.Note(now,"recovery",$"已确认{stage}统一认证页和浏览器自动填充，准备点击登录");
        lastTryLogin=now;
        try{
            if(await win.TryLogin()){
                if(current==generation&&!disposed)Engine.Note(Bjt.Now,"recovery",$"已点击{stage}登录，等待学校跳转");
                next=Bjt.Now+400;return;
            }
        }
        catch(SchoolError ex)when(ex.Kind=="page"){next=Bjt.Now+400;return;}
        LoginNeeded($"{stage}登录表单发生变化，请在学校窗口完成验证");
    }
    public async Task Pulse()
    {
        if(!enabled||disposed||Fatal||Busy||building)return;
        var now=Bjt.Now;
        Engine.CheckAlert(now);
        if(ChangedAccount!=null || now<Math.Max(next,Math.Max(Engine.Data.RetryAfter,forcedHold)))return;
        if(rebuild||Window==null){await Open(false);return;}
        var win=Window;int current=generation;
        Busy=true;started=now;
        try
        {
            if(!NetworkInterface.GetIsNetworkAvailable())throw new SchoolError("network","本机网络连接中断");
            if(!win.IsReady)
            {
                if(now-opened>30000){
                    if(now-lastReload>60000){
                        opened=lastReload=now;win.Enter();
                        Fault("page","加载超时，先在原窗口重开讲座页");next=now+1200;return;
                    }
                    rebuild=true;throw new SchoolError("page","学校窗口加载超时，准备重建");
                }
                Status="学校页面加载中";next=now+400;return;
            }
            if(win.NavigationError is SchoolError navigation){
                if(navigation.Kind=="auth"){LoginNeeded(navigation.Message);return;}
                if(!navigationWaited){navigationWaited=true;throw navigation;}
                // A failed navigation has no usable login page. Respect the failure
                // delay before trying to load it again instead of waiting for a login.
                opened=lastReload=now;win.Enter();next=now+1000;return;
            }
            if(!win.OnPortal){
                await HandleLogin(win,now,current);return;
            }
            PendingLogin=false;
            var owner=await win.Identify();
            if(current!=generation)return;
            if(Engine.Data.Account==""){
                Engine.Notify-=Send;Engine=new(store,owner);Attach();
                Engine.Pause(now,"已绑定当前学校账号，先只读核对名单");
            }
            if(!Engine.Same(owner,now)){
                ChangedAccount=owner;Fault("account","检测到其他学校账号，已暂停");return;
            }
            bool live=Engine.Data.Running;
            if(forceRoster || now-Engine.LastPersonal >= (Engine.HasPending?5000:30000)){
                var personal=await win.Query(true,owner);
                if(current!=generation)return;
                Engine.Roster(owner,personal,Bjt.Now);forceRoster=false;
            }
            var rows=await win.Query(false,owner);
            if(current!=generation)return;
            long received=Bjt.Now;
            Engine.List(owner,rows,received);
            if(!Engine.CanRead(received)){forceRoster=true;next=received+1200;return;}
            if(retryRecovery){
                retryRecovery=false;
                if(Engine.Data.Running && MissedRecovery(Engine.Recent,received))
                    Send(new("连接已恢复","上次恢复时飞书连接失败。现已重新核对本人名单和可报名列表，自动报名正在运行。"),true);
            }
            long elapsed=received-started;rate.Success(elapsed);
            verificationStage=0;landingVisits=wrongPageRefreshes=0;retryRouteAfter=0;
            Status=rows.Count==0?"学校已返回空列表":"两份名单已核对";
            if(live && Engine.Data.Running){
                foreach(var row in rows)
                {
                    if(current!=generation || !Engine.Data.Running||forcedHold>Bjt.Now)break;
                    if(Engine.Reserve(row.Id,Bjt.Now) is not Work work)continue;
                    var engine=Engine;
                    try{
                        var result=await win.Submit(work,engine);
                        if(disposed)return;
                        engine.Finish(work,result,Bjt.Now);
                        if(result.Result!=Outcome.Unsent)forceRoster=true;
                        // A successful school action closes its own modal and can change
                        // every page index. Fetch a new snapshot now, without a cooldown.
                        if(result.Result==Outcome.Accepted)break;
                        if(result.Result==Outcome.Unsent){
                            if(result.Message.Contains("弹窗"))throw new SchoolError("dialog",result.Message);
                            break;
                        }
                    }
                    catch{
                        if(!disposed)engine.Finish(work,new(Outcome.Unknown,"无法确认"),Bjt.Now);
                        if(disposed || current!=generation)return;
                        forceRoster=true;throw;
                    }
                }
            }
            next=Math.Max(Bjt.Now+50,started+(Engine.Data.Running?rate.Interval:8000));
            if(forceRoster&&Engine.Data.Running)next=Math.Min(next,Bjt.Now+300);
        }
        catch(Exception ex)
        {
            if(disposed||current!=generation)return;
            if(ex is Microsoft.Data.Sqlite.SqliteException){FailClosed();return;}
            var err=ex as SchoolError ?? (ex is JsonException? SchoolData.Invalid(): ex is TimeoutException?
                new("timeout","学校响应超时，等待恢复"):new("network","暂时无法读取学校页面，将重新检查"));
            long at=Bjt.Now;
            if(err.Kind is "page" or "loading" && at-opened<11000){Status=err.Message;next=at+700;return;}
            if(err.Kind=="account"){
                if(Engine.Data.Running)Engine.Pause(at,"学校账号变化，停止提交");
                next=at+800;Fault("account",err.Message);return;
            }
            if(err.Kind=="expired" && at-lastReload>=20000){
                lastReload=at;win.Enter();next=at+1200;Fault("recovery","正在重开学校入口尝试恢复");return;
            }
            bool limited=err.Kind=="limited"||forcedHold>at;
            next=rate.Failure(at,limited,Math.Max(forcedHold-at,err.DelayMs));
            Fault(err.Kind,err.Message,limited?next:0);
            if(!limited && err.Kind is not ("dialog" or "navigation") && rate.Failures>=2 && at-lastReload>30000){
                lastReload=at;
                if(rate.Failures>=4)rebuild=true;
                else {opened=at;win.Enter();}
            }
        }
        finally{Busy=false;}
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;generation++;Engine.Notify-=Send;Window?.Dispose();
        if(!Fatal)try{Engine.Save(Bjt.Now);}catch{}
    }
}
