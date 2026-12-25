using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;

/// 更新：版本号取自 GitHub 最新发行版的地址，程序直接下载发行版里的 Voluma.exe。
/// 不发送任何本机信息；下载后核对大小、产品名和版本号，再替换自身。
public static class Update
{
#if TEST
    static readonly string Source = Environment.GetEnvironmentVariable("VOLUMA_SOURCE"); const string Scheme = "http";
#else
    const string Source = "https://github.com/a1meon/Voluma/releases", Scheme = "https";
#endif
    public static readonly Version Now = V(typeof(Update).Assembly.GetName().Version);
    /// 有新版本时为新版本号，否则为 null
    public static Version Latest; public static DateTime Checked;
    public static string Page { get { return Source + (Latest == null ? "" : "/tag/v" + Latest); } }
    static Version V(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }

    static HttpWebRequest Ask(string url)
    {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
        var r = (HttpWebRequest)WebRequest.Create(url); r.UserAgent = "Voluma"; r.Timeout = 20000; r.ReadWriteTimeout = 30000; if (r.Proxy != null) r.Proxy.Credentials = CredentialCache.DefaultCredentials; return r;
    }
    public static bool Check()
    {
        var q = Ask(Source + "/latest"); q.Method = "HEAD"; q.AllowAutoRedirect = false; string to; using (var a = q.GetResponse()) to = a.Headers["Location"] ?? "";
        var m = Regex.Match(to, @"/releases/tag/v(\d+\.\d+\.\d+)$"); if (!m.Success) throw new IOException("未找到发行版"); var v = new Version(m.Groups[1].Value); Checked = DateTime.Now; Latest = v > Now ? v : null; return Latest != null;
    }
    static string New { get { return Core.Exe + ".new"; } } static string Old { get { return Path.ChangeExtension(Core.Exe, ".old.exe"); } }

    /// 下载并核对，返回后文件已在程序旁边
    public static void Download(Action<int> progress)
    {
        try { using (File.Create(New)) { } } catch (UnauthorizedAccessException) { throw new IOException("程序所在目录不可写"); }
        try
        {
            using (var a = (HttpWebResponse)Ask(Source + "/download/v" + Latest + "/Voluma.exe").GetResponse())
            {
                if (a.ResponseUri.Scheme != Scheme) throw new IOException("下载地址不安全"); long all = a.ContentLength, n = 0; if (all <= 0 || all > 64 << 20) throw new IOException("文件大小异常");
                using (var s = a.GetResponseStream()) using (var f = File.Create(New)) { var b = new byte[65536]; int k; while ((k = s.Read(b, 0, b.Length)) > 0) { f.Write(b, 0, k); n += k; if (n > all) break; progress((int)(n * 100 / all)); } } if (n != all) throw new IOException("下载不完整");
            }
            var i = FileVersionInfo.GetVersionInfo(New); if (i.ProductName != "Voluma" || new Version(i.FileMajorPart, i.FileMinorPart, i.FileBuildPart) != Latest) throw new IOException("文件校验未通过");
        }
        catch (Exception) { Drop(New); throw; }
    }
    /// 替换并启动新版本；失败时恢复原程序。成功后调用方应立即退出。
    public static void Apply()
    {
        Drop(Old); File.Move(Core.Exe, Old);
        try { File.Move(New, Core.Exe); string d = ""; var a = Environment.GetCommandLineArgs(); int i = Array.IndexOf(a, "--data"); if (i > 0 && i + 1 < a.Length) d = " --data \"" + a[i + 1].TrimEnd('\\') + "\""; using (Process.Start(new ProcessStartInfo(Core.Exe, "--updated " + Process.GetCurrentProcess().Id + d) { UseShellExecute = false })) { } }
        catch (Exception) { Drop(Core.Exe); File.Move(Old, Core.Exe); throw; }
    }
    /// 新版本启动时：等旧进程退出
    public static void Await(string[] args)
    {
        int i = Array.IndexOf(args, "--updated"), id; if (i < 0 || i + 1 >= args.Length || !int.TryParse(args[i + 1], out id)) return;
        try { using (var p = Process.GetProcessById(id)) p.WaitForExit(20000); } catch (ArgumentException) { }
    }
    /// 清理上次更新留下的旧程序
    public static void Clean() { for (int i = 0; i < 20 && (File.Exists(Old) || File.Exists(New)); i++) { Drop(Old); Drop(New); System.Threading.Thread.Sleep(500); } }
    static void Drop(string f) { try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
}
