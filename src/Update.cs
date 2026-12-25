using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;

/// 更新：版本号取自 GitHub 最新发行版的地址。优先下载差异补丁 Voluma-<当前版本>.patch，在内存里合成新程序；
/// 没有对应补丁或本机程序被改动过时，才下载完整的 Voluma.exe。下载内容不落盘，替换前核对产品名和版本号。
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
        var m = Regex.Match(to, @"/releases/tag/v(\d+\.\d+\.\d+)$"); if (!m.Success) throw new IOException("未找到发行版"); var v = new Version(m.Groups[1].Value); Checked = DateTime.Now; Latest = v > Now ? v : null; if (Latest == null) return false;
        Size = Length(Delta); Partial = Size > 0; if (!Partial) Size = Length(Full); return true;
    }
    /// 需要下载的字节数，以及是否为增量
    public static long Size; public static bool Partial; static byte[] ready;
    static string Delta { get { return Source + "/download/v" + Latest + "/Voluma-" + Now + ".patch"; } } static string Full { get { return Source + "/download/v" + Latest + "/Voluma.exe"; } }
    static long Length(string url) { try { var q = Ask(url); q.Method = "HEAD"; using (var a = q.GetResponse()) return a.ContentLength; } catch (WebException) { return 0; } }
    static string New { get { return Core.Exe + ".new"; } } static string Old { get { return Path.ChangeExtension(Core.Exe, ".old.exe"); } }

    /// 准备好新程序的内容（只在内存中）
    public static void Download(Action<int> progress)
    {
        try { using (File.Create(New)) { } } catch (UnauthorizedAccessException) { throw new IOException("程序所在目录不可写"); } finally { Drop(New); }
        ready = null; if (Partial) try { ready = Patch.Apply(File.ReadAllBytes(Core.Exe), Fetch(Delta, progress)); return; } catch (WebException) { } catch (IOException) { } catch (System.ComponentModel.Win32Exception) { } catch (InvalidOperationException) { }
        Partial = false; ready = Fetch(Full, progress);
    }
    static byte[] Fetch(string url, Action<int> progress)
    {
        using (var a = (HttpWebResponse)Ask(url).GetResponse())
        {
            if (a.ResponseUri.Scheme != Scheme) throw new IOException("下载地址不安全"); long all = a.ContentLength; if (all <= 0 || all > 64 << 20) throw new IOException("文件大小异常");
            var b = new byte[all]; int n = 0, k; using (var s = a.GetResponseStream()) while (n < b.Length && (k = s.Read(b, n, b.Length - n)) > 0) { n += k; progress((int)(n * 100L / all)); } if (n != b.Length) throw new IOException("下载不完整"); return b;
        }
    }
    /// 替换并启动新版本；失败时恢复原程序。成功后调用方应立即退出。
    public static void Apply()
    {
        try { File.WriteAllBytes(New, ready); ready = null; var v = FileVersionInfo.GetVersionInfo(New); if (v.ProductName != "Voluma" || new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart) != Latest) throw new IOException("文件校验未通过"); } catch (Exception) { Drop(New); throw; }
        Drop(Old); try { File.Move(Core.Exe, Old); } catch (Exception) { Drop(New); throw; }
        try { File.Move(New, Core.Exe); string d = ""; var a = Environment.GetCommandLineArgs(); int i = Array.IndexOf(a, "--data"); if (i > 0 && i + 1 < a.Length) d = " --data \"" + a[i + 1].TrimEnd('\\') + "\""; using (Process.Start(new ProcessStartInfo(Core.Exe, "--updated " + Process.GetCurrentProcess().Id + d) { UseShellExecute = false })) { } }
        catch (Exception) { Drop(Core.Exe); File.Move(Old, Core.Exe); throw; }
    }
    /// 新版本启动时：等旧进程退出
    public static void Await(string[] args)
    {
        int i = Array.IndexOf(args, "--updated"), id; if (i < 0 || i + 1 >= args.Length || !int.TryParse(args[i + 1], out id)) return;
        try { using (var p = Process.GetProcessById(id)) p.WaitForExit(20000); } catch (ArgumentException) { }
    }
    /// 删除上次更新换下的旧程序；仍被占用时持续重试，下次启动也会再查
    public static void Clean() { for (int i = 0; i < 240 && (File.Exists(Old) || File.Exists(New)); i++) { Drop(Old); Drop(New); System.Threading.Thread.Sleep(500); } }
    static void Drop(string f) { try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
}
