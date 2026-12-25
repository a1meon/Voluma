using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

/// 内存占用与清理。清理只收回程序暂时不用的内存页，不结束程序；页面再次使用时由系统取回。
public static class Mem
{
    [StructLayout(LayoutKind.Sequential)] struct Status { public int Len, Load; public long Total, Free, PageTotal, PageFree, VTotal, VFree, Ext; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Status s);
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, IntPtr p, int len, out int need);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    static Status Now() { var s = new Status { Len = Marshal.SizeOf(typeof(Status)) }; GlobalMemoryStatusEx(ref s); return s; }
    public static long Total { get { return Now().Total; } } public static long Free { get { return Now().Free; } }
    public static int Front { get { int p; GetWindowThreadProcessId(GetForegroundWindow(), out p); return p; } }
    /// 每个进程的专用内存，与任务管理器的口径一致；无需管理员权限
    public static Dictionary<int, long> Private()
    {
        var d = new Dictionary<int, long>(); int n = 1 << 20, need; IntPtr b = IntPtr.Zero;
        try
        {
            int e; while (true) { b = Marshal.AllocHGlobal(n); e = NtQuerySystemInformation(5, b, n, out need); if (e != unchecked((int)0xC0000004)) break; Marshal.FreeHGlobal(b); b = IntPtr.Zero; n = need + (1 << 18); } if (e != 0) return d;
            for (var p = b; ; ) { d[(int)Marshal.ReadInt64(p, 80)] = Marshal.ReadInt64(p, 8); int next = Marshal.ReadInt32(p); if (next == 0) return d; p += next; }
        }
        finally { if (b != IntPtr.Zero) Marshal.FreeHGlobal(b); }
    }
    public class App { public string Name, Exe; public long Bytes; public List<Proc> Procs; }
    public static List<App> Apps()
    {
        var m = Private(); long z; return Core.All().Where(p => p.Exe != null && Core.CanQuit(p)).GroupBy(p => p.Title, StringComparer.OrdinalIgnoreCase).Select(g => new App { Name = g.Key, Exe = g.Select(p => p.Exe).FirstOrDefault(x => x != null), Procs = g.ToList(), Bytes = g.Sum(p => m.TryGetValue(p.Pid, out z) ? z : 0) }).Where(a => a.Bytes > 20 << 20).OrderByDescending(a => a.Bytes).ToList();
    }
    /// 收回后台进程的闲置内存，跳过系统关键进程和前台程序。返回处理的进程数。
    public static int Trim(int front)
    {
        int n = 0; foreach (var p in Core.All()) { if (p.Pid <= 4 || p.Pid == front || Core.IsVital(p)) continue; var h = OpenProcess(0x1100, false, p.Pid); if (h == IntPtr.Zero) continue; if (EmptyWorkingSet(h)) n++; CloseHandle(h); } return n;
    }
}
