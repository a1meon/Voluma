using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

public class Found { public string Path; public long Size, Date; public bool IsDir; }
public class SearchResult { public int Total; public double Ms; public List<Found> Items = new List<Found>(); public string Ready = ""; }
public class DriveState { public char Letter; public int Files, Dirs, Version; public bool Ready, Live; public string Error = ""; public double Seconds; }
public class WriteAlert { public string Path; public bool New; public long Bytes; }

/// 界面与索引进程之间的连接。界面保持普通权限；索引进程以管理员权限运行，索引只读磁盘；另负责收回闲置内存和安装换盘；只应答启动它的那个进程，并随它退出。
public static class Link
{
    // ---------- 界面端 ----------
    static NamedPipeServerStream pipe; static BinaryWriter to; static readonly Dictionary<int, TaskCompletionSource<byte[]>> wait = new Dictionary<int, TaskCompletionSource<byte[]>>(); static int seq; static Task<bool> starting;
    public static bool Up { get { return pipe != null && pipe.IsConnected; } } public static bool Refused;
    /// 提权是否会弹出确认框。开机启动时只在不会弹框的情况下启动索引进程。
    public static bool Silent { get { using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System")) return k != null && (Convert.ToInt32(k.GetValue("ConsentPromptBehaviorAdmin", 5)) == 0 || Convert.ToInt32(k.GetValue("EnableLUA", 1)) == 0); } }
    public static Task<bool> Start() { if (Up) return Task.FromResult(true); if (starting == null || starting.IsCompleted) starting = Task.Run(() => Open()); return starting; }
    static bool Open()
    {
        string name = "Voluma." + Guid.NewGuid().ToString("N"); var p = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 1 << 16, 1 << 16);
        try { using (Process.Start(new ProcessStartInfo(Core.Exe, "index " + name + " " + Process.GetCurrentProcess().Id + " --data \"" + Core.Dir + "\"") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })) { } }
        catch (System.ComponentModel.Win32Exception) { Refused = true; p.Dispose(); return false; }
        if (!p.WaitForConnectionAsync().Wait(30000)) { p.Dispose(); return false; } Refused = false; to = new BinaryWriter(p, Encoding.UTF8); pipe = p;
        new Thread(() =>
        {
            try { var r = new BinaryReader(p, Encoding.UTF8); while (true) { int id = r.ReadInt32(), n = r.ReadInt32(); var b = r.ReadBytes(n); if (b.Length < n) break; TaskCompletionSource<byte[]> t; lock (wait) { if (wait.TryGetValue(id, out t)) wait.Remove(id); } if (t != null) t.TrySetResult(b); } } catch (Exception) { }
            lock (wait) { foreach (var t in wait.Values) t.TrySetResult(null); wait.Clear(); if (pipe == p) pipe = null; } p.Dispose();
        }) { IsBackground = true }.Start(); return true;
    }
    static Task<byte[]> Ask(params string[] a)
    {
        var t = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously); var p = pipe; if (p == null) { t.SetResult(null); return t.Task; }
        lock (wait) { wait[++seq] = t; try { to.Write(seq); to.Write(string.Join("\0", a)); to.Flush(); } catch (Exception) { wait.Remove(seq); t.TrySetResult(null); } } return t.Task;
    }
    static BinaryReader R(byte[] b) { return new BinaryReader(new MemoryStream(b), Encoding.UTF8); }
    public static async Task<SearchResult> Search(string q, string sort, bool desc, int limit) { var b = await Ask("find", q, sort, desc ? "1" : "0", limit.ToString()); if (b == null || b.Length == 0) return null; var r = R(b); var s = new SearchResult { Total = r.ReadInt32(), Ms = r.ReadDouble(), Ready = r.ReadString() }; int n = r.ReadInt32(); for (int i = 0; i < n; i++) s.Items.Add(new Found { Path = r.ReadString(), Size = r.ReadInt64(), Date = r.ReadInt64(), IsDir = r.ReadBoolean() }); return s; }
    public static async Task<DiskScan> Tree(string root) { var b = await Ask("tree", root.Substring(0, 1)); return b == null || b.Length == 0 ? null : await Task.Run(() => Scanner.Read(new MemoryStream(b))); }
    public static async Task<List<DriveState>> State() { var b = await Ask("state"); var l = new List<DriveState>(); if (b == null || b.Length == 0) return l; var r = R(b); int n = r.ReadInt32(); for (int i = 0; i < n; i++) l.Add(new DriveState { Letter = r.ReadChar(), Ready = r.ReadBoolean(), Live = r.ReadBoolean(), Files = r.ReadInt32(), Dirs = r.ReadInt32(), Version = r.ReadInt32(), Seconds = r.ReadDouble(), Error = r.ReadString() }); return l; }
    public static async Task<long[]> Sizes(IList<string> p, bool waitAll = false) { if (p.Count == 0) return new long[0]; var b = await Ask("size", string.Join("|", p), waitAll ? "1" : "0"); if (b == null || b.Length == 0) return null; var r = R(b); return p.Select(_ => r.ReadInt64()).ToArray(); }
    public static async Task<List<WriteAlert>> Writes(long limit) { var b = await Ask("writes", limit.ToString()); var l = new List<WriteAlert>(); if (b == null || b.Length == 0) return l; var r = R(b); int n = r.ReadInt32(); for (int i = 0; i < n; i++) l.Add(new WriteAlert { Path = r.ReadString(), New = r.ReadBoolean(), Bytes = r.ReadInt64() }); return l; }
    /// 清理内存；索引进程可处理更多应用，未运行时用当前权限
    public static async Task<int> Clean(int front) { var b = await Ask("mem", front.ToString()); return b == null || b.Length < 4 ? await Task.Run(() => Mem.Trim(front)) : BitConverter.ToInt32(b, 0); }
    public static async Task<List<JunkItem>> JunkAdmin() { var b = await Ask("junk"); var l = new List<JunkItem>(); if (b == null || b.Length == 0) return l; var r = R(b); int n = r.ReadInt32(); for (int i = 0; i < n; i++) l.Add(new JunkItem { Id = r.ReadString(), Name = r.ReadString(), Path = r.ReadString(), Size = r.ReadInt64(), Count = r.ReadInt32(), Admin = true }); return l; }
    public static bool DivertActive { get; private set; }
    public static async Task<List<KeyValuePair<string, string>>> Diverted(bool on) { var b = await Ask("divert", on ? "1" : "0", Core.InstallRoot); var l = new List<KeyValuePair<string, string>>(); if (b == null || b.Length == 0) { DivertActive = false; return l; } var r = R(b); DivertActive = r.ReadBoolean(); int n = r.ReadInt32(); for (int i = 0; i < n; i++) l.Add(new KeyValuePair<string, string>(r.ReadString(), r.ReadString())); return l; }
    /// 用管理员权限迁移 Program Files 下的应用。返回 状态|说明：0 完成，1 被占用，2 失败
    public static async Task<string> AppMove(string path) { var b = await Ask("appmove", path, Core.InstallRoot); return b == null || b.Length == 0 ? "1|" : R(b).ReadString(); }
    public static Task Load() { return Ask("load"); } public static Task Drop() { return Ask("drop"); }

    // ---------- 索引进程端 ----------
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetNamedPipeServerProcessId(IntPtr h, out int pid);
    [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr h);
    public static void Trim() { GC.Collect(2, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce; GC.Collect(); using (var p = Process.GetCurrentProcess()) EmptyWorkingSet(p.Handle); }
    static readonly Dictionary<char, Volume> vols = new Dictionary<char, Volume>(); static readonly Dictionary<char, string> errs = new Dictionary<char, string>(); static readonly Dictionary<char, Task> loads = new Dictionary<char, Task>(); static WriteWatch watch; static CancellationTokenSource finding = new CancellationTokenSource(); static bool dropped;
    static void LoadAll()
    {
        lock (vols) { dropped = false; foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && (d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable) && d.DriveFormat == "NTFS")) { char c = d.Name[0]; if (vols.ContainsKey(c) || loads.ContainsKey(c)) continue; loads[c] = Task.Run(() => { try { var v = new Volume(c); v.Update(); lock (vols) { if (dropped) v.Dispose(); else vols[c] = v; errs.Remove(c); } } catch (Exception e) { lock (vols) errs[c] = e.Message; } bool last; lock (vols) { loads.Remove(c); last = loads.Count == 0; } if (last) Trim(); }); } }
    }
    static Volume Get(char c) { Task t; lock (vols) loads.TryGetValue(c, out t); if (t != null) t.Wait(); lock (vols) { Volume v; return vols.TryGetValue(c, out v) ? v : null; } }
    public static int Serve(string name, int parent)
    {
        Process boss; try { boss = Process.GetProcessById(parent); } catch (ArgumentException) { return 1; } var p = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous); p.Connect(15000); int pid; if (!GetNamedPipeServerProcessId(p.SafePipeHandle.DangerousGetHandle(), out pid) || pid != parent) return 2;
        Thread.CurrentThread.Priority = ThreadPriority.AboveNormal; try { watch = new WriteWatch(Core.Sys[0]); } catch (Exception) { }
        var r = new BinaryReader(p, Encoding.UTF8); var w = new BinaryWriter(p, Encoding.UTF8); Action<int, byte[]> send = (id, b) => { lock (w) { try { w.Write(id); w.Write(b.Length); w.Write(b); w.Flush(); } catch (Exception) { Environment.Exit(0); } } };
        new Thread(() => { for (int i = 0; ; i++) { Thread.Sleep(500); if (boss.HasExited) Environment.Exit(0); try { if (watch != null && i % 4 == 0) lock (watch) watch.Poll(); } catch (Exception) { } List<Volume> vs; lock (vols) vs = vols.Values.ToList(); foreach (var v in vs) { bool ok = true; try { ok = v.Update(); } catch (Exception) { ok = false; } if (!ok) { lock (vols) vols.Remove(v.Letter); LoadAll(); } } } }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
        try { while (true) { int id = r.ReadInt32(); var a = r.ReadString().Split('\0'); CancellationToken ct = CancellationToken.None; if (a[0] == "find") { finding.Cancel(); finding = new CancellationTokenSource(); ct = finding.Token; } Task.Run(() => { byte[] b; try { b = Answer(a, ct); } catch (Exception) { b = new byte[0]; } send(id, b); }); } } catch (Exception) { return 0; }
    }
    static byte[] Answer(string[] a, CancellationToken ct)
    {
        var m = new MemoryStream(); var w = new BinaryWriter(m, Encoding.UTF8); List<Volume> vs; lock (vols) vs = vols.Values.ToList();
        if (a[0] == "load") LoadAll();
        else if (a[0] == "drop") { lock (vols) { dropped = true; foreach (var v in vols.Values) v.Dispose(); vols.Clear(); } vs = null; Thread.Sleep(1200); Trim(); }
        else if (a[0] == "mem") w.Write(Mem.Trim(int.Parse(a[1])));
        else if (a[0] == "junk") { var l = Junk.ScanAdmin(); w.Write(l.Count); foreach (var i in l) { w.Write(i.Id); w.Write(i.Name); w.Write(i.Path); w.Write(i.Size); w.Write(i.Count); } }
        else if (a[0] == "divert") { bool active; var l = Divert.Set(a[1] == "1", a[2], out active); w.Write(active); w.Write(l.Count); foreach (var k in l) { w.Write(k.Key); w.Write(k.Value); } }
        else if (a[0] == "appmove") { string s; Core.InstallRoot = a[2]; try { s = "0|" + Core.Move(Core.AppRule(a[1]), true); } catch (LockedException e) { s = "1|" + e.Message; } catch (Exception e) { s = "2|" + e.Message; } w.Write(s); }
        else if (a[0] == "state") { lock (vols) { var ls = vols.Keys.Concat(loads.Keys).Concat(errs.Keys).Distinct().OrderBy(c => c).ToList(); w.Write(ls.Count); foreach (char c in ls) { Volume v; string e; vols.TryGetValue(c, out v); errs.TryGetValue(c, out e); w.Write(c); w.Write(v != null); w.Write(v != null && v.Live); w.Write(v == null ? 0 : v.Files); w.Write(v == null ? 0 : v.Dirs); w.Write(v == null ? 0 : v.Version); w.Write(v == null ? 0 : v.Seconds); w.Write(e ?? ""); } } }
        else if (a[0] == "find")
        {
            var t = Stopwatch.StartNew(); int total = 0, lim = int.Parse(a[4]); var all = new List<Volume.Hit>(); foreach (var v in vs) { int n = 0; all.AddRange(v.Search(a[1], a[2], a[3] == "1", lim, ref n, ct)); total += n; } if (ct.IsCancellationRequested) return new byte[0];
            all = all.OrderBy(h => h.Key).Take(lim).ToList(); w.Write(total); w.Write(t.Elapsed.TotalMilliseconds); w.Write(new string(vs.Select(v => v.Letter).ToArray())); w.Write(all.Count); foreach (var h in all) { w.Write(h.Path); w.Write(h.Size); w.Write(h.Date); w.Write(h.IsDir); }
        }
        else if (a[0] == "tree") { var v = Get(a[1][0]); if (v != null) Scanner.Write(m, v.Tree()); }
        else if (a[0] == "size") { if (a[2] == "1") foreach (var d in DriveInfo.GetDrives()) if (d.IsReady) Get(d.Name[0]); lock (vols) vs = vols.Values.ToList(); foreach (var v in vs) v.Update(); foreach (var s in a[1].Split('|')) { long z = -1; using (var h = Nt.CreateFileW(@"\\?\" + s, 0x80, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero)) { Nt.Info i; if (!h.IsInvalid && Nt.GetFileInformationByHandle(h, out i)) foreach (var v in vs) z = Math.Max(z, v.SizeOf(i.Serial, (long)i.IdHigh << 32 | i.IdLow)); } w.Write(z); } }
        else if (a[0] == "writes") { var l = new List<WriteWatch.Bucket>(); if (watch != null) lock (watch) l = watch.Due(long.Parse(a[1]), 8); w.Write(l.Count); foreach (var b in l) { w.Write(b.Path); w.Write(b.New); w.Write(b.Bytes); } }
        w.Flush(); return m.ToArray();
    }
}
