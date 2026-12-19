using System.Text;
using System.Reflection;
using System.Web;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace LectureQuick;

static class Assets
{
    public static string Read(string name){using var sr=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!);return sr.ReadToEnd();}
}

sealed partial class SchoolWindow
{
    public int Submissions;
    public bool ReplayOne;
    public void ResetReplay(){signed.Clear();ReplayOne=true;}
    public bool Limit,FailOneRead;
    public bool DoubleLogin;
    public int WrongPageLoads,FirstCas,SecondCas;
    public bool RequireSingle;
    public int SinglePrompts;
    public void StartSingleFixture(){WrongPageLoads=FirstCas=SecondCas=0;RequireSingle=true;StartRecoveryFixture();}
    static string VpnForm=>"https://"+AuthenticationHost+"/authserver/login?service="+Uri.EscapeDataString("https://"+Host+"/login?cas_login=true");
    static string StudentForm=>"https://"+Host+StudentLogin+"?service="+Uri.EscapeDataString("https://grsnew.swufe.edu.cn/");
    static string WrongPath=>"https://"+Host+Proxy+"/user/login?redirect="+Uri.EscapeDataString("/dashboard/workplace?dm=kycg_xsjz_xs&mode=2&role=1");
    public void StartRecoveryFixture(){DoubleLogin=true;core.Navigate(VpnForm);}
    public static bool RouteTests(){
        var valid=RecognizeLogin(new Uri(VpnForm))==LoginStep.Vpn &&
            RecognizeLogin(new Uri(StudentForm))==LoginStep.Graduate &&
            RecognizeLogin(new Uri(StudentForm.Split('?')[0]+"?service="+Uri.EscapeDataString("https://grsnew.swufe.edu.cn/dashboard/workplace?dm=kycg_xsjz_xs&mode=2&role=1")))==LoginStep.Graduate;
        return valid&&new[]{VpnForm+"#fragment",VpnForm+"&service=other",VpnForm.Replace("cas_login","other"),
            VpnForm.Replace("https://","http://"),StudentForm+"&ticket=other",StudentForm.Replace("grsnew.","other."),
            WrongPath,StudentForm.Replace(Host,"other.test")}.All(s=>RecognizeLogin(new Uri(s))==LoginStep.None);
    }
    // Simulate the browser autofill flag on an empty, synthetic fixture. No login data.
    static string FormPage(string next)=>"""
         <!doctype html><meta charset="utf-8">
         <input id="password" type="password">
         <button id="login_submit">登 录</button>
         <script>
         const f=document.querySelector('#password');
         const orig=f.matches.bind(f);
         f.matches=s=>s===':autofill'||orig(s);
         document.querySelector('button').onclick=()=>location.replace(
         """+JsonSerializer.Serialize(next)+");</script>";

    readonly List<string> signed=[];
    public List<string> Trace=[];
    public Task SwitchUser()=>core.ExecuteScriptAsync("document.getElementById('mine').__vue__.$store.getters.userInfo.id='different'");
    public uint TestBrowserId=>core.BrowserProcessId;
    public void SimulateRenderFailure(){Crashed=true;CancelFlight();Died?.Invoke();}
    public void FixtureLogin(bool recognized){
        core.Navigate("https://"+Host+LoginPath+"?service="+Uri.EscapeDataString(recognized?"https://gms.swufe.edu.cn/allogene/page/home.htm":"https://lecture-fixture.test/other"));
    }
    public Task<string> RemoveChallenge()=>core.ExecuteScriptAsync("document.getElementById('captcha').remove()");
    public Task<string> VerifyNoClick()=>core.ExecuteScriptAsync("document.body.dataset.clicks||'0'");
    partial void AttachLocalFixture(CoreWebView2 view)
    {
        view.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
        view.WebResourceRequested+=(_,e)=>{
            var u=new Uri(e.Request.Uri);
            if(u.Host!=Host&&u.Host!=AuthenticationHost)throw new Exception("non-fixture request");
            var query=HttpUtility.ParseQueryString(u.Query);int status=200;
            string kind=u.AbsolutePath.Split('/').Last(),body="";
            if(Trace.Count<128)Trace.Add(kind);
            if(kind=="workplace")body=Assets.Read("fixture.html");
            else if(kind=="analysis")body="<!doctype html><p>模拟工作台</p>";
            else if(DoubleLogin && u.AbsolutePath==Proxy+"/user/login"){
                WrongPageLoads++;
                body=WrongPageLoads==1?"<!doctype html><button onclick='location.href=\"/bad\"'>登录</button>":
                    "<!doctype html><script>location.replace("+JsonSerializer.Serialize(StudentForm)+")</script>";
            }
            else if(RequireSingle && u.Host==AuthenticationHost && kind=="login" && query["type"]=="userNameLogin"){
                SinglePrompts++;
                body="""
                    <!doctype html><meta charset="utf-8"><h2>单处登录提示</h2>
                    <p>当前账户已在其他PC端登录会话</p>
                    <button id="replace">踢出以上会话并继续登录</button><button>退出</button>
                    <script>document.getElementById('replace').onclick=()=>location.replace(
                    """+JsonSerializer.Serialize(WrongPath)+");</script>";
            }
            else if(DoubleLogin && u.Host==AuthenticationHost && kind=="login"){FirstCas++;body=FormPage(RequireSingle?VpnForm+"&type=userNameLogin":WrongPath);}
            else if(DoubleLogin && u.AbsolutePath==StudentLogin){SecondCas++;body=FormPage("https://"+Host+Proxy+"/dashboard/analysis");}
            else if(kind=="login")body="""
                <!doctype html><meta charset="utf-8">
                <input id="password" type="password"><input id="captcha" placeholder="验证码">
                <button id="login_submit" onclick="document.body.dataset.clicks='1'">登录</button>
                """;
            else if(kind=="listXsjz"&&Limit){body="{}";status=429;}
            else if(kind=="listXsjz"&&FailOneRead){FailOneRead=false;body="{}";status=503;}
            else if(kind=="listXsjz"){
                int page=int.Parse(query["pageNo"]!);
                var recs=(ReplayOne?new[]{"a"}:new[]{"a","b"}).Where(x=>!signed.Contains(x)).ToList();
                var records=recs.Skip(page-1).Take(1).Select(id=>new{id,mc="样本"+id,jzsjks="2035-01-01 09:00:00",jzsjjs="2035-01-01 11:00:00",jzdd="光华"});
                body=JsonSerializer.Serialize(new{success=true,result=new{current=page,total=recs.Count,records}});
            }
            else if(kind=="list"){
                var records=signed.Select(id=>new{xsjzId=id,jzmc="样本"+id,jzsjks="2035-01-01 09:00:00",jzsjjs="2035-01-01 11:00:00",jzdd="光华"});
                body=JsonSerializer.Serialize(new{success=true,result=new{current=1,total=signed.Count,records}});
            }
            else if(kind=="apply"){
                string id=query["xsjzId"]!;
                if(signed.Contains(id) || (id!="a"&&id!="b"))throw new InvalidOperationException("unexpected submission");
                Submissions++;signed.Add(id);
                body="""{"success":true}""";
            }
            else status=404;
            string headers="Content-Type: "+(kind is "workplace" or "login" or "analysis"?"text/html":"application/json")+"; charset=utf-8\r\nCache-Control: no-store\r\nRetry-After: 120\r\n";
            e.Response=view.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(body)),status,"Fixture",headers);
        };
    }
}

static class Program
{
    [STAThread] public static void Main(string[] args)
    {
        var root=args[0];Directory.CreateDirectory(root);
        var output=Path.Combine(root,"result.txt");
        void Print(string text)=>File.AppendAllText(output,text+"\n");
        void Assert(bool ok,string name){if(!ok)throw new Exception("FAIL "+name);Print("PASS "+name);}
        ApplicationConfiguration.Initialize();
        if(args.Length==2 && args[1] is "--soak" or "--smoke"){
            Application.Run(new BrowserTrial(root,args[1]=="--smoke"));return;
        }
        using Form host=new(){ShowInTaskbar=false,Opacity=0};
        host.Shown+=async(_,_)=>{
            using var w=new SchoolWindow(SystemIcons.Application);
            try{
                using var db=new Store(":memory:");
                var folder=Path.Combine(root,"browser");
                await w.Init(folder,false,false);
                for(int i=0;i<150&&(!w.IsReady||!w.OnPortal);i++)await Task.Delay(100);
                Assert(w.OnPortal && !w.Visible,"isolated hidden student view");
                var id=await w.Identify();
                var m=new MonitorEngine(db,id);
                var t=Bjt.Now;
                m.Apply(Rules.Default,t);
                m.Roster(id,await w.Query(true,id),Bjt.Now);
                var list=await w.Query(false,id);
                Assert(list.Count==2 && list[0].Id=="a" && list[1].Id=="b","two-page response via WebResourceResponseReceived");
                m.List(id,list,Bjt.Now);Assert(w.Submissions==0,"preview is read-only");Assert(m.Start(Bjt.Now),"arm after preview");
                for(int round=0;round<3&&w.Submissions<2;round++){
                    if(round>0){m.Roster(id,await w.Query(true,id),Bjt.Now);list=await w.Query(false,id);m.List(id,list,Bjt.Now);}
                    foreach(var l in list){
                        var job=m.Reserve(l.Id,Bjt.Now);if(job==null)continue;
                        var res=await w.Submit(job,m);m.Finish(job,res,Bjt.Now);
                        Print(l.Id+" receipt="+res.Result+" elapsed="+m.Data.Entries[l.Id].DispatchMs);
                        if(res.Result==Outcome.Accepted)break;
                    }
                }
                Assert(w.Submissions==2&&m.Data.Today.Tried==2,"actual UI triggers two observed requests");
                Assert(m.Data.Today.Confirmed<2,"receipt alone cannot confirm");
                m.Roster(id,await w.Query(true,id),Bjt.Now);
                Assert(m.Data.Today.Confirmed==2,"student roster confirms both");
                w.Limit=true;bool limited=false;
                try{await w.Query(false,id);}catch(SchoolError ex){limited=ex.Kind=="limited"&&ex.DelayMs==120000;}
                Assert(limited,"429 Retry-After");
                w.Limit=false;
                // Local synthetic navigation only. Every replay uses an independent store.
                List<long> measurements=[];
                for(int i=0;i<100;i++){
                    w.ResetReplay();
                    using var memory=new Store(":memory:");
                    var trial=new MonitorEngine(memory,id);
                    trial.Apply(Rules.Default,Bjt.Now);trial.Roster(id,[],Bjt.Now);
                    var available=await w.Query(false,id);
                    trial.List(id,available,Bjt.Now);
                    if(!trial.Start(Bjt.Now))throw new InvalidOperationException("trial not ready");
                    var reservation=trial.Reserve("a",Bjt.Now)!;
                    var result=await w.Submit(reservation,trial);
                    if(result.Result!=Outcome.Accepted||trial.Data.Today.Tried!=1)throw new InvalidOperationException("submission missed");
                    measurements.Add(trial.Data.Entries["a"].DispatchMs);
                }
                measurements.Sort();
                Print($"WebView2 100 local samples / detection-to-observed-request p50={measurements[49]} ms p95={measurements[94]} ms max={measurements.Last()} ms");
                Assert(measurements[94]<100,"100 local browser submissions P95 under 100 ms");
                await w.SwitchUser();
                Assert(!m.Same(await w.Identify(),Bjt.Now)&&!m.Data.Running,"account switch pauses");
                using var second=new Store(":memory:");
                second.Set("automaticLogin","1");
                using var session=new Session(second,SystemIcons.Application,root,true);
                await session.Open(false);
                for(int i=0;i<100&&!session.Engine.CanRead(Bjt.Now);i++){await session.Pulse();await Task.Delay(100);}
                Assert(session.Engine.Visible.Count==2 && !session.Engine.Data.Running && session.Window!.Submissions==0,"read-only first start in complete scheduler");
                session.Engine.Apply(Rules.Default,Bjt.Now);
                Assert(session.Start(),"explicit enable");
                long clock=Bjt.Now;
                for(int i=0;i<120&&session.Engine.Data.Today.Confirmed<2;i++){await session.Pulse();await Task.Delay(80);}
                Print("scheduler duration "+(Bjt.Now-clock)+" ms");
                Assert(session.Engine.Data.Today.Confirmed==2 && session.Window!.Submissions==2 && Bjt.Now-clock<10000,"scheduler reports two verified results, no minute gap");
                session.Pause();
                session.OnResume();await session.Pulse();
                Assert(session.Engine.CanRead(Bjt.Now) && !session.Engine.Data.Running,"resume rechecks both lists and respects pause");
                Assert(SchoolWindow.NavigationIssue(false,0)?.Kind=="navigation" &&
                    SchoolWindow.NavigationIssue(true,503)?.Kind=="navigation" &&
                    SchoolWindow.NavigationIssue(false,429)?.Kind=="limited" &&
                    SchoolWindow.NavigationIssue(true,403)?.Kind=="auth" &&
                    SchoolWindow.NavigationIssue(true,200)==null,"network and limiter are not login prompts");
                Assert(session.Start(),"re-arm local scheduler");
                session.ObserveTimer(Bjt.Now-47425);session.ObserveTimer(Bjt.Now);
                Assert(!session.Engine.CanRead(Bjt.Now)&&session.Engine.Recent[0].Kind=="health","47 second scheduler stall drops stale snapshot");
                await session.Pulse();
                Assert(session.Engine.CanRead(Bjt.Now),"re-read both lists after timer gap");
                var old=session.Window!;
                var process=old.TestBrowserId;
                old.SimulateRenderFailure();
                session.Wake();
                for(int i=0;i<120 && !session.Engine.CanRead(Bjt.Now);i++){await session.Pulse();await Task.Delay(80);}
                var recovered=session.Window!;
                Assert(recovered!=old && old.IsDisposed && recovered.TestBrowserId==process,"replacement on same live WebView2 browser process");
                Assert(session.Engine.CanRead(Bjt.Now)&&session.Engine.Data.Running&&recovered.Submissions==0,"restored two reads without duplicate submission");
                recovered.FixtureLogin(false);
                for(int i=0;i<60&&(recovered.OnPortal||!recovered.IsReady);i++)await Task.Delay(100);
                Assert(!recovered.AtGmsLogin && !await recovered.TryLogin(),"unrecognized login remains manual");
                recovered.FixtureLogin(true);
                for(int i=0;i<80&&(!recovered.AtGmsLogin||!recovered.IsReady);i++)await Task.Delay(100);
                Assert(await recovered.LoginReadiness()=="challenge","authentication challenge detected without clicking");
                for(int i=0;i<80&&!session.PendingLogin;i++){await session.Pulse();await Task.Delay(100);}
                Assert(session.PendingLogin && !session.Engine.Data.LoginTried && !session.Engine.CanRead(Bjt.Now),"interaction blocks registration without using a login attempt");
                await recovered.RemoveChallenge();
                Assert(await recovered.LoginReadiness()=="unfilled" && !await recovered.TryLogin() && await recovered.VerifyNoClick()=="\"0\"","empty form never submitted");
                recovered.Enter();await Task.Delay(120);
                for(int i=0;i<120&&!session.Engine.CanRead(Bjt.Now);i++){await session.Pulse();await Task.Delay(80);}
                Assert(!session.PendingLogin && session.Engine.CanRead(Bjt.Now) && session.Engine.Data.Running && session.Engine.Data.Disconnected==0 && recovered.Submissions==0,"return from manual authentication resumes safely");
                Assert(SchoolWindow.RouteTests(),"allow only expected VPN and student CAS return addresses");
                List<string> localNotifications=[];
                session.LocalNotice+=n=>localNotifications.Add(n.Kind);
                recovered.StartRecoveryFixture();await Task.Delay(300);
                for(int i=0;i<235 && !(recovered.SecondCas>0 && session.Engine.CanRead(Bjt.Now));i++){
                    await session.Pulse();await Task.Delay(85);
                }
                Print($"route first={recovered.FirstCas} wrong={recovered.WrongPageLoads} second={recovered.SecondCas} status={session.Status}");
                Assert(recovered.FirstCas==1 && recovered.WrongPageLoads==2 && recovered.SecondCas==1 && !recovered.Trace.Contains("bad"),"auto-click VPN, refresh wrong page without clicking, auto-click student CAS");
                Assert(recovered.OnPortal && session.Engine.CanRead(Bjt.Now) && session.Engine.Data.LoginStages==0 &&
                    recovered.Submissions==0 && localNotifications.SequenceEqual(["连接已恢复"]),"workbench to student portal and exactly one recovery notice after both fresh reads");
                localNotifications.Clear();
                recovered.StartSingleFixture();await Task.Delay(300);
                for(int i=0;i<125&&!session.PendingLogin;i++){await session.Pulse();await Task.Delay(90);}
                Assert(!session.Engine.Data.AllowSessionSwitch && session.PendingLogin && recovered.SinglePrompts==1 &&
                    recovered.WrongPageLoads==0 && session.Engine.Data.SessionSwitchStages==0 &&
                    localNotifications.SequenceEqual(["需要登录"]),"single sign-on waits by default and requests user confirmation once");
                session.SetSessionSwitch(true);
                for(int i=0;i<225 && !(recovered.SecondCas>0 && session.Engine.CanRead(Bjt.Now));i++){
                    await session.Pulse();await Task.Delay(85);
                }
                Assert(recovered.FirstCas==1&&recovered.SinglePrompts==1&&recovered.WrongPageLoads==2&&recovered.SecondCas==1&&
                    session.Engine.CanRead(Bjt.Now) && session.Engine.Data.SessionSwitchStages==0 &&
                    localNotifications.SequenceEqual(["需要登录","连接已恢复"]),"authorized account completes single-session prompt then second login and recovery once");
                Assert(!second.Load("another").AllowSessionSwitch,"other accounts do not inherit prior consent");
                long stamp=Bjt.Now;
                var recoveredLog=new LogItem(stamp-60000,"recovery","已恢复，两份名单已核对 · 中断 30 秒");
                var missed=new LogItem(stamp-1000,"notice","连接已恢复 · 飞书暂时不可用 · 连接失败");
                Assert(Session.MissedRecovery([missed,recoveredLog],stamp) &&
                    !Session.MissedRecovery([missed,recoveredLog],stamp+3600001) &&
                    !Session.MissedRecovery([new(stamp,"notice","连接已恢复 · 飞书已接收，手机送达待核实"),missed,recoveredLog],stamp) &&
                    !Session.MissedRecovery([new(stamp,"notice","连接已恢复 · 发送结果未知，不重复推送"),missed,recoveredLog],stamp) &&
                    !Session.MissedRecovery([missed,new(stamp-2000,"notice","飞书补送 · 连接已恢复"),recoveredLog],stamp) &&
                    !Session.MissedRecovery([new(stamp,"fault","登录中断"),missed,recoveredLog],stamp),
                    "retry one recent failed recovery after restart, never repeat accepted, uncertain or stale messages");
                Assert(Integrations.Retryable("飞书暂时不可用 · HTTP 503") && !Integrations.Retryable("飞书已接收，手机送达待核实"),"Feishu transient failure retry, accepted message never duplicated");
                var loopback=new Uri("http://127.0.0.1:12345");
                var refused=new HttpRequestException(HttpRequestError.ConnectionError,"local test",new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused));
                Assert(Integrations.LocalProxyDown(loopback,refused) &&
                    !Integrations.LocalProxyDown(new Uri("https://proxy.test/"),refused) &&
                    !Integrations.LocalProxyDown(loopback,new TimeoutException()) &&
                    !Integrations.LocalProxyDown(null,refused),"Feishu direct fallback only for refused loopback proxy");
                session.Pause();
                Assert(!Integrations.Valid(new("https://example.test/test","key")),"reject invalid notification host");
                Assert(session.SaveBot(new("https://open.feishu.cn/open-apis/bot/v2/hook/fixture-only-key","fake-value")).Contains("已加密") &&
                       !second.Get("bot:"+session.Engine.Data.Account)!.Contains("fake-value") &&
                       session.Options.Read(session.Engine.Data.Account)!.Key=="fake-value","Windows protected bot config round-trip with fake secrets");
                Print("PASS complete");
            }
            catch(Exception ex){Print(ex.ToString());Environment.ExitCode=1;}
            finally{Print("trace (first 12) "+string.Join(",",w.Trace.Take(12)));host.Close();}
        };
        Application.Run(host);
    }
}
