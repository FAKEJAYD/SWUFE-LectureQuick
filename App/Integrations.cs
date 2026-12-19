using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace LectureQuick;

sealed record Bot(string Hook,string Key);
readonly record struct Delivery(string Message,bool Accepted=false)
{
    public static implicit operator Delivery(string message)=>new(message);
}
sealed class Integrations(Store store)
{
    static readonly HttpClient Http = new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromSeconds(9)};
    static readonly HttpClient Direct = new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseProxy=false}){Timeout=TimeSpan.FromSeconds(9)};
    internal static bool LocalProxyDown(Uri? proxy,Exception error)
    {
        if(proxy?.IsLoopback!=true)return false;
        return error is HttpRequestException {HttpRequestError:HttpRequestError.ConnectionError}
            && error.GetBaseException() is SocketException {SocketErrorCode:SocketError.ConnectionRefused};
    }
    static async Task<(HttpResponseMessage reply,bool direct)> Post<T>(string url,T body)
    {
        var uri=new Uri(url);
        try{return (await Http.PostAsJsonAsync(uri,body),false);}
        catch(HttpRequestException e) when(uri.Scheme=="https" && uri.Host=="open.feishu.cn" &&
            !HttpClient.DefaultProxy.IsBypassed(uri) && LocalProxyDown(HttpClient.DefaultProxy.GetProxy(uri),e)){
            // A local proxy refused TCP before any request could be sent. Never replay
            // an accepted, timed-out, or otherwise ambiguous POST.
            return (await Direct.PostAsJsonAsync(uri,body),true);
        }
    }
    static readonly byte[] Salt=Encoding.UTF8.GetBytes("LectureQuick.v3/Feishu");
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run", RunName="LectureQuick3";
    static string RunCommand=>"\""+Environment.ProcessPath+"\" --tray";
    public static bool Startup
    {
        get{using var k=Registry.CurrentUser.OpenSubKey(RunKey);return (k?.GetValue(RunName) as string)==RunCommand;}
        set{
            using var k=Registry.CurrentUser.CreateSubKey(RunKey);
            if(value)k.SetValue(RunName,RunCommand);
            else if((k.GetValue(RunName)as string)==RunCommand)k.DeleteValue(RunName,false);
        }
    }
    public bool AutoLogin{get=>store.Get("automaticLogin")=="1";set=>store.Set("automaticLogin",value?"1":"0");}
    public static bool Valid(Bot b)=>Regex.IsMatch(b.Hook,@"\Ahttps://open\.feishu\.cn/open-apis/bot/v2/hook/[a-zA-Z0-9_-]{8,200}\z") &&
                                         !string.IsNullOrWhiteSpace(b.Key) && b.Key.Length<=256;
    public Bot? Read(string account)
    {
        if(account.Length==0)return null;
        var data=store.Get("bot:"+account);
        if(string.IsNullOrEmpty(data))return null;
        try{
            var plain=ProtectedData.Unprotect(Convert.FromBase64String(data),Salt,DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<Bot>(plain);
        }catch{return null;}
    }
    public bool Save(string account,Bot? bot)
    {
        if(account.Length==0 || bot!=null&&!Valid(bot))return false;
        string payload=bot==null?"":Convert.ToBase64String(ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(bot),Salt,DataProtectionScope.CurrentUser));
        store.Set("bot:"+account,payload);return true;
    }
    public static bool Retryable(string result)=>result.StartsWith("飞书暂时不可用",StringComparison.Ordinal);
    public static async Task<Delivery> Send(Bot b,Notice n)
    {
        try{
            if(!Valid(b))return "配置无效";
            string timestamp=DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
            string sign=Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(timestamp+"\n"+b.Key),Array.Empty<byte>()));
            var sent=await Post(b.Hook,new {timestamp,sign,msg_type="text",content=new{text="【讲座快报 · "+n.Kind+"】\n"+n.Content}});
            using var reply=sent.reply;
            var status=(int)reply.StatusCode;
            if(status==429||status>=500)return $"飞书暂时不可用 · HTTP {status}";
            if(!reply.IsSuccessStatusCode)return $"飞书拒绝请求 · HTTP {status}";
            using var d=JsonDocument.Parse(await reply.Content.ReadAsStringAsync());
            if(!d.RootElement.TryGetProperty("code",out var code)||!code.TryGetInt32(out int value))return "发送结果未知，不重复推送";
            return value switch{
                0=>new Delivery(sent.direct?"本机代理拒绝连接，飞书直连已接收，手机送达待核实":"飞书已接收，手机送达待核实",true),
                11232=>"飞书暂时不可用 · 频率受限",
                19021=>"飞书拒绝 · 请核对签名密钥和电脑时间",
                19022=>"飞书拒绝 · IP 不在机器人允许范围",
                19024=>"飞书拒绝 · 请核对机器人关键词",
                _=>$"飞书拒绝 · 代码 {value}，请检查机器人设置"
            };
        }catch(HttpRequestException e) when(e.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError){
            return "飞书暂时不可用 · 连接失败";
        }catch{return "发送结果未知，不重复推送";}
    }
}
