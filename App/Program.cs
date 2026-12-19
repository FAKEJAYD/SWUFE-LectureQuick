using System.Diagnostics;
using System.Reflection;
using System.Text;
using Microsoft.Web.WebView2.Core;

namespace LectureQuick;

static class Assets
{
    public static Stream Open(string name)=>Assembly.GetExecutingAssembly().GetManifestResourceStream(name)??throw new FileNotFoundException(name);
    public static string Read(string name){using var reader=new StreamReader(Open(name),Encoding.UTF8);return reader.ReadToEnd();}
    public static string Html()=>Read("index.html").Replace("/*APP_CSS*/",Read("styles.css")).Replace("/*APP_JS*/",Read("app.js"));
}

static class Program
{
    internal const string Installer="https://developer.microsoft.com/microsoft-edge/webview2/#download";
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        bool testing=args.Length==2 && args[0]=="--offline-ui-test";
        using var mutex=new Mutex(true,testing?"Local\\LectureQuick3-OfflineTest":"Local\\LectureQuick3",out bool first);
        if(!first){if(!testing && EventWaitHandle.TryOpenExisting(@"Local\LectureQuick3-Show",out var show)){show.Set();show.Dispose();}return;}
        var folder=testing?Path.Combine(Path.GetFullPath(args[1]),"test-"+Guid.NewGuid().ToString("N")):
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LectureQuick","v3");
        try
        {
            Directory.CreateDirectory(folder);
            try{_ = CoreWebView2Environment.GetAvailableBrowserVersionString();}
            catch(WebView2RuntimeNotFoundException){
                if(testing)throw;
                if(MessageBox.Show("需要微软 WebView2 才能显示学校网页。是否打开微软官方下载页？安装 Evergreen 运行时后再打开讲座快报即可。","缺少 WebView2",MessageBoxButtons.YesNo, MessageBoxIcon.Information)==DialogResult.Yes)
                    Process.Start(new ProcessStartInfo(Installer){UseShellExecute=true});
                return;
            }
            using var main=new MainWindow(folder,testing?Path.GetFullPath(args[1]):null,args.Contains("--tray"));
            Application.Run(main);
        }
        catch(Exception ex)
        {
            if(testing){File.WriteAllText(Path.Combine(args[1],"error.txt"),ex.ToString());Environment.ExitCode=1;return;}
            MessageBox.Show("启动失败。请检查本地数据目录权限、磁盘空间或 WebView2 运行环境。\n错误类型："+ex.GetType().Name,"讲座快报",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }
}
