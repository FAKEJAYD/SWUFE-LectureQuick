using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LectureQuick;

sealed partial class SchoolWindow : Form
{
#if LOCAL_PORTAL
    const string Host="lecture-fixture.test";
    const string AuthenticationHost="auth.lecture-fixture.test";
#else
    const string Host="webvpn.swufe.edu.cn";
    const string AuthenticationHost="authserver.swufe.edu.cn";
#endif
    partial void AttachLocalFixture(CoreWebView2 view);
    const string Proxy="/https/77726476706e69737468656265737421f7e5529222272643691d8fa9d6502720daf616";
    const string Dashboard=Proxy+"/dashboard/workplace";
    const string Portal="https://"+Host+Dashboard+"?dm=kycg_xsjz_xs&mode=2&role=1";
    const string LoginPath="/https/77726476706e69737468656265737421f1e2559434357a467b1ac7bf8f40253097e41b52087752/authserver/login";
    const string Api="/ky/kycgXsjzXsbm/";
    static readonly string Script=Assets.Read("school.js");
    readonly WebView2 browser=new() {Dock=DockStyle.Fill};
    readonly Label label=new(){Text="请在学校页面完成认证。监控时请勿手动操作报名列表，关闭窗口可回到后台。",Height=38,Dock=DockStyle.Top,
        BackColor=Color.FromArgb(26,25,21),ForeColor=Color.FromArgb(251,248,239),TextAlign=ContentAlignment.MiddleCenter};
    CoreWebView2 core=null!;
    string identity="";
    int epoch;
    bool navigating,disposed;
    ulong? navigation;
    public SchoolError? NavigationError {get;private set;}
    public bool Crashed {get;private set;}
    public bool IsReady=>!disposed && !Crashed && !navigating && core!=null;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool AutoLogin {get;set;}
    public event Action? PageChanged;
    public event Action? Died;
    public event Action<long>? Limited;
    public string Account=>identity.Length==0?"":Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("lq3|"+identity)));
    Uri? LocationUri=>Uri.TryCreate(core?.Source,UriKind.Absolute,out var u)?u:null;
    static bool WebVpn(Uri? u)=>u?.Scheme=="https" && u.Host==Host && u.IsDefaultPort && u.UserInfo=="";
    static bool Trusted(Uri? u)=>WebVpn(u) || u?.Scheme=="https" && u.IsDefaultPort && u.UserInfo=="" && (u.Host==AuthenticationHost||u.Host.EndsWith(".swufe.edu.cn")||u.Host=="swufe.edu.cn");
    public bool OnPortal {
        get{
            var u=LocationUri;if(!WebVpn(u)||u!.AbsolutePath!=Dashboard)return false;
            var q=HttpUtility.ParseQueryString(u.Query);
            return q["dm"]=="kycg_xsjz_xs" && q["role"]=="1";
        }
    }
    public bool AtLanding {
        get{
            var u=LocationUri;
            return WebVpn(u) && ((u!.AbsolutePath==Dashboard && HttpUtility.ParseQueryString(u.Query)["dm"]==null) ||
                u.AbsolutePath.EndsWith("/allogene/page/home.htm",StringComparison.Ordinal) ||
                u.AbsolutePath is "/" or "/index.html" or Proxy+"/" or Proxy+"/dashboard/analysis");
        }
    }
    public enum LoginStep { None=0, Vpn=1, Graduate=2 }
    const string StudentLogin="/http/77726476706e69737468656265737421f1e2559434357a467b1ac7bf8f40253097e41b52087752/authserver/login";
    static bool StudentTarget(string? s)
    {
        if(s==null||!s.StartsWith("/dashboard/workplace?",StringComparison.Ordinal)||s.Contains('#'))return false;
        var args=HttpUtility.ParseQueryString(s[(s.IndexOf('?')+1)..]);
        return args.Count==3 && args["dm"]=="kycg_xsjz_xs" && args["mode"]=="2" && args["role"]=="1";
    }
    public static LoginStep RecognizeLogin(Uri? u)
    {
        if(u==null||u.Scheme!="https"||!u.IsDefaultPort||u.UserInfo!=""||u.Fragment!="")return LoginStep.None;
        var q=HttpUtility.ParseQueryString(u.Query);
        if(q.GetValues("service") is not {Length:1}||q.AllKeys.Any(k=>k is not ("service" or "type"))||
            q["type"] is not (null or "userNameLogin"))return LoginStep.None;
        string service=q["service"]!;
        if(u.Host==AuthenticationHost && u.AbsolutePath=="/authserver/login" &&
           service=="https://"+Host+"/login?cas_login=true")return LoginStep.Vpn;
        if(!WebVpn(u))return LoginStep.None;
        if(u.AbsolutePath==LoginPath && service=="https://gms.swufe.edu.cn/allogene/page/home.htm")return LoginStep.Graduate;
        const string baseUrl="https://grsnew.swufe.edu.cn";
        if(u.AbsolutePath==StudentLogin && (service==baseUrl || service==baseUrl+"/" ||
           (service.StartsWith(baseUrl,StringComparison.Ordinal) && StudentTarget(service[baseUrl.Length..]))))
            return LoginStep.Graduate;
        return LoginStep.None;
    }
    public LoginStep Step=>RecognizeLogin(LocationUri);
    public bool AtGmsLogin=>Step==LoginStep.Graduate;
    public bool VerificationPage=>LocationUri is Uri u && Trusted(u) &&
        u.AbsolutePath.Contains("/authserver/reAuthCheck/",StringComparison.OrdinalIgnoreCase);
    public bool AtWrongLogin=>LocationUri is Uri u && WebVpn(u) && u.Fragment=="" &&
        u.AbsolutePath==Proxy+"/user/login" && (u.Query==""||StudentTarget(HttpUtility.ParseQueryString(u.Query)["redirect"]));
    public bool VpnEntry=>LocationUri is Uri u && WebVpn(u) && u.AbsolutePath=="/login" && u.Query=="";
    public void RefreshSignIn()
    {
        if(!IsReady||!(AtWrongLogin||VpnEntry))return;
        navigation=null;NavigationError=null;navigating=true;CancelFlight();core.Reload();
    }
    sealed class Flight(string name,string? id,int epoch,Action<long>? emitted,Func<bool>? permit)
    {
        public readonly string Name=name;
        public readonly string? Id=id;
        public readonly int Epoch=epoch;
        public readonly Action<long>? Emitted=emitted;
        public readonly Func<bool>? Permit=permit;
        public readonly TaskCompletionSource<string> Response=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Started,Blocked;
        public string? RequestHash;
    }
    Flight? active;
    readonly Dictionary<string,Flight> late=new();
    readonly Dictionary<string,int> positions=new();
    int listPage;

    static SchoolError Changed()=>new("page","学校页已跳转，正在重新核对");
    void CancelFlight()
    {
        epoch++;active?.Response.TrySetException(Changed());active=null;late.Clear();listPage=0;
    }
    public SchoolWindow(Icon icon)
    {
        Icon=icon;Text="学校 · WebVPN  |  讲座快报";Width=1190; Height=830;
        StartPosition=FormStartPosition.CenterScreen; Controls.Add(browser);Controls.Add(label);
        FormClosing+=(_,e)=>{if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}};
    }
    public void Reveal()
    {
        if(!Visible)Show();if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        Activate();
    }
    public async Task Init(string profile,bool show,bool remember)
    {
        if(show)Reveal();
        else { _=Handle;_=browser.Handle; }
        var env=await CoreWebView2Environment.CreateAsync(null,profile);
        if(disposed)return;
        await browser.EnsureCoreWebView2Async(env);
        if(disposed)return;
        core=browser.CoreWebView2;
        core.Settings.AreDevToolsEnabled=false;core.Settings.AreHostObjectsAllowed=false;
        core.Settings.IsWebMessageEnabled=false;core.Settings.IsPasswordAutosaveEnabled=remember;
        core.Settings.IsGeneralAutofillEnabled=false;
        core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
        core.DownloadStarting+=(_,e)=>e.Cancel=true;
        core.NewWindowRequested+=(_,e)=>{
            e.Handled=true;
            if(Uri.TryCreate(e.Uri,UriKind.Absolute,out var u) && Trusted(u))core.Navigate(e.Uri);
        };
        core.NavigationStarting+=(_,e)=>{
            if(!Uri.TryCreate(e.Uri,UriKind.Absolute,out var u)||!Trusted(u)){e.Cancel=true;return;}
            navigation=e.NavigationId;NavigationError=null;
            navigating=true;CancelFlight();PageChanged?.Invoke();
        };
        core.NavigationCompleted+=(_,e)=>{
            // A redirected or cancelled document can complete AFTER its replacement started.
            if(disposed || navigation!=e.NavigationId)return;
            navigation=null;navigating=false;
            NavigationError=NavigationIssue(e.IsSuccess,e.HttpStatusCode);
            PageChanged?.Invoke();
        };
        core.SourceChanged+=(_,e)=>{
            if(disposed||e.IsNewDocument||navigating)return;
            CancelFlight();PageChanged?.Invoke();
        };
        core.ProcessFailed+=(_,e)=>{
            if(e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
            {Crashed=true;CancelFlight();Died?.Invoke();}
        };
        core.AddWebResourceRequestedFilter("https://"+Host+"/*"+Api+"*",CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.Document);
        core.WebResourceRequested+=Request;
        core.WebResourceResponseReceived+=Response;
        AttachLocalFixture(core);
        Enter();
    }
    internal static SchoolError? NavigationIssue(bool success,int status)=>status switch {
        429=>new("limited","学校入口要求降低频率"),
        401 or 403=>new("auth","学校入口要求本人重新认证"),
        >=400=>new("navigation",$"学校入口暂时不可用 · HTTP {status}"),
        _=>success?null:new("navigation","学校入口加载失败，等待重新连接")
    };
    public new void Enter()
    {
        if(core==null||Crashed||disposed)return;
        navigation=null;NavigationError=null;
        if(navigating)core.Stop();
        navigating=true;CancelFlight();core.Navigate(Portal);
    }
    public void Remember(bool yes){if(core!=null&&!disposed&&!Crashed)core.Settings.IsPasswordAutosaveEnabled=yes;}
    public async Task ClearProfile()
    {
        if(core!=null&&!disposed&&!Crashed)await core.Profile.ClearBrowsingDataAsync();
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing&&!disposed){disposed=true;CancelFlight();browser.Dispose();}
        base.Dispose(disposing);
    }
    bool Matches(Uri? u,Flight f)
    {
        if(!WebVpn(u)||f.Epoch!=epoch || !u!.AbsolutePath.StartsWith(Proxy+"/") ||
           !u.AbsolutePath.EndsWith(Api+f.Name,StringComparison.Ordinal))return false;
        if(f.Id==null)return true;
        var key=HttpUtility.ParseQueryString(u.Query)["xsjzId"];
        return key==null || key==f.Id;
    }
    static string Stamp(string uri)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri)));
    void Request(object? sender,CoreWebView2WebResourceRequestedEventArgs e)
    {
        var f=active;
        if(f==null || f.Started || !Uri.TryCreate(e.Request.Uri,UriKind.Absolute,out var u) || !Matches(u,f))return;
        if(f.Permit!=null && !f.Permit()){
            f.Blocked=true;
            e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(),403,"Paused","");
            f.Response.TrySetException(new SchoolError("unsent","提交前已暂停"));return;
        }
        f.Started=true;f.RequestHash=Stamp(e.Request.Uri);
        try{f.Emitted?.Invoke(Bjt.Now);} catch(Exception ex){f.Response.TrySetException(ex);}
    }
    static long RetryMs(CoreWebView2WebResourceResponseView v)
    {
        try{
            var value=v.Headers.GetHeader("Retry-After");
            if(long.TryParse(value,out var seconds))return Math.Clamp(seconds,0,31536000)*1000;
            if(DateTimeOffset.TryParse(value,out var deadline))return Math.Max(0,deadline.ToUnixTimeMilliseconds()-Bjt.Now);
        }catch{}
        return 0;
    }
    async void Response(object? sender,CoreWebView2WebResourceResponseReceivedEventArgs e)
    {
        Flight? f=null;
        try{
            if(disposed || !Uri.TryCreate(e.Request.Uri,UriKind.Absolute,out var uri)||!WebVpn(uri)||
               !uri.AbsolutePath.StartsWith(Proxy+"/"))return;
            var res=e.Response;
            if(res.StatusCode==429 && (uri.AbsolutePath==Dashboard||uri.AbsolutePath.Contains(Api,StringComparison.Ordinal)))
                Limited?.Invoke(RetryMs(res));
            if(!uri.AbsolutePath.Contains(Api,StringComparison.Ordinal))return;
            var key=Stamp(e.Request.Uri);
            if(active is {Started:true} current && Matches(uri,current) && current.RequestHash==key)f=current;
            else if(!late.Remove(key,out f) || !Matches(uri,f))return;
            if(res.StatusCode==429)throw new SchoolError("limited","学校限制访问频率",RetryMs(res));
            if(res.StatusCode is 401 or 403 or 302)throw new SchoolError("expired","学校要求重新认证");
            if(res.StatusCode!=200)throw new SchoolError("server",$"学校服务暂未响应 · HTTP {res.StatusCode}");
            using var stream=await res.GetContentAsync();
            if(stream==null || (stream.CanSeek&&stream.Length>4_000_000))throw SchoolData.Invalid();
            using var reader=new StreamReader(stream,Encoding.UTF8);
            var json=await reader.ReadToEndAsync();
            if(json.Length>4_000_000)throw SchoolData.Invalid();
            if(json.TrimStart().StartsWith('<'))throw new SchoolError("expired","学校返回了登录页面");
            f.Response.TrySetResult(json);
        }catch(Exception ex){f?.Response.TrySetException(ex);}
    }
    sealed record JsAnswer(string Kind,string? Owner=null);
    async Task<JsAnswer> Js(string action,bool personal=false,int page=1,Lecture? row=null)
    {
        var u=LocationUri;var id=epoch;
        bool auth=action is "login" or "loginCheck" or "singleConfirm";
        if(!IsReady || NavigationError!=null || u==null || !(auth?Step!=LoginStep.None:OnPortal))throw Changed();
        var cmd=new {action,personal,page,origin=u.GetLeftPart(UriPartial.Authority),owner=auth||action=="probe"?"":identity,path=u.AbsolutePath,search=u.Query,id=row?.Id,title=row?.Title};
        var result=await core.ExecuteScriptAsync("("+Script+")("+JsonSerializer.Serialize(cmd,Bjt.Json)+")").WaitAsync(TimeSpan.FromSeconds(4));
        if(epoch!=id||disposed)throw Changed();
        var answer=JsonSerializer.Deserialize<JsAnswer>(result,Bjt.Json)??throw SchoolData.Invalid();
        if(answer.Kind=="account")throw new SchoolError("account","账号已变化，等待本人重新确认");
        return answer;
    }
    public async Task<string> LoginReadiness()=>Step!=LoginStep.None&&AutoLogin?(await Js("loginCheck")).Kind:"manual";
    public async Task<bool> TryLogin()=>Step!=LoginStep.None&&AutoLogin&&(await Js("login")).Kind=="invoked";
    public async Task<bool> ContinueSingleLogin(LoginStep expected)=>expected!=LoginStep.None&&Step==expected&&AutoLogin&&
        (await Js("singleConfirm")).Kind=="invoked";
    public async Task<string> Identify()
    {
        var a=await Js("probe");
        if(a.Kind!="ready"||string.IsNullOrEmpty(a.Owner))throw new SchoolError("loading","正在等待学生讲座页面和账号信息");
        identity=a.Owner;return Account;
    }
    internal static SchoolError PageIssue(string state)=>state switch{
        "blocked"=>new("dialog","请在学校窗口处理可见弹窗或检查报名按钮"),
        "account"=>new("account","学校账号发生变化"),
        "format"=>SchoolData.Invalid(),
        _=>new("loading","等待学校名单加载完成")
    };
    async Task WaitReady(bool personal)
    {
        if(personal)return;
        for(int i=0;i<25;i++){
            var a=await Js("open");
            if(a.Kind=="ready")return;
            if(a.Kind!="busy")throw PageIssue(a.Kind);
            await Task.Delay(140);
        }
        throw PageIssue("busy");
    }
    async Task<string> QueryPage(bool personal,int page)
    {
        for(int i=0;i<25;i++){
            var slot=new Flight(personal?"list":"listXsjz",null,epoch,null,null);
            active=slot;
            try{
                var a=await Js("query",personal,page);
                if(a.Kind=="invoked")return await slot.Response.Task.WaitAsync(TimeSpan.FromSeconds(10));
                if(a.Kind!="busy")throw PageIssue(a.Kind);
            }
            finally{if(active==slot)active=null;}
            await Task.Delay(120);
        }
        throw new SchoolError("loading","学校列表仍在加载");
    }
    public async Task<List<Lecture>> Query(bool personal,string expected)
    {
        await WaitReady(personal);
        List<Lecture> result=[];int? total=null;
        if(!personal)positions.Clear();
        for(int page=1;page<=100;page++){
            var raw=await QueryPage(personal,page);
            var part=SchoolData.ReadPage(raw,personal,page);
            if(!personal){listPage=page;foreach(var r in part.Rows)positions[r.Id]=page;}
            if(SchoolData.Append(result,part,ref total)){
                if(await Identify()!=expected)throw PageIssue("account");
                return result;
            }
        }
        throw SchoolData.Invalid();
    }
    public async Task<Receipt> Submit(Work w,MonitorEngine engine)
    {
        var entry=engine.Data.Entries[w.Id];
        if(!positions.TryGetValue(w.Id,out var index))return new(Outcome.Unsent,"场次已变化");
        try{
            if(listPage!=index || listPage==0){
                await WaitReady(false);
                var part=SchoolData.ReadPage(await QueryPage(false,index),false,index);
                listPage=index;
                if(!part.Rows.Contains(entry.Row))return new(Outcome.Unsent,"名单已变化，等待新快照");
            }
        }catch(SchoolError ex)when(ex.Kind=="loading"){return new(Outcome.Unsent,ex.Message);}
        var slot=new Flight("apply",w.Id,epoch,t=>engine.Sent(w,t),()=>engine.CanSend(w,Bjt.Now) && Account==engine.Data.Account);
        if(!engine.CanSend(w,Bjt.Now)||!OnPortal || Account!=engine.Data.Account)return new(Outcome.Unsent,"条件或页面已变化");
        active=slot;
        try{
            var a=await Js("apply",false,1,entry.Row);
            if(a.Kind!="invoked"&&!slot.Started)return new(Outcome.Unsent,PageIssue(a.Kind).Message);
            if(!slot.Response.Task.IsCompleted && await Task.WhenAny(slot.Response.Task,Task.Delay(1600))!=slot.Response.Task){
                if(slot.RequestHash!=null){
                    late[slot.RequestHash]=slot;
                    _=ReadLate(slot,engine,w);
                }
                listPage=0;
                return new(Outcome.Unknown,"等待服务器回执");
            }
            var json=await slot.Response.Task;
            listPage=0;
            return SchoolData.ReadReceipt(json);
        }catch(SchoolError ex)when(ex.Kind is "unsent" or "account"){
            if(ex.Kind=="account"&&engine.Data.Running)engine.Pause(Bjt.Now,"学校账号发生变化");
            return new(slot.Started?Outcome.Unknown:Outcome.Unsent,ex.Message);
        }
        finally{if(active==slot)active=null;}
    }
    async Task ReadLate(Flight f,MonitorEngine engine,Work work)
    {
        try{
            var response=await f.Response.Task.WaitAsync(TimeSpan.FromSeconds(95));
            if(!disposed && f.Epoch==epoch && engine.Data.Account==Account)
                engine.Finish(work,SchoolData.ReadReceipt(response),Bjt.Now);
        }catch(SchoolError e)when(e.Kind=="limited"){Limited?.Invoke(e.DelayMs);}
        catch{ /* No usable receipt. The durable hold remains. */ }
        finally{if(f.RequestHash!=null)late.Remove(f.RequestHash);}
    }
}
