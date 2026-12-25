using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

public class Rule { public string Name, Path, Dst; public string[] Procs = new string[0]; public bool App; }

/// 搬迁顺序：复制 -> 原目录改名 -> 核对 -> 建目录链接 -> 试读 -> 删除改名后的原目录。
/// 任何一步失败都会把原目录恢复原名，数据始终至少有一份完整。
public static partial class Core
{
    public static readonly string Exe = System.Reflection.Assembly.GetEntryAssembly().Location;
    /// 数据目录：程序旁边有 data 文件夹时用它（便携模式），否则放用户目录。
    public static string Dir = DataDir();
    static string DataDir()
    {
        var a = Environment.GetCommandLineArgs(); int i = Array.IndexOf(a, "--data"); if (i > 0 && i + 1 < a.Length) return a[i + 1];
        string d = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Exe), "data"); if (Directory.Exists(d)) return d;
        d = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Voluma"); Directory.CreateDirectory(d); return d;
    }
    public static readonly string Sys = System.IO.Path.GetPathRoot(Environment.SystemDirectory);
    public static readonly string SysName = Sys.Substring(0, 1) + " 盘";
    static bool builtin = true; public static bool Configured;
    public static string[] Res(string n)
    { using (var r = new StreamReader(typeof(Core).Assembly.GetManifestResourceStream(n), Encoding.UTF8)) return r.ReadToEnd().Replace("\r", "").Split('\n'); }
    public static string RulesFile { get { return F("rules.tsv"); } }
    public static string MovedFile { get { return F("moved.tsv"); } }

    // ---- 目标磁盘 ----
    [StructLayout(LayoutKind.Sequential)] struct Query { public int Id, Type, Extra; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr p, uint c, uint f, IntPtr t);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint c, ref Query q, int ql, byte[] o, int ol, out int n, IntPtr v);
    /// 硬盘接口类型。7 是 USB，拔掉后已迁移的软件会找不到数据，所以不能作为目标。
    static int Bus(string root)
    {
        using (var h = CreateFile(@"\\.\" + root.Substring(0, 2), 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        { var q = new Query(); var o = new byte[1024]; int n; return !h.IsInvalid && DeviceIoControl(h, 0x2D1400, ref q, 12, o, o.Length, out n, IntPtr.Zero) && n >= 32 ? BitConverter.ToInt32(o, 28) : 0; }
    }
    /// 不能作为迁移目标时返回原因。
    public static string DriveIssue(string path)
    {
        string root = System.IO.Path.GetPathRoot(path); if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\")) return "需要本地磁盘";
        if (string.Equals(root, Sys, StringComparison.OrdinalIgnoreCase)) return "不能使用系统盘";
        var d = new DriveInfo(root); if (!d.IsReady || d.DriveType != DriveType.Fixed) return "需要固定磁盘"; if (d.DriveFormat != "NTFS") return "需要 NTFS 格式"; if (Bus(root) == 7) return "不支持 USB 移动硬盘"; return null;
    }
    public static List<DriveInfo> Targets() { return DriveInfo.GetDrives().Where(d => { try { return DriveIssue(d.Name) == null; } catch (Exception) { return false; } }).OrderByDescending(d => d.AvailableFreeSpace).ToList(); }
    public static void UseDrive(string root) { CacheRoot = root + "VolumaCache"; InstallRoot = root + "Program Files"; }
    static void NeedTarget(string path) { if (string.IsNullOrEmpty(CacheRoot)) throw new InvalidOperationException("未设置存储位置"); string w = builtin ? DriveIssue(path) : null; if (w != null) throw new InvalidOperationException("存储位置不可用：" + w); }
    static string SettingsFile { get { return System.IO.Path.Combine(Dir, "settings.txt"); } }
    public static string CacheRoot = "";
    public static string InstallRoot = "";
    public const long KeepFree = 10L << 30;
    const string Suffix = ".~moving";

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int GetCurrentPackageFullName(ref int len, StringBuilder name);
    /// 商店应用的子进程写 AppData 会被系统重定向，此时搬迁只对该应用可见。
    public static bool IsPackaged() { int n = 0; return GetCurrentPackageFullName(ref n, null) != 15700; }

    public static void LoadSettings()
    {
        if (!File.Exists(SettingsFile)) return; Configured = true;
        foreach (var l in File.ReadAllLines(SettingsFile, Encoding.UTF8))
        {
            if (l.StartsWith("cache=")) CacheRoot = l.Substring(6);
            if (l.StartsWith("install=")) InstallRoot = l.Substring(8);
            if (l == "builtin=0") builtin = false; int v; if (l.StartsWith("alert=") && int.TryParse(l.Substring(6), out v)) Alert = v; if (l.StartsWith("limit=") && int.TryParse(l.Substring(6), out v) && v > 0) LimitMb = v; if (l == "quiet=0") Quiet = false; if (l == "tray=0") KeepTray = false; if (l == "update=0") AutoUpdate = false; if (l == "divert=1") Diverting = true;
            if (l.StartsWith("approots="))  AppRoots = l.Substring(9).Split('|');
        }
    }
    public static void SaveSettings()
    { Configured = true; File.WriteAllLines(SettingsFile, new[] { "cache=" + CacheRoot, "install=" + InstallRoot, "approots=" + string.Join("|", AppRoots), "alert=" + Alert, "limit=" + LimitMb, "quiet=" + (Quiet ? 1 : 0), "tray=" + (KeepTray ? 1 : 0), "update=" + (AutoUpdate ? 1 : 0), "divert=" + (Diverting ? 1 : 0) }.Concat(builtin ? new string[0] : new[] { "builtin=0" }), Encoding.UTF8); }

    public static List<Rule> Rules() { return Load("rules.tsv"); }
    /// 内置规则加上用户自己的规则；同一位置以用户的为准。
    static List<Rule> Load(string name)
    {
        var own = File.Exists(F(name)) ? File.ReadAllLines(F(name), Encoding.UTF8) : new string[0];
        return Parse(own).Concat(builtin ? Parse(Res(name)) : new List<Rule>()).GroupBy(r => r.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
    }
    static List<Rule> Parse(string[] lines)
    {
        return lines.Where(l => l.Trim() != "" && !l.StartsWith("#"))
            .Select(l => l.Split('\t')).Where(p => p.Length >= 2)
            .Select(p => new Rule { Name = p[0], Path = Environment.ExpandEnvironmentVariables(p[1]).TrimEnd('\\'),
                Procs = p.Length > 2 ? p[2].Split(',').Select(x => x.Trim()).Where(x => x != "").ToArray() : new string[0],
                Dst = p.Length > 3 && p[3] != "" ? p[3].Replace("{I}", InstallRoot).Replace("{D}", InstallRoot == "" ? "" : System.IO.Path.GetPathRoot(InstallRoot).TrimEnd('\\')) : null }).ToList();
    }
    public static void AddRule(string name, string path)
    { File.AppendAllText(RulesFile, name + "\t" + path + "\t\r\n", new UTF8Encoding(false)); }

    public static Dictionary<string, string> Moved()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(MovedFile)) foreach (var l in File.ReadAllLines(MovedFile, Encoding.UTF8))
        { var p = l.Split('\t'); if (p.Length == 2) d[p[0]] = p[1]; }
        return d;
    }
    static void SaveMoved(Dictionary<string, string> d)
    { File.WriteAllLines(MovedFile, d.Select(k => k.Key + "\t" + k.Value), Encoding.UTF8); }

    static string L(string p) { return p.StartsWith(@"\\?\") ? p : @"\\?\" + p; }
    public static bool IsLink(string p)
    { try { return (File.GetAttributes(L(p)) & FileAttributes.ReparsePoint) != 0; } catch (IOException) { return false; } }

    /// 相对路径 -> 大小。遇到内部链接时记入 links，不跟进去。读不了的目录会抛异常，不会被悄悄漏掉。
    public static Dictionary<string, long> Scan(string root, List<string> links)
    {
        var res = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        string b = L(root); var st = new Stack<string>(); st.Push(b);
        while (st.Count > 0)
            foreach (var i in new DirectoryInfo(st.Pop()).EnumerateFileSystemInfos())
            {
                if ((i.Attributes & FileAttributes.ReparsePoint) != 0) { links.Add(i.FullName); continue; }
                string rel = i.FullName.Substring(b.Length);
                if (i is DirectoryInfo) { res[rel + "\\"] = -1; st.Push(i.FullName); } else res[rel] = ((FileInfo)i).Length;
            }
        return res;
    }
    public static long SizeOf(string p)
    { try { return Scan(p, new List<string>()).Values.Where(v => v > 0).Sum(); } catch { return -1; } }

    static int Run(string exe, string args)
    {
        var s = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true };
        using (var p = Process.Start(s)) { p.WaitForExit(); return p.ExitCode; }
    }
    static bool IsAdmin() { return new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator); }
    static void Copy(string a, string b, bool sec)
    {
        int c = Run("robocopy.exe", "\"" + a + "\" \"" + b + "\" /E /COPY:" + (sec && IsAdmin() ? "DATS" : "DAT") + " /DCOPY:DAT /R:1 /W:1 /MT:16 /NFL /NDL /NJH /NJS /NP");
        if (c >= 8) throw new IOException("复制失败，robocopy 代码 " + c);
    }
    static void Same(string a, string b)
    {
        var x = Scan(a, new List<string>()); var y = Scan(b, new List<string>()); long v;
        var bad = x.Where(k => !y.TryGetValue(k.Key, out v) || v != k.Value).Select(k => k.Key).ToList();
        if (bad.Count > 0 || x.Count != y.Count) throw new IOException("核对不一致，例如 " + (bad.FirstOrDefault() ?? "目标多出文件"));
    }
    static void DeleteTree(string p)
    {
        Run("cmd.exe", "/d /c rd /s /q \"" + L(p) + "\"");
        if (Directory.Exists(L(p))) throw new IOException("未能完全删除 " + p);
    }
    public static string Running(Rule r)
    {
        foreach (var n in r.Procs) { var ps = Process.GetProcessesByName(n); if (ps.Length > 0) return n; }
        return ExesUnder(r.Path);
    }
    static string TargetFor(string src)
    {
        string prof = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string rel = src.StartsWith(prof + "\\", StringComparison.OrdinalIgnoreCase) ? src.Substring(prof.Length + 1) : src.Replace(":", "");
        return System.IO.Path.Combine(CacheRoot, rel);
    }
    static long Free(string p) { return new DriveInfo(System.IO.Path.GetPathRoot(p)).AvailableFreeSpace; }

    public static string Move(Rule r, bool automatic = false)
    {
        if (IsPackaged()) throw new InvalidOperationException("当前环境会重定向 AppData，请直接双击运行本程序");
        string src = r.Path, dst = r.Dst ?? TargetFor(src), old = src + Suffix;
        if (!Directory.Exists(src)) return "不存在，跳过";
        if (IsLink(src)) return "已迁移"; NeedTarget(dst);
        var run = Using(r); if (run.Count > 0) throw new LockedException(run); run = Holders(src); if (run.Count > 0) throw new LockedException(run);
        if (Directory.Exists(L(old))) throw new IOException("上次残留 " + old + "，请先检查");
        if (automatic && (!r.App || !IsAppPath(src) || Kept(System.IO.Path.GetFileName(src)) || !TargetOk(InstallRoot)))
            throw new InvalidOperationException("安装目录不可用或不在自动换盘范围内");
        if (!automatic && Directory.Exists(L(dst)) && Directory.EnumerateFileSystemEntries(L(dst)).Any()) throw new IOException("目标已有内容 " + dst);
        if (r.App) { string why = AppBlock(src); if (why != null) throw new InvalidOperationException(why); }
        var links = new List<string>(); long size = Scan(src, links).Values.Where(v => v > 0).Sum();
        if (links.Count > 0) throw new IOException("内部含链接，未迁移：" + links[0]);
        if (Free(dst) - size < KeepFree) throw new IOException("目标盘空间不足（需保留 10 GB）");
        if (automatic) dst = Divert.Reserve(src, InstallRoot, System.IO.Path.GetFileName(src));
        else Directory.CreateDirectory(dst);
        bool renamed = false, linked = false;
        try
        {
            Copy(src, dst, r.App);
            try { Directory.Move(src, old); } catch (IOException) { var w = Holders(src); if (w.Count > 0) throw new LockedException(w); throw; } renamed = true; // 有文件被占用时会在这里失败
            Same(old, dst);
            if (Run("cmd.exe", "/d /c mklink /J \"" + src + "\" \"" + dst + "\"") != 0 || !IsLink(src)) throw new IOException("建立链接失败");
            linked = true;
            string probe = System.IO.Path.Combine(src, ".keeper-probe"); File.WriteAllText(probe, "ok");
            if (!File.Exists(System.IO.Path.Combine(dst, ".keeper-probe"))) throw new IOException("链接没有指向目标");
            File.Delete(probe);
            var m = Moved(); m[src] = dst; SaveMoved(m);
        }
        catch
        {
            if (linked) Directory.Delete(src, false);
            if (renamed) Directory.Move(old, src);
            DeleteTree(dst); throw;
        }
        DeleteTree(old);
        return "已迁移 " + Gb(size);
    }

    public static string Restore(Rule r)
    {
        if (IsPackaged()) throw new InvalidOperationException("请直接双击运行本程序");
        string dst, src = r.Path, tmp = src + Suffix; var m = Moved();
        if (!IsLink(src) || !m.TryGetValue(src, out dst)) return "未迁移";
        if (Directory.Exists(tmp) || File.Exists(tmp) || IsLink(tmp)) throw new IOException("还原临时目录已存在，请先检查");
        if (r.App)
        {
            if (!IsAppPath(src) || !Divert.PointsTo(src, dst)) throw new IOException("安装链接已改变，请先检查");
            var links = new List<string>(); Scan(dst, links);
            if (links.Count > 0) throw new IOException("应用目录含内部链接，未还原");
        }
        var run = Using(r); if (run.Count > 0) throw new LockedException(run); run = Holders(dst); if (run.Count > 0) throw new LockedException(run);
        long size = SizeOf(dst);
        if (Free(src) - size < (2L << 30)) throw new IOException(SysName + "空间不足，无法还原");
        try { Copy(dst, tmp, r.App); Same(dst, tmp); } catch { DeleteTree(tmp); throw; }
        if (r.App && !Divert.PointsTo(src, dst)) throw new IOException("安装链接已改变，已保留副本");
        Directory.Delete(src, false);
        try { Directory.Move(tmp, src); }
        catch
        {
            if (r.App && !Directory.Exists(src)) Divert.Reconnect(src, dst);
            throw;
        }
        m.Remove(src); SaveMoved(m); DeleteTree(dst);
        return "已还原 " + Gb(size);
    }
    public static string Gb(long b) { return b < 0 ? "读取失败" : (b / 1073741824.0).ToString("0.00") + " GB"; }

    /// 新装开发工具的缓存：只处理原位置还没有数据、且用户没自己设过的变量。
    public static List<string> ApplyEnv()
    {
        string lo = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), pr = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var log = new List<string>();
        NeedTarget(CacheRoot); var items = new[] {
            new[]{"PIP_CACHE_DIR","pip",lo+@"\pip"}, new[]{"NUGET_PACKAGES","nuget",pr+@"\.nuget\packages"},
            new[]{"HF_HOME","huggingface",pr+@"\.cache\huggingface"}, new[]{"TORCH_HOME","torch",pr+@"\.cache\torch"},
            new[]{"BUN_INSTALL_CACHE_DIR","bun",lo+@"\none"}, new[]{"YARN_CACHE_FOLDER","yarn",lo+@"\Yarn\Cache"} };
        foreach (var i in items)
        {
            if (Environment.GetEnvironmentVariable(i[0], EnvironmentVariableTarget.User) != null || Environment.GetEnvironmentVariable(i[0], EnvironmentVariableTarget.Machine) != null) { log.Add(i[0] + " 已有设置，不改"); continue; }
            if (Directory.Exists(i[2]) && SizeOf(i[2]) > 0) { log.Add(i[0] + " 原位置已有数据，不改：" + i[2]); continue; }
            string t = System.IO.Path.Combine(CacheRoot, "tools", i[1]); Directory.CreateDirectory(t);
            Environment.SetEnvironmentVariable(i[0], t, EnvironmentVariableTarget.User); log.Add(i[0] + " = " + t);
        }
        string temp = System.IO.Path.Combine(CacheRoot, "Temp"); Directory.CreateDirectory(temp);
        string bak = F("temp-original.txt");
        if (!File.Exists(bak)) File.WriteAllText(bak, Environment.GetEnvironmentVariable("TEMP", EnvironmentVariableTarget.User));
        Environment.SetEnvironmentVariable("TEMP", temp, EnvironmentVariableTarget.User);
        Environment.SetEnvironmentVariable("TMP", temp, EnvironmentVariableTarget.User);
        log.Add("TEMP/TMP = " + temp + "（新启动的程序生效）");
        return log;
    }

    /// 找出 AppData 下还没收录、名字像缓存、超过 200 MB 的目录。
    public static List<KeyValuePair<string, long>> Discover()
    {
        var known = Rules().Select(r => r.Path).ToList(); var res = new List<KeyValuePair<string, long>>();
        string[] words = { "cache", "updater", "gpucache", "code cache", "crashpad", "logs", "log", "temp", "tmp" };
        string[] skip = { @"\microsoft", @"\packages", @"\temp", @"\claude", @"\voluma" };
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) })
        {
            var q = new Queue<KeyValuePair<string, int>>(); q.Enqueue(new KeyValuePair<string, int>(root, 0));
            while (q.Count > 0)
            {
                var c = q.Dequeue(); DirectoryInfo[] subs;
                try { subs = new DirectoryInfo(c.Key).GetDirectories(); } catch { continue; }
                foreach (var s in subs)
                {
                    if ((s.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (c.Value == 0 && skip.Any(k => ("\\" + s.Name).StartsWith(k, StringComparison.OrdinalIgnoreCase))) continue;
                    if (known.Any(k => (s.FullName + "\\").StartsWith(k + "\\", StringComparison.OrdinalIgnoreCase))) continue;
                    string n = s.Name.ToLowerInvariant();
                    if (words.Any(w => n == w || n.EndsWith("-" + w) || n.EndsWith("_" + w) || n.EndsWith("cache")))
                    { long z = SizeOf(s.FullName); if (z > 200L << 20) res.Add(new KeyValuePair<string, long>(s.FullName, z)); }
                    else if (c.Value < 3) q.Enqueue(new KeyValuePair<string, int>(s.FullName, c.Value + 1));
                }
            }
        }
        return res.OrderByDescending(k => k.Value).ToList();
    }

    /// 识别安装包类型，返回 {类型, 要运行的程序, 参数}；类型为 null 表示认不出。
    public static string[] InstallerPlan(string file)
    {
        string name = System.IO.Path.GetFileNameWithoutExtension(file);
        string clean = System.Text.RegularExpressions.Regex.Replace(name, @"(?i)[-_ .]*(setup|install(er)?|x64|x86|win(dows)?(64|32)?|amd64|v?\d+(\.\d+)+).*$", "").Trim(' ', '-', '_', '.');
        string dir = System.IO.Path.Combine(InstallRoot, clean == "" ? name : clean);
        if (file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
            return new[] { "MSI", "msiexec.exe", string.Format("/i \"{0}\" INSTALLDIR=\"{1}\" INSTALLFOLDER=\"{1}\" APPDIR=\"{1}\" TARGETDIR=\"{1}\"", file, dir) };
        var buf = new byte[4 << 20]; int n;
        using (var f = File.OpenRead(file)) n = f.Read(buf, 0, buf.Length);
        string s = Encoding.ASCII.GetString(buf, 0, n);
        if (s.Contains("Inno Setup") || s.Contains("I\0n\0n\0o\0 \0S\0e\0t\0u\0p")) return new[] { "Inno Setup", file, "/DIR=\"" + dir + "\"" };
        if (s.Contains("Nullsoft") || s.Contains("NullsoftInst")) return new[] { "NSIS", file, "/D=" + dir };
        return new[] { null, file, "" };
    }
}
