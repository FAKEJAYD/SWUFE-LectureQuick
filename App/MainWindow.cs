using System.Diagnostics;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace LectureQuick;

sealed class MainWindow:Form
{
    readonly string dir;
    readonly string? test;
    readonly bool trayStart;
    readonly WebView2 ui=new(){Dock=DockStyle.Fill};
    readonly NotifyIcon tray;
    readonly System.Windows.Forms.Timer timer=new(){Interval=100};
    readonly Store db;
    readonly Session session;
    readonly EventWaitHandle? awaken;
    MonitorEngine? rendered;
    int scope;
    bool quitting,ready,closing,requesting;
    long pushed,revision=-1;
    string message="";
    CoreWebView2 web=null!;
    public MainWindow(string folder,string? testDir,bool hidden)
    {
        dir=folder;test=testDir;trayStart=hidden;
        Text="讲座快报  ·  Windows v1.1.0";
        StartPosition=FormStartPosition.CenterScreen;ClientSize=new(1180,780);MinimumSize=new(900,630);
        if(Screen.PrimaryScreen is {} screen){
            var scale=DeviceDpi/96.0;
            MinimumSize=new((int)Math.Min(870*scale,screen.WorkingArea.Width),(int)Math.Min(620*scale,screen.WorkingArea.Height));
            ClientSize=new((int)(1180*scale),(int)(780*scale));
            Width=Math.Min(Width,screen.WorkingArea.Width);Height=Math.Min(Height,screen.WorkingArea.Height);
        }
        BackColor=Color.FromArgb(251,248,239);
        Icon=new Icon(Assets.Open("app.ico"));Controls.Add(ui);
        db=new Store(Path.Combine(dir,"local.db"));
        session=new Session(db,Icon,dir,test!=null);
        var menu=new ContextMenuStrip();
        menu.Items.Add("打开讲座快报",null,(_,_)=>RestoreWindow());
        menu.Items.Add("暂停自动报名",null,(_,_)=>{if(session.Engine.Data.Running)session.Pause();Post();});
        menu.Items.Add("退出程序",null,(_,_)=>{quitting=true;Close();});
        tray=new NotifyIcon{Icon=Icon,Visible=test==null,Text="讲座快报 · 初始化",ContextMenuStrip=menu};
        if(test==null)session.LocalNotice+=n=>{
            if(!closing)tray.ShowBalloonTip(10000,"讲座快报 · "+n.Kind,
                n.Kind=="报名成功"?"已在学校本人名单中确认。打开讲座记录查看。":n.Content,
                n.Kind is "报名成功" or "连接已恢复"?ToolTipIcon.Info:ToolTipIcon.Warning);
        };
        tray.DoubleClick+=(_,_)=>RestoreWindow();
        if(test==null){
            awaken=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\LectureQuick3-Show");
            SystemEvents.PowerModeChanged+=Power;
            System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged+=Network;
        }else{ShowInTaskbar=false;Opacity=0;}
        if(trayStart)Opacity=0;
        Shown+=Initialize;
        timer.Tick+=Tick;
        FormClosing+=(_,e)=>{
            if(!quitting&&test==null&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}
        };
        FormClosed+=(_,_)=>{
            closing=true;timer.Stop();
            if(test==null){
                SystemEvents.PowerModeChanged-=Power;
                System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged-=Network;
            }
            tray.Visible=false;tray.Dispose();awaken?.Dispose();session.Dispose();db.Dispose();
        };
    }
    void RestoreWindow(){Opacity=1;Show();WindowState=FormWindowState.Normal;Activate();Post();}
    void Power(object sender,PowerModeChangedEventArgs e){if(e.Mode==PowerModes.Resume)Wake();}
    void Network(object? sender,System.Net.NetworkInformation.NetworkAvailabilityEventArgs e)=>Wake();
    void Wake(){if(!closing && IsHandleCreated)try{BeginInvoke(()=>session.OnResume());}catch{}}
    async void Initialize(object? sender,EventArgs ev)
    {
        try{
            var environment=await CoreWebView2Environment.CreateAsync(null,Path.Combine(dir,"Interface"));
            await ui.EnsureCoreWebView2Async(environment);
            web=ui.CoreWebView2;
            web.Settings.AreDevToolsEnabled=false;web.Settings.AreHostObjectsAllowed=false;
            web.Settings.AreDefaultContextMenusEnabled=false;web.Settings.AreBrowserAcceleratorKeysEnabled=false;
            web.Settings.IsStatusBarEnabled=false;web.Settings.IsPasswordAutosaveEnabled=false;
            web.Settings.IsGeneralAutofillEnabled=false;web.Settings.IsZoomControlEnabled=false;
            web.NewWindowRequested+=(_,e)=>e.Handled=true;
            web.NavigationStarting+=(_,e)=>{if(!e.Uri.StartsWith("data:text/html",StringComparison.Ordinal)&&e.Uri!="about:blank")e.Cancel=true;};
            web.WebMessageReceived+=Request;
            web.ProcessFailed+=(_,_)=>{if(!closing) {ready=false;web.NavigateToString(Assets.Html());}};
            web.NavigateToString(Assets.Html());
            if(trayStart&&test==null){Hide();Opacity=1;}
            timer.Start();
            if(test!=null){await UiCheck(test);return;}
            if(session.Engine.Data.Running)await session.Open(false);
        }
        catch(Exception ex){
            if(test!=null){File.WriteAllText(Path.Combine(test,"error.txt"),ex.ToString());Environment.ExitCode=1;}
            else MessageBox.Show("无法启动界面。请检查 WebView2 运行时和磁盘空间。\n"+ex.GetType().Name,Text);
            quitting=true;Close();
        }
    }
    async void Tick(object? sender,EventArgs ev)
    {
        if(closing)return;
        try{
            if(awaken?.WaitOne(0)==true)RestoreWindow();
            var now=Bjt.Now;
            if(test==null){session.ObserveTimer(now);await session.Pulse();}
            if(closing)return;
            if(now-pushed>=500 && (Visible || now-pushed>=2000))Post(false);
        }catch{session.FailClosed();}
    }
    string State(MonitorEngine e,long now)
    {
        if(session.Fatal)return "fault";
        if(session.ChangedAccount!=null)return "account";
        if(!session.Connected)return "idle";
        if(e.Data.RetryAfter>now)return "limited";
        if(session.PendingLogin)return "auth";
        if(!e.CanRead(now))return e.Issue==""?"loading":"fault";
        return e.Data.Running?"running":e.Data.Approved?"pause":"review";
    }
    void Post(bool force=true,string reply="",bool ok=false)
    {
        if(closing||!ready)return;
        var e=session.Engine;
        // A per-window number invalidates stale forms without exposing the account to the UI.
        if(rendered!=e){rendered=e;scope++;force=true;}
        long now=pushed=Bjt.Now;
        var state=State(e,now);
        if(test==null)tray.Text="讲座快报 · "+(state switch{"running"=>"监控正常","auth"=>"等待登录","limited"=>"等待限流解除","fault"=>"连接异常","loading"=>"正在检查","account"=>"账号变更",_=>"未运行"});
        if(!Visible && test==null)return;
        bool detail=force||revision!=e.Revision;
        if(Visible || test!=null)revision=e.Revision;
        var status=e.Issue!=""&&session.Connected&&!session.Fatal?e.Issue:session.Status;
        var output=new{
            now,state,status,bound=e.Data.Account!="",active=e.Data.Running,approved=e.Data.Approved,canRead=e.CanRead(now),
            lastList=e.LastList,lastPersonal=e.LastPersonal,healthySince=e.HealthySince,
            interval=e.Intervals.LastOrDefault(),intervals=e.Intervals.ToArray(),decisionP95=MonitorEngine.Percentile(e.Latencies),
            queryP95=MonitorEngine.Percentile(e.Intervals),count=e.Visible.Count,
            today=e.Data.Today.Date==Bjt.Day(now)?e.Data.Today:new Totals(),
            nextRetry=e.Data.RetryAfter,period=session.Period,disconnected=e.Data.Disconnected,
            bot=session.HasBot,autoLogin=session.AutoLogin,startup=session.Startup,singleConsent=e.Data.AllowSessionSwitch,
            rules=e.Data.Rules,logs=detail?e.Recent.Take(150).ToList():null,
            records=detail?e.Data.Entries.Values.OrderByDescending(x=>x.SeenAt).ToArray():null,
            visible=e.Visible.Select(x=>x.Id).ToArray(),feedback=message,scope,reply,ok,setup=e.Data.SetupPending
        };
        web.PostWebMessageAsJson(JsonSerializer.Serialize(output,Bjt.Json));message="";
    }
    static bool Bool(JsonElement el,string key)=>el.TryGetProperty(key,out var node)&&node.ValueKind==JsonValueKind.True;
    static string Field(JsonElement el,string key)=>el.TryGetProperty(key,out var node)&&node.ValueKind==JsonValueKind.String?node.GetString()??"":"";
    async void Request(object? sender,CoreWebView2WebMessageReceivedEventArgs ev)
    {
        if(closing||ev.Source!="about:blank")return;
        try{
            using var d=JsonDocument.Parse(ev.WebMessageAsJson);var cmd=d.RootElement;
            string action=Field(cmd,"action");
            if(action=="ready"){ready=true;Post();return;}
            if(test!=null && action is not ("apply" or "preview"))return;
            if(action=="pause"){session.Pause();Post(reply:action,ok:true);return;}
            if(requesting){message="正在处理上一项操作";Post(reply:action);return;}
            if(!cmd.TryGetProperty("scope",out var n)||!n.TryGetInt32(out int seq)||seq!=scope||rendered!=session.Engine||
               (session.ChangedAccount!=null && action is not ("window" or "switch" or "check" or "reenter" or "export"))){
                message="账号已变化，请重新核对后操作";Post(reply:action);return;
            }
            requesting=true;
            var e=session.Engine;
            bool ok=false;
            try{
                switch(action){
                    case "window":await session.Open(true);break;
                    case "reenter":session.Reenter();break;
                    case "check":if(session.Connected){session.Wake();message="已请求检查，按学校限流时间执行";}else await session.Open(true);break;
                    case "switch":session.AcceptAccount();break;
                    case "start":
                        ok=session.Start();message=ok?"已开启自动报名":"请核对账号、应用条件并等两份学校名单刷新";session.Wake();break;
                    case "apply":
                    case "preview":
                        var rule=cmd.GetProperty("rules").Deserialize<Rules>(Bjt.Json);
                        if(rule==null||!rule.Valid){message="请至少选择一项校区或线上，检查允许时间范围";break;}
                        var filter=new Filter(rule);
                        if(action=="preview"){
                            web.PostWebMessageAsJson(JsonSerializer.Serialize(new{preview=true,
                              rows=e.Visible.Select(r=>new{r.Title,reason=filter.Reject(r,Bjt.Now)??(e.Data.Entries.TryGetValue(r.Id,out var x)&&
                                 (x.EverRegistered||x.OnHold||x.State is "excluded" or "rejected")?x.Reason:r.Seats==0?"已满":"符合条件")})},Bjt.Json));
                            return;
                        }
                        if(e.Data.Account==""&&test==null){message="请先登录学校并核对账号";break;}
                        bool guided=Bool(cmd,"guided")||!e.Data.Approved;
                        e.Apply(rule,Bjt.Now,guided);ok=true;message=guided?"":"条件已保存，回首页开启自动报名";break;
                    case "exclude":e.Exclude(Field(cmd,"id"),Bjt.Now);break;
                    case "prefs":
                        session.Preferences(Bool(cmd,"startup"),Bool(cmd,"login"));
                        bool consent=Bool(cmd,"singleConsent")&&Bool(cmd,"login");
                        if(consent!=e.Data.AllowSessionSwitch)session.SetSessionSwitch(consent);
                        message="已保存到本机";break;
                    case "bot":
                        var bot=new Bot(Field(cmd,"hook").Trim(),Field(cmd,"key").Trim());
                        message=session.SaveBot(bot);ok=session.HasBot && Integrations.Valid(bot);break;
                    case "clearBot":message=session.SaveBot(null);ok=!session.HasBot;break;
                    case "testBot":
                        (message,ok)=await session.TestBot();break;
                    case "export":Export(e);break;
                    case "forget":
                        await session.Forget();message="已清除学校窗口的浏览数据，保留报名记录";break;
                }
            }finally{requesting=false;}
            if(e!=session.Engine){message="学校账号已切换，请重新核对报名条件";Post();return;}
            Post(reply:action,ok:ok);
        }
        catch(Microsoft.Data.Sqlite.SqliteException){session.FailClosed();Post();}
        catch{message="操作未完成，检查本地权限或等待当前操作结束后重试";Post();}
    }
    void Export(MonitorEngine e)
    {
        using var dialog=new SaveFileDialog{Filter="JSON 文件|*.json",FileName=$"LectureQuick-{Bjt.Time(Bjt.Now):yyyyMMdd-HHmmss}.json"};
        if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        var events=db.Read(e.Data.Account,1000);
        // Exclude every free-form field, including business rejection messages.
        var report=new{version="1.1.0",exported=Bjt.Now,stage=State(e,Bjt.Now),
            e.LastList,e.LastPersonal,e.HealthySince,e.Intervals,e.Latencies,e.Data.Today,e.Data.RetryAfter,
            counts=e.Data.Entries.Values.GroupBy(x=>x.State).Select(g=>new{state=g.Key,count=g.Count()}),
            messages=events.Select(x=>new{x.At,x.Kind})};
        File.WriteAllText(dialog.FileName,JsonSerializer.Serialize(report,new JsonSerializerOptions(Bjt.Json){WriteIndented=true}));
        message="已导出，不含身份、标题、链接、密钥及原始响应";
    }
    async Task UiCheck(string dest)
    {
        for(int i=0;i<100&&!ready;i++)await Task.Delay(100);
        if(!ready)throw new Exception("UI could not connect to native message channel");
        async Task Capture(string name)
        {
            await Task.Delay(370);
            using var f=File.Create(Path.Combine(dest,name+".png"));
            await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,f);
        }
        timer.Stop();
        async Task Expect(string expression)
        {
            for(int n=0;n<60;n++){
                if(await web.ExecuteScriptAsync("Boolean("+expression+")")=="true")return;
                await Task.Delay(50);
            }
            throw new Exception("UI check failed: "+expression);
        }
        Task Click(string action)=>web.ExecuteScriptAsync("document.querySelector('[data-act="+action+"]').click()");
        await Expect("stage===1 && !S.active && !S.bound");
        await Capture("first-run");
        await Click("options");
        await Expect("modal.open");await Capture("preferences");
        await web.ExecuteScriptAsync("modal.close()");

        // Only the isolated test database is populated. Native requests other than
        // reading a preview and saving rules have been disabled for this mode.
        var engine=session.Engine;
        var now=Bjt.Now;
        engine.Data.Account="ui-check";
        engine.Roster("ui-check",[],now);engine.List("ui-check",[],now);
        Post();
        await Expect("document.querySelector('[data-act=nextRules]')");
        await Click("nextRules");
        await Expect("stage===2 && document.querySelector('.week')");
        var check=await web.ExecuteScriptAsync("""
            (()=>{
                const cell=document.querySelector('[data-index="140"]');
                cell.dispatchEvent(new PointerEvent('pointerdown',{bubbles:true,button:0,buttons:1}));
                document.querySelector('[data-index="156"]').dispatchEvent(new PointerEvent('pointerover',{bubbles:true,buttons:1}));
                window.dispatchEvent(new PointerEvent('pointerup'));
                return document.querySelectorAll('.cell.filled').length;
            })()
            """);
        if(check!="9")throw new Exception("Drag selection failed: "+check);
        await Capture("rules");
        await Click("preview");await Expect("modal.open");
        await web.ExecuteScriptAsync("modal.close()");
        await Click("apply");await Expect("stage===3 && S.approved && S.setup");
        await Capture("feishu");
        await Click("saveBot");await Expect("document.querySelector('#botResponse').textContent.length>0");
        await web.ExecuteScriptAsync("document.querySelector('#botUrl').value='local';show(page)");
        await Expect("document.querySelector('#botUrl').value==='local'");
        await Click("skipBot");await Expect("modal.open");await Click("accept");
        await Expect("stage===4");await Capture("review");
        await Click("start");await Expect("modal.open && modal.innerText.includes('确认开启')");
        await web.ExecuteScriptAsync("modal.close()");
        if(engine.Data.Running||engine.Data.Entries.Count!=0||session.Connected)throw new Exception("Unexpected side effect");
        await Click("backBot");
        await web.ExecuteScriptAsync("receive({...S,bot:true,feedback:'',reply:'bot',ok:true})");
        await Expect("document.querySelector('#editor').hidden && document.querySelector('[data-act=received]').hidden");
        await Capture("notification");
        await Click("testBot");await Expect("modal.open");await Click("accept");
        await Expect("testing && !received");
        await web.ExecuteScriptAsync("receive({...S,reply:'testBot',ok:false})");
        await Expect("!testing && !accepted && !received");
        await web.ExecuteScriptAsync("receive({...S,reply:'testBot',ok:true})");
        await Expect("accepted && !received && stage===3");
        await Click("received");await Expect("stage===4 && received");
        await web.ExecuteScriptAsync("receive({...S,scope:S.scope+1,state:'account',reply:''})");
        await Expect("stage===1 && !accepted && !received && !modal.open");
        Post();await Expect("S.state!=='account'");
        foreach(string tab in new[]{"home","rules","records","diagnostics"}){
            await web.ExecuteScriptAsync("document.querySelector('[data-tab="+tab+"]').click()");
            await Expect("main.dataset.page==='"+tab+"' && document.documentElement.scrollWidth<=innerWidth");
            if(tab!="rules")await Capture(tab);
            var result=await web.ExecuteScriptAsync("JSON.stringify({tab:main.dataset.page,width:innerWidth,overflow:document.body.scrollWidth>innerWidth})");
            File.AppendAllText(Path.Combine(dest,"ui-check.jsonl"),JsonSerializer.Deserialize<string>(result)+"\n");
        }
        File.WriteAllText(Path.Combine(dest,"ui-pass.txt"),"PASS WebView2, four-step setup, preferences, 3x3 drag, preview, Feishu fields, opt-out, final confirmation and four pages");
        quitting=true;Close();
    }
}
