using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public class Proc { public int Pid; public string Name, Exe; string title; public string Title { get { return title ?? (title = Core.TitleOf(Exe, Name)); } } }
/// 目录被占用。Who 是占用它的程序，界面据此提供“退出并重试”。
public class LockedException : IOException { public readonly List<Proc> Who; public LockedException(List<Proc> w) : base("被占用：" + string.Join("、", w.Select(p => p.Title).Distinct().Take(4))) { Who = w; } }

/// 查找占用目录的程序，以及退出它们。
public static partial class Core
{
    static readonly HashSet<string> Vital = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "System", "Registry", "Idle", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "svchost", "dwm", "explorer", "fontdrvhost", "sihost", "taskhostw", "ctfmon", "RuntimeBroker", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "SearchIndexer", "MsMpEng", "conhost", "spoolsv", "audiodg", "Memory Compression", "Voluma" };
    public static bool IsVital(Proc p) { return Vital.Contains(p.Name) && p.Name != "Voluma"; }
    public static bool CanQuit(Proc p) { return !Vital.Contains(p.Name) && p.Pid != Process.GetCurrentProcess().Id && (p.Exe == null || !p.Exe.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase)); }
    static readonly Dictionary<string, string> titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    /// 程序描述要读程序文件，只在显示时取
    public static string TitleOf(string f, string name)
    {
        if (f == null) return name; string t; lock (titles) if (titles.TryGetValue(f, out t)) return t; try { t = FileVersionInfo.GetVersionInfo(f).FileDescription; } catch (Exception) { } t = string.IsNullOrWhiteSpace(t) || t.Length > 40 ? name : t.Trim(); lock (titles) titles[f] = t; return t;
    }
    static Proc P(Process p) { return new Proc { Pid = p.Id, Name = p.ProcessName, Exe = p.Id > 4 ? ExePath(p.Id) : null }; }
    /// 全部进程的快照，1 秒内共用，避免逐项重复枚举
    static List<Proc> snap; static DateTime snapAt; static readonly object snapLock = new object();
    public static List<Proc> All() { lock (snapLock) { if (snap != null && DateTime.Now - snapAt < TimeSpan.FromSeconds(1)) return snap; var l = new List<Proc>(); foreach (var p in Process.GetProcesses()) using (p) try { l.Add(P(p)); } catch (InvalidOperationException) { } snapAt = DateTime.Now; return snap = l; } }
    /// 使用这些目录的程序：程序文件在目录里，或内置规则注明了对应关系。
    public static List<Proc> Using(IEnumerable<string> dirs, string exe = null)
    {
        var ds = dirs.Where(d => d.Length > 3).Select(d => d.TrimEnd('\\') + "\\").ToList(); if (ds.Count == 0 && exe == null) return new List<Proc>(); var names = new HashSet<string>(Rules().Where(r => r.Procs.Length > 0 && ds.Any(d => (r.Path + "\\").StartsWith(d, StringComparison.OrdinalIgnoreCase))).SelectMany(r => r.Procs), StringComparer.OrdinalIgnoreCase); var l = new List<Proc>();
        foreach (var x in All()) if (names.Contains(x.Name) || x.Exe != null && (ds.Any(d => x.Exe.StartsWith(d, StringComparison.OrdinalIgnoreCase)) || string.Equals(x.Exe, exe, StringComparison.OrdinalIgnoreCase))) l.Add(x);
        return l;
    }
    public static List<Proc> Using(Rule r) { string dst; var d = new List<string> { r.Path }; if (Moved().TryGetValue(r.Path, out dst)) d.Add(dst); var l = Using(d); l.AddRange(All().Where(p => r.Procs.Contains(p.Name, StringComparer.OrdinalIgnoreCase) && l.All(x => x.Pid != p.Pid)).ToList()); return l; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct RmInfo { public int Pid; public System.Runtime.InteropServices.ComTypes.FILETIME Start; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string App; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Svc; public int Type, Status, Session; [MarshalAs(UnmanagedType.Bool)] public bool Restartable; }
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmStartSession(out uint h, int f, StringBuilder key);
    [DllImport("rstrtmgr.dll")] static extern int RmEndSession(uint h);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmRegisterResources(uint h, uint n, string[] f, uint a, IntPtr p, uint s, string[] v);
    [DllImport("rstrtmgr.dll")] static extern int RmGetList(uint h, out uint need, ref uint n, [In, Out] RmInfo[] i, ref uint why);
    /// 正打开着这个目录里文件的程序（系统的重启管理器提供）。
    public static List<Proc> Holders(string dir)
    {
        var l = new List<Proc>(); string[] files; try { files = Scan(dir, new List<string>()).Where(k => k.Value >= 0).Select(k => dir + k.Key).Take(4000).ToArray(); } catch (Exception) { return l; } if (files.Length == 0) return l; uint h; if (RmStartSession(out h, 0, new StringBuilder(64)) != 0) return l;
        try { if (RmRegisterResources(h, (uint)files.Length, files, 0, IntPtr.Zero, 0, null) != 0) return l; uint need, n = 32, why = 0; var a = new RmInfo[n]; int e = RmGetList(h, out need, ref n, a, ref why); if (e == 234) { n = need + 8; a = new RmInfo[n]; e = RmGetList(h, out need, ref n, a, ref why); } if (e != 0) return l; for (int i = 0; i < n; i++) try { using (var p = Process.GetProcessById(a[i].Pid)) l.Add(P(p)); } catch (ArgumentException) { } }
        finally { RmEndSession(h); }
        return l;
    }
    /// 先请程序自己关闭窗口，3 秒后仍未退出的强制结束。返回没能退出的程序名。
    public static List<string> Quit(List<Proc> ps)
    {
        var open = new List<Process>(); var bad = new List<string>(); foreach (var x in ps.Where(CanQuit)) try { var p = Process.GetProcessById(x.Pid); if (x.Exe != null && !string.Equals(ExePath(p.Id), x.Exe, StringComparison.OrdinalIgnoreCase)) { p.Dispose(); continue; } open.Add(p); try { p.CloseMainWindow(); } catch (Exception) { } } catch (ArgumentException) { }
        var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < 3000 && open.Any(p => !Gone(p))) Thread.Sleep(100);
        foreach (var p in open) { if (!Gone(p)) try { p.Kill(); if (!p.WaitForExit(4000)) bad.Add(p.ProcessName); } catch (Exception) { if (!Gone(p)) bad.Add(p.ProcessName); } p.Dispose(); }
        lock (snapLock) snap = null; bad.AddRange(ps.Where(p => !CanQuit(p)).Select(p => p.Title)); return bad.Distinct().ToList();
    }
    static bool Gone(Process p) { try { return p.HasExited; } catch (Exception) { return Process.GetProcesses().All(x => x.Id != p.Id); } }

    // ---- 提醒设置 ----
    /// 0 关闭，1 仅新应用，2 新应用与大量写入
    public static int Alert = 2, LimitMb = 1024; public static bool Quiet = true, KeepTray = true, AutoUpdate = true;
    static HashSet<string> ignored; static HashSet<string> Ign { get { return ignored ?? (ignored = new HashSet<string>(File.Exists(F("ignored.txt")) ? File.ReadAllLines(F("ignored.txt"), Encoding.UTF8) : new string[0], StringComparer.OrdinalIgnoreCase)); } }
    public static List<string> Ignored() { return Ign.ToList(); } public static bool IsIgnored(string p) { return Ign.Contains(p); }
    public static void Ignore(string p, bool on) { if (on) Ign.Add(p); else Ign.Remove(p); File.WriteAllLines(F("ignored.txt"), Ign, new UTF8Encoding(false)); if (on && File.Exists(F("pending.tsv"))) File.WriteAllLines(F("pending.tsv"), File.ReadAllLines(F("pending.tsv"), Encoding.UTF8).Where(l => !l.Equals(p, StringComparison.OrdinalIgnoreCase)), new UTF8Encoding(false)); }
    /// 能安全迁移的才进待处理列表；商店应用和 Microsoft 目录只提醒。
    public static bool Movable(string p) { return IsAppPath(p) ? AppBlock(p) == null : p.IndexOf(@"\AppData\", StringComparison.OrdinalIgnoreCase) > 0 && !new[] { @"\Packages\", @"\Microsoft\", @"\Temp" }.Any(k => (p + "\\").IndexOf(k, StringComparison.OrdinalIgnoreCase) > 0); }
    public static void Note(string p) { if (Pending().All(r => !r.Path.Equals(p, StringComparison.OrdinalIgnoreCase))) AddPending(p); }
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int s);
    /// 正在全屏（游戏、视频、演示）。
    public static bool Fullscreen { get { int s; return SHQueryUserNotificationState(out s) == 0 && (s == 2 || s == 3 || s == 4); } }
}
