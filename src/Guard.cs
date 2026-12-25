using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

/// 预占链接（转向）与 C 盘新目录监控。
public static partial class Core
{
    public static string[] AppRoots = new[] { "ProgramW6432", "ProgramFiles(x86)" }.Select(Environment.GetEnvironmentVariable).Where(p => !string.IsNullOrEmpty(p)).Distinct().ToArray();
    static string F(string n) { return System.IO.Path.Combine(Dir, n); }
    public static List<Rule> Redirects() { return Load("redirects.tsv"); }

    /// 目录不存在就先建好链接占位；已有数据则走完整的搬迁流程。
    public static string Redirect(Rule r)
    {
        if (IsPackaged()) throw new InvalidOperationException("请直接双击运行本程序");
        if (IsLink(r.Path)) return "已转向";
        if (Directory.Exists(r.Path)) return Move(r);
        string dst = r.Dst ?? TargetFor(r.Path); NeedTarget(dst);
        Directory.CreateDirectory(dst); Directory.CreateDirectory(System.IO.Path.GetDirectoryName(r.Path));
        if (Run("cmd.exe", "/d /c mklink /J \"" + r.Path + "\" \"" + dst + "\"") != 0 || !IsLink(r.Path)) throw new IOException("建立链接失败");
        var m = Moved(); m[r.Path] = dst; SaveMoved(m);
        return "已预占";
    }

    // ---- 装进 Program Files 的软件 ----
    public static bool IsAppPath(string p)
    { return AppRoots.Any(a => string.Equals(System.IO.Path.GetDirectoryName(p), a, StringComparison.OrdinalIgnoreCase)); }
    public static Rule AppRule(string path)
    { return new Rule { Name = "软件-" + System.IO.Path.GetFileName(path), Path = path, Dst = System.IO.Path.Combine(InstallRoot, System.IO.Path.GetFileName(path)), App = true }; }
    static string AppBlock(string src)
    {
        if (!IsAppPath(src)) return "只处理 Program Files 下的软件目录";
        string n = System.IO.Path.GetFileName(src);
        if (System_.Any(k => n.StartsWith(k, StringComparison.OrdinalIgnoreCase))) return "系统或驱动组件";
        if (IsLink(src)) return "已是目录链接";
        var pending = new Stack<DirectoryInfo>(); pending.Push(new DirectoryInfo(src));
        while (pending.Count > 0)
            foreach (var item in pending.Pop().EnumerateFileSystemInfos())
            {
                if ((item.Attributes & FileAttributes.ReparsePoint) != 0) return "内部含链接，未迁移";
                if (item is DirectoryInfo) pending.Push((DirectoryInfo)item);
                else if (item.Extension.Equals(".sys", StringComparison.OrdinalIgnoreCase)) return "含驱动文件，需卸载后重新安装";
            }
        return null;
    }

    // ---- 监控 ----
    public static List<Rule> Pending()
    {
        if (!File.Exists(F("pending.tsv"))) return new List<Rule>();
        return File.ReadAllLines(F("pending.tsv"), Encoding.UTF8).Where(p => p != "" && Directory.Exists(p) && !IsIgnored(p)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(p => IsAppPath(p) ? AppRule(p) : new Rule { Name = "新数据-" + System.IO.Path.GetFileName(p), Path = p }).ToList();
    }
    static void AddPending(string p) { File.AppendAllText(F("pending.tsv"), p + "\r\n", new UTF8Encoding(false)); }

    static IEnumerable<string> DataRoots()
    { return new[] { Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) }; }
    static IEnumerable<string> Subs(string root)
    { try { return new DirectoryInfo(root).GetDirectories().Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0 && !d.Name.EndsWith(Suffix)).Select(d => d.FullName).ToList(); } catch { return new List<string>(); } }

    static HashSet<string> seen; static readonly List<string> growing = new List<string>();
    /// 返回需要提醒的新目录。首次运行只记录现状，不提醒。
    /// Program Files 下的新目录立即返回；AppData 和用户目录下的新目录长到 200 MB 才返回。
    public static List<Rule> Watch(bool checkSizes)
    {
        string file = F("seen.txt"); var hits = new List<Rule>(); bool first = false;
        if (seen == null)
        {
            first = !File.Exists(file);
            seen = new HashSet<string>(first ? new string[0] : File.ReadAllLines(file, Encoding.UTF8), StringComparer.OrdinalIgnoreCase);
            if (File.Exists(F("growing.txt"))) growing.AddRange(File.ReadAllLines(F("growing.txt"), Encoding.UTF8).Where(Directory.Exists));
        }
        var added = new List<string>();
        foreach (var d in AppRoots.SelectMany(Subs)) if (seen.Add(d)) { added.Add(d); if (!first) { AddPending(d); hits.Add(AppRule(d)); } }
        foreach (var d in DataRoots().SelectMany(Subs)) if (seen.Add(d)) { added.Add(d); if (!first) growing.Add(d); }
        if (added.Count > 0) { File.AppendAllLines(file, added, new UTF8Encoding(false)); File.WriteAllLines(F("growing.txt"), growing, new UTF8Encoding(false)); }
        if (checkSizes) foreach (var g in growing.ToList())
        {
            if (!Directory.Exists(g) || IsLink(g)) { growing.Remove(g); continue; }
            if (SizeOf(g) < 200L << 20) continue;
            growing.Remove(g); AddPending(g); hits.Add(Pending().First(r => r.Path.Equals(g, StringComparison.OrdinalIgnoreCase)));
        }
        if (checkSizes) File.WriteAllLines(F("growing.txt"), growing, new UTF8Encoding(false));
        return hits;
    }

    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int a, bool i, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int f, StringBuilder b, ref int n);
    static string ExePath(int pid)
    {
        IntPtr h = OpenProcess(0x1000, false, pid); if (h == IntPtr.Zero) return null;
        try { var b = new StringBuilder(1024); int n = 1024; return QueryFullProcessImageName(h, 0, b, ref n) ? b.ToString() : null; } finally { CloseHandle(h); }
    }
    /// 正在运行、且程序文件就在这个目录里的进程。
    static string ExesUnder(string dir)
    {
        foreach (var p in Process.GetProcesses()) using (p) { string f = p.Id > 4 ? ExePath(p.Id) : null; if (f != null && f.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)) return p.ProcessName; }
        return null;
    }
    static HashSet<int> pids; public static readonly HashSet<string> Launched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    /// 新出现的安装程序（名字像安装包，且不是软件自带的更新程序）。
    public static List<string> NewInstallers()
    {
        var now = Process.GetProcesses(); var res = new List<string>(); var ids = new HashSet<int>();
        foreach (var p in now)
        {
            ids.Add(p.Id);
            if (pids != null && !pids.Contains(p.Id))
            {
                string f = ExePath(p.Id), n = p.ProcessName.ToLowerInvariant();
                if (f != null && (n.Contains("setup") || n.Contains("install")) && !n.Contains("uninst") && LooksLikeDownload(f) && !Launched.Contains(f)) res.Add(f);
            }
            p.Dispose();
        }
        pids = ids; return res.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
    public static bool LooksLikeDownload(string f)
    { return new[] { @"\windows\", @"\program files", @"\programdata\", @"\appdata\", @"\temp\", CacheRoot == "" ? "|" : CacheRoot }.All(k => f.IndexOf(k, StringComparison.OrdinalIgnoreCase) < 0); }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool AutoStart
    {
        get { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("Voluma") != null; }
        set { using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey)) if (value) k.SetValue("Voluma", "\"" + Exe + "\" --tray"); else k.DeleteValue("Voluma", false); }
    }
}
