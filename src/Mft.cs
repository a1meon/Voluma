using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

static unsafe class Nt
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern SafeFileHandle CreateFileW(string n, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr t);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool DeviceIoControl(SafeFileHandle h, uint code, void* i, int il, void* o, int ol, out int n, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool ReadFile(SafeFileHandle h, byte* b, int n, out int got, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetFilePointerEx(SafeFileHandle h, long to, IntPtr np, int how);
    [DllImport("kernel32.dll")] public static extern byte* VirtualAlloc(IntPtr a, IntPtr n, uint t, uint p);
    [DllImport("kernel32.dll")] public static extern bool VirtualFree(byte* a, IntPtr n, uint t);
    [StructLayout(LayoutKind.Sequential)] public struct FileId { public int Size, Type; public long Id, Pad; }
    [DllImport("kernel32.dll", SetLastError = true)] public static extern SafeFileHandle OpenFileById(SafeFileHandle vol, ref FileId id, uint access, uint share, IntPtr sec, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern int GetFinalPathNameByHandleW(SafeFileHandle h, StringBuilder b, int n, int f);
    [DllImport("kernel32.dll")] public static extern bool GetFileSizeEx(SafeFileHandle h, out long n);
    [StructLayout(LayoutKind.Sequential)] public struct Info { public uint Attr, c1, c2, a1, a2, w1, w2, Serial, SizeHigh, SizeLow, Links, IdHigh, IdLow; }
    [DllImport("kernel32.dll")] public static extern bool GetFileInformationByHandle(SafeFileHandle h, out Info i);
    public static SafeFileHandle Volume(char d, uint flags = 0)
    { var h = CreateFileW(@"\\.\" + d + ":", 0x80000000, 3, IntPtr.Zero, 3, flags, IntPtr.Zero); if (h.IsInvalid) throw new IOException("无法读取 " + d + " 盘，错误 " + Marshal.GetLastWin32Error()); return h; }
}

/// 变更日志游标。只读，不创建也不修改日志。
unsafe class Journal
{
    readonly SafeFileHandle h; long id, next; readonly byte[] buf = new byte[1 << 18]; public bool Live;
    public struct Change { public long Frn; public uint Reason; }
    /// replay：往回多读一段。主文件表是直接从磁盘读的，最近的改动可能还在系统缓存里，靠日志补上。
    public Journal(SafeFileHandle volume, long replay = 0)
    { h = volume; var o = new byte[80]; int n; fixed (byte* p = o) { Live = Nt.DeviceIoControl(h, 0x900F4, null, 0, p, 80, out n, IntPtr.Zero); if (Live) { id = *(long*)p; next = Math.Max(*(long*)(p + 8), *(long*)(p + 16) - replay); if (replay > 0) next = Math.Min(*(long*)(p + 16), Math.Max(*(long*)(p + 8), Align(next, *(long*)(p + 8)))); } } }
    /// 日志只能从记录边界开始读；4 KB 页首总是边界
    static long Align(long n, long first) { long a = n & ~4095L; return a < first ? first : a; }
    /// 读取上次之后的变更；日志被重建或覆盖时返回 null，需要重新读取。
    public List<Change> Read()
    {
        var res = new List<Change>(); if (!Live) return res; long* q = stackalloc long[5];
        while (true)
        {
            q[0] = next; ((uint*)q)[2] = 0xFFFFFFFF; ((uint*)q)[3] = 0; q[2] = 0; q[3] = 0; q[4] = id; int n;
            fixed (byte* p = buf)
            {
                if (!Nt.DeviceIoControl(h, 0x900BB, q, 40, p, buf.Length, out n, IntPtr.Zero)) { Live = false; return null; }
                long to = *(long*)p; int at = 8; while (at + 60 <= n) { byte* r = p + at; int len = *(int*)r; if (len <= 0) break; if (*(ushort*)(r + 4) == 2) res.Add(new Change { Frn = *(long*)(r + 8), Reason = *(uint*)(r + 40) }); at += len; }
                if (n <= 8 || to == next) { next = to; return res; } next = to; if (res.Count > 2000000) return res;
            }
        }
    }
}

/// 一块 NTFS 磁盘的内存索引。直接读取主文件表（MFT），之后按变更日志更新。
public unsafe class Volume : IDisposable
{
    public readonly char Letter; public int Files, Dirs, Version; public double Seconds; public bool Live { get { return log != null && log.Live; } }
    uint[] parent, time, off; long[] size; byte[] len, flag, pool; int poolUsed, count; uint serial; readonly SafeFileHandle vol; Journal log; int recSize;
    readonly ReaderWriterLockSlim gate = new ReaderWriterLockSlim(); const int Root = 5; const byte Used = 1, Dir = 2;
    static readonly byte[] Fold = Enumerable.Range(0, 256).Select(i => (byte)(i >= 'A' && i <= 'Z' ? i + 32 : i)).ToArray();

    struct Rec { public bool Ok, IsDir, HasData, Wof, Link, Off; public uint Parent, Time; public long Size; public byte* Name; public int NameLen; public long Base; }
    static Rec Parse(byte* p, int rs)
    {
        var r = new Rec(); if (*(uint*)p != 0x454C4946) return r; ushort uo = *(ushort*)(p + 4), uc = *(ushort*)(p + 6), fl = *(ushort*)(p + 22); if ((fl & 1) == 0 || uo + uc * 2 > rs) return r;
        ushort mark = *(ushort*)(p + uo); for (int i = 1; i < uc && i * 512 <= rs; i++) { ushort* e = (ushort*)(p + i * 512 - 2); if (*e == mark) *e = *(ushort*)(p + uo + i * 2); }
        r.Ok = true; r.IsDir = (fl & 2) != 0; r.Base = *(long*)(p + 32) & 0xFFFFFFFFFFFF; int at = *(ushort*)(p + 20), ns = 9;
        while (at + 24 <= rs)
        {
            byte* a = p + at; uint type = *(uint*)a; if (type == 0xFFFFFFFF) break; int al = *(int*)(a + 4); if (al < 24 || at + al > rs) break; bool non = a[8] != 0; int nl = a[9]; byte* v = non ? null : a + *(ushort*)(a + 20); int vl = non ? 0 : *(int*)(a + 16); if (!non && (v + vl > a + al || vl < 0)) { at += al; continue; }
            if (type == 0x10 && vl >= 36) { r.Time = Secs(*(long*)(v + 8)); r.Off = (*(uint*)(v + 32) & 0x401000) != 0; }
            else if (type == 0x30 && vl >= 66) { int k = v[65], c = v[64]; if (k != 2 && 66 + c * 2 <= vl && ns == 9) { ns = k; r.Parent = *(uint*)v; r.Name = v + 66; r.NameLen = c; } }
            else if (type == 0x80 && nl == 0) { if (!non) { r.HasData = true; if (!r.Wof) r.Size = vl; } else if (*(long*)(a + 16) == 0) { r.HasData = true; if (!r.Wof) r.Size = (*(ushort*)(a + 12) & 0x8001) != 0 && al >= 72 ? *(long*)(a + 64) : *(long*)(a + 48); } }
            else if (type == 0x80 && nl == 17) { char* w = (char*)(a + *(ushort*)(a + 10)); if (w[0] == 'W' && w[3] == 'C' && (!non || *(long*)(a + 16) == 0)) { r.Wof = r.HasData = true; r.Size = non ? *(long*)(a + 48) : vl; } }
            else if (type == 0xC0 && vl >= 4) { uint t = *(uint*)v; r.Link = t == 0xA0000003 || t == 0xA000000C; }
            at += al;
        }
        if (r.Off) r.Size = 0; return r;
    }
    static uint Secs(long ft) { long s = ft / 10000000 - 11644473600; return s < 0 ? 0 : s > uint.MaxValue ? uint.MaxValue : (uint)s; }
    static long Ft(uint s) { return s == 0 ? 0 : (s + 11644473600L) * 10000000; }

    /// 从 0 号记录解析主文件表自身的分布；碎片多时分布信息会延续到扩展记录里。返回 起始簇、磁盘簇、簇数。
    static List<long[]> Extents(SafeFileHandle vol, uint type, int rs, int cluster)
    {
        var res = new List<long[]>(); var ids = new List<long> { 0 }; var buf = new byte[rs + 64];
        for (int k = 0; k < ids.Count; k++) fixed (byte* o = buf)
            {
                long id = ids[k]; int n; if (!Nt.DeviceIoControl(vol, 0x90068, &id, 8, o, buf.Length, out n, IntPtr.Zero)) throw new IOException("无法读取主文件表，错误 " + Marshal.GetLastWin32Error()); byte* p = o + 12; int at = *(ushort*)(p + 20);
                while (at + 24 <= rs && *(uint*)(p + at) != 0xFFFFFFFF)
                {
                    byte* a = p + at; uint t = *(uint*)a; int al = *(int*)(a + 4); if (al < 24) break;
                    if (t == 0x20 && k == 0) { byte[] list; if (a[8] == 0) { list = new byte[*(int*)(a + 16)]; Marshal.Copy((IntPtr)(a + *(ushort*)(a + 20)), list, 0, list.Length); } else { var runs = new List<long[]>(); Runs(a, runs); int need = (int)*(long*)(a + 48); list = new byte[runs.Sum(r => r[2]) * cluster]; int got = 0; byte* b = Nt.VirtualAlloc(IntPtr.Zero, new IntPtr(list.Length), 0x3000, 4); foreach (var r in runs) { ReadAt(vol, r[1] * cluster, b, (int)r[2] * cluster); Marshal.Copy((IntPtr)b, list, got, (int)r[2] * cluster); got += (int)r[2] * cluster; } Nt.VirtualFree(b, IntPtr.Zero, 0x8000); Array.Resize(ref list, need); }
                        fixed (byte* l = list) for (int x = 0; x + 26 <= list.Length; ) { int el = *(ushort*)(l + x + 4); if (el < 26) break; long to = *(long*)(l + x + 16) & 0xFFFFFFFFFFFF; if (*(uint*)(l + x) == type && !ids.Contains(to)) ids.Add(to); x += el; } }
                    if (t == type && a[8] != 0 && a[9] == 0) Runs(a, res); at += al;
                }
            }
        return res.OrderBy(r => r[0]).ToList();
    }
    static void Runs(byte* a, List<long[]> res)
    {
        long vcn = *(long*)(a + 16), lcn = 0; byte* r = a + *(ushort*)(a + 32), end = a + *(int*)(a + 4);
        while (r < end && *r != 0) { int lb = *r & 15, ob = *r >> 4; r++; long n = 0, o = 0; for (int i = 0; i < lb; i++) n |= (long)r[i] << 8 * i; r += lb; for (int i = 0; i < ob; i++) o |= (long)r[i] << 8 * i; if (ob > 0 && ob < 8 && (r[ob - 1] & 0x80) != 0) o |= -1L << 8 * ob; r += ob; lcn += o; if (ob > 0) res.Add(new[] { vcn, lcn, n }); vcn += n; }
    }
    static void ReadAt(SafeFileHandle h, long pos, byte* b, int n) { int got; if (!Nt.SetFilePointerEx(h, pos, IntPtr.Zero, 0) || !Nt.ReadFile(h, b, n, out got, IntPtr.Zero) || got != n) throw new IOException("读取磁盘失败，错误 " + Marshal.GetLastWin32Error()); }

    void Fetch(SafeFileHandle h, long first, int n, byte* b, byte[] map)
    {
        var o = new byte[recSize + 64]; long want = first + n - 1; fixed (byte* p = o) while (want >= first)
            { int got; if (!Nt.DeviceIoControl(h, 0x90068, &want, 8, p, o.Length, out got, IntPtr.Zero)) return; long id = *(long*)p & 0xFFFFFFFFFFFF; if (id < first) return; Buffer.MemoryCopy(p + 12, b + (id - first) * recSize, recSize, recSize); lock (map) map[id >> 3] |= (byte)(1 << (int)(id & 7)); want = id - 1; }
    }
    public Volume(char letter)
    {
        Letter = letter; var sw = System.Diagnostics.Stopwatch.StartNew(); vol = Nt.Volume(letter); var vd = new byte[128]; int n; long valid; int cluster;
        fixed (byte* p = vd) { if (!Nt.DeviceIoControl(vol, 0x90064, null, 0, p, 128, out n, IntPtr.Zero)) throw new IOException("不是 NTFS"); serial = *(uint*)p; cluster = *(int*)(p + 44); recSize = *(int*)(p + 48); valid = *(long*)(p + 56); }
        if (cluster < recSize) throw new IOException("不支持的簇大小"); log = new Journal(vol, 8 << 20); count = (int)(valid / recSize); int cap = count + count / 8 + 4096;
        parent = new uint[cap]; time = new uint[cap]; off = new uint[cap]; size = new long[cap]; len = new byte[cap]; flag = new byte[cap];
        // 位图标出哪些记录在用，整段空闲的不读
        var map = new byte[count / 8 + cluster]; int have = 0; byte* bb = Nt.VirtualAlloc(IntPtr.Zero, new IntPtr(1 << 20), 0x3000, 4); bool slow = false;
        try { foreach (var e in Extents(vol, 0xB0, recSize, cluster)) for (long c = 0; c < e[2] && have < map.Length; ) { int k = (int)Math.Min(e[2] - c, (1 << 20) / cluster); ReadAt(vol, (e[1] + c) * cluster, bb, k * cluster); int m = Math.Min(k * cluster, map.Length - have); Marshal.Copy((IntPtr)bb, map, have, m); have += m; c += k; } } catch (IOException) { slow = true; } finally { Nt.VirtualFree(bb, IntPtr.Zero, 0x8000); }
        const int Step = 1 << 20; var jobs = new List<long[]>(); int per = cluster / recSize; // 起始记录、磁盘位置、字节数
        // 有些磁盘不允许整盘直读，改为让文件系统逐条返回记录
        if (slow) for (long i = 0; i < count; i += Step / recSize) jobs.Add(new[] { i, -1, Math.Min(Step, (count - i) * recSize) });
        else foreach (var e in Extents(vol, 0x80, recSize, cluster)) for (long c = 0; c < e[2]; c += Step / cluster)
            {
                long k = Math.Min(e[2] - c, Step / cluster), first = (e[0] + c) * per, last = Math.Min(first + k * per, count); while (first < last && !Any(map, first, per)) first += per; while (last > first && !Any(map, last - per, per)) last -= per;
                if (first < last) jobs.Add(new[] { first, (e[1] + c) * cluster + (first - (e[0] + c) * per) * recSize, (last - first + per - 1) / per * cluster });
            }
        var names = new byte[jobs.Count][]; var used = new int[jobs.Count]; var ext = new ConcurrentBag<Tuple<long, long, bool, bool>>(); var extName = new ConcurrentBag<Tuple<long, uint, byte[]>>(); int nextJob = -1; Exception bad = null;
        var ts = Enumerable.Range(0, Math.Max(2, Math.Min(8, Environment.ProcessorCount / 2))).Select(_ => new Thread(() =>
        {
            byte* b = Nt.VirtualAlloc(IntPtr.Zero, new IntPtr(Step), 0x3000, 4);
            try
            {
                using (var h = Nt.Volume(letter, slow ? 0u : 0x20000000)) { int j; while (bad == null && (j = Interlocked.Increment(ref nextJob)) < jobs.Count)
                {
                    var job = jobs[j]; if (slow) Fetch(h, job[0], (int)(job[2] / recSize), b, map); else ReadAt(h, job[1], b, (int)job[2]); var nb = new byte[32768]; int at = 0;
                    for (int i = 0; i * recSize < job[2]; i++)
                    {
                        long id = job[0] + i; if (id >= count) break; if ((map[id >> 3] >> (int)(id & 7) & 1) == 0) continue; var r = Parse(b + (long)i * recSize, recSize); if (!r.Ok) continue;
                        if (r.Base != 0) { if (r.HasData) ext.Add(Tuple.Create(r.Base, r.Size, r.Wof, true)); if (r.Name != null) { var t = new byte[r.NameLen * 3]; int tl; fixed (byte* tp = t) tl = Encoding.UTF8.GetBytes((char*)r.Name, r.NameLen, tp, t.Length); Array.Resize(ref t, tl); extName.Add(Tuple.Create(r.Base, r.Parent, t)); } continue; }
                        if (id < 24 && id != Root) continue; if (at + 768 > nb.Length) Array.Resize(ref nb, nb.Length * 2); int l = 0; if (r.Name != null) fixed (byte* np = nb) l = Math.Min(255, Encoding.UTF8.GetBytes((char*)r.Name, r.NameLen, np + at, 768));
                        parent[id] = r.Parent; time[id] = r.Time; size[id] = r.IsDir ? 0 : r.Size; off[id] = (uint)at; len[id] = (byte)l; flag[id] = (byte)(Used | (r.IsDir ? Dir : 0)); at += l;
                    }
                    names[j] = nb; used[j] = at;
                } }
            }
            catch (Exception e) { bad = e; } finally { Nt.VirtualFree(b, IntPtr.Zero, 0x8000); }
        }) { IsBackground = true }).ToList(); ts.ForEach(t => t.Start()); ts.ForEach(t => t.Join()); if (bad != null) throw bad;
        pool = new byte[used.Sum() + (1 << 20)]; for (int j = 0; j < jobs.Count; j++) { Buffer.BlockCopy(names[j], 0, pool, poolUsed, used[j]); long to = Math.Min(count, jobs[j][0] + jobs[j][2] / recSize); for (long i = jobs[j][0]; i < to; i++) if (flag[i] != 0) off[i] += (uint)poolUsed; poolUsed += used[j]; names[j] = null; }
        foreach (var e in extName) if (e.Item1 < count && (flag[e.Item1] & Used) != 0 && len[e.Item1] == 0) { parent[e.Item1] = e.Item2; Name(e.Item1, e.Item3); }
        foreach (var e in ext.OrderBy(e => e.Item3)) if (e.Item1 < count && flag[e.Item1] == Used && (size[e.Item1] == 0 || e.Item3)) size[e.Item1] = e.Item2;
        for (int i = 24; i < count; i++) if (flag[i] != 0 && (len[i] == 0 || parent[i] == 11)) flag[i] = 0; // 文件系统自用
        for (int i = 24; i < count; i++) { if (flag[i] == Used) { Files++; Up(i, size[i]); } else if (flag[i] != 0) Dirs++; }
        Seconds = sw.Elapsed.TotalSeconds;
    }
    static bool Any(byte[] m, long first, int n) { for (long i = first; i < first + n; i++) if (i >= 0 && i >> 3 < m.Length && (m[i >> 3] >> (int)(i & 7) & 1) != 0) return true; return false; }
    void Name(long id, byte[] n) { int l = Math.Min(255, n.Length); if (l <= len[id] && len[id] > 0) { Buffer.BlockCopy(n, 0, pool, (int)off[id], l); len[id] = (byte)l; return; } if (poolUsed + l > pool.Length) Array.Resize(ref pool, pool.Length + (4 << 20)); Buffer.BlockCopy(n, 0, pool, poolUsed, l); off[id] = (uint)poolUsed; len[id] = (byte)l; poolUsed += l; }
    void Up(long id, long add) { if (add == 0) return; uint p = parent[id]; for (int g = 0; g < 128 && p < size.Length; g++) { size[p] += add; if (p == Root) return; p = parent[p]; } }

    public string PathOf(uint id)
    { var s = new List<string>(); for (int g = 0; g < 128 && id != Root; g++) { if (id >= count || flag[id] == 0) return null; s.Add(Encoding.UTF8.GetString(pool, (int)off[id], len[id])); id = parent[id]; } s.Reverse(); return Letter + ":\\" + string.Join("\\", s); }

    // ---------- 实时更新 ----------
    /// 返回 false 表示日志已断，需要重建索引。
    readonly object updating = new object(); bool stale;
    public bool Update() { lock (updating) { if (!stale && !Apply()) stale = true; return !stale; } }
    bool Apply()
    {
        if (log == null || !log.Live) return true; var ch = log.Read(); if (ch == null) return false; if (ch.Count == 0) return true; Version++; var buf = new byte[recSize + 64];
        foreach (var part in ch.Select(c => c.Frn).Distinct().Select((f, i) => new { f, i }).GroupBy(x => x.i / 500, x => x.f))
        { gate.EnterWriteLock(); try { foreach (long f in part) One(f, buf); } finally { gate.ExitWriteLock(); } }
        return true;
    }
    void One(long frn, byte[] buf)
    {
        long id = frn & 0xFFFFFFFFFFFF; if (id < 24) return; int n; if (id >= size.Length) { int cap = (int)id + 65536; Array.Resize(ref parent, cap); Array.Resize(ref time, cap); Array.Resize(ref off, cap); Array.Resize(ref size, cap); Array.Resize(ref len, cap); Array.Resize(ref flag, cap); }
        fixed (byte* p = buf)
        {
            var r = new Rec(); if (Nt.DeviceIoControl(vol, 0x90068, &id, 8, p, buf.Length, out n, IntPtr.Zero) && (*(long*)p & 0xFFFFFFFFFFFF) == id) r = Parse(p + 12, recSize);
            bool was = flag[id] != 0; long old = size[id]; if (!r.Ok || r.Base != 0) { if (!was) return; Up(id, -old); if (flag[id] == Used) Files--; else Dirs--; flag[id] = 0; size[id] = 0; return; }
            if (r.Name == null && !was) return; if (r.Name != null && r.Parent == 11) return; if (id >= count) count = (int)id + 1;
            long now = r.IsDir ? old : r.HasData ? r.Size : Ask(frn, old); if (!was) { if (r.IsDir) { Dirs++; now = 0; } else Files++; }
            if (was) Up(id, -old); if (r.Name != null) { var t = new byte[r.NameLen * 3]; int tl; fixed (byte* tp = t) tl = Encoding.UTF8.GetBytes((char*)r.Name, r.NameLen, tp, t.Length); Array.Resize(ref t, tl); if (tl != len[id] || !Same(id, t)) Name(id, t); parent[id] = r.Parent; }
            flag[id] = (byte)(Used | (r.IsDir ? Dir : 0)); size[id] = now; time[id] = r.Time; Up(id, now);
        }
    }
    bool Same(long id, byte[] t) { for (int i = 0; i < t.Length; i++) if (pool[off[id] + i] != t[i]) return false; return true; }
    long Ask(long frn, long old) { var f = new Nt.FileId { Size = 24, Id = frn }; using (var h = Nt.OpenFileById(vol, ref f, 0x80, 7, IntPtr.Zero, 0x02200000)) { long s; return !h.IsInvalid && Nt.GetFileSizeEx(h, out s) ? s : old; } }

    // ---------- 查询 ----------
    public class Hit { public string Path; public long Size, Date, Key; public bool IsDir; }
    static bool Glob(byte* n, int nl, byte[] g) { int i = 0, j = 0, star = -1, back = 0; while (i < nl) { if (j < g.Length && (g[j] == '?' || g[j] == Fold[n[i]])) { i++; j++; } else if (j < g.Length && g[j] == '*') { star = j++; back = i; } else if (star >= 0) { j = star + 1; i = ++back; } else return false; } while (j < g.Length && g[j] == '*') j++; return j == g.Length; }
    /// 所有词都要出现在名称里；含 * 或 ? 的词按通配符匹配整个名称；含 \ 的词匹配路径。
    public List<Hit> Search(string query, string sort, bool desc, int limit, ref int total, CancellationToken stop)
    {
        var words = query.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); if (words.Length == 0) return new List<Hit>(); var paths = words.Where(w => w.Contains("\\")).ToArray();
        var terms = words.Select(w => w.Contains("\\") ? w.Substring(w.LastIndexOf('\\') + 1) : w).Where(w => w != "").Select(w => Encoding.UTF8.GetBytes(w)).ToArray(); var glob = terms.Select(t => t.Contains((byte)'*') || t.Contains((byte)'?')).ToArray(); int sum = 0; var all = new List<KeyValuePair<long, uint>>();
        gate.EnterReadLock();
        try
        {
            const int Part = 65536; Parallel.For(0, count / Part + 1, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, () => new List<KeyValuePair<long, uint>>(), (part, st, mine) =>
            {
                if (stop.IsCancellationRequested) { st.Stop(); return mine; } int from = Math.Max(24, part * Part), to = Math.Min(count, (part + 1) * Part), c = 0;
                fixed (byte* pl = pool) for (int i = from; i < to; i++)
                    {
                        if (flag[i] == 0) continue; byte* n = pl + off[i]; int nl = len[i], rank = 3; bool ok = true;
                        for (int k = 0; k < terms.Length && ok; k++)
                        {
                            var t = terms[k]; if (glob[k]) { ok = Glob(n, nl, t); continue; } int m = t.Length, lim = nl - m, at = -1; byte t0 = t[0]; for (int x = 0; x <= lim; x++) { if (Fold[n[x]] != t0) continue; int y = 1; while (y < m && Fold[n[x + y]] == t[y]) y++; if (y == m) { at = x; break; } }
                            if (at < 0) ok = false; else if (k == 0) rank = at == 0 ? nl == m || n[m] == '.' ? 0 : 1 : 2;
                        }
                        if (!ok) continue; if (paths.Length > 0) { string p = PathOf((uint)i); if (p == null || paths.Any(w => p.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0)) continue; } c++;
                        long key = sort == "Date" ? time[i] : sort == "Name" ? Head(n, nl) : sort == "Size" ? size[i] : ((long)(3 - rank) << 56) + Math.Min(size[i], (1L << 55)); mine.Add(new KeyValuePair<long, uint>(desc ? -key : key, (uint)i));
                        if (mine.Count >= limit * 8) { mine.Sort((a, b) => a.Key.CompareTo(b.Key)); mine.RemoveRange(limit, mine.Count - limit); }
                    }
                Interlocked.Add(ref sum, c); return mine;
            }, mine => { lock (all) all.AddRange(mine); });
            total += sum; all.Sort((a, b) => a.Key.CompareTo(b.Key));
            return all.Take(limit).Select(k => new Hit { Path = PathOf(k.Value), Size = size[k.Value], Date = Ft(time[k.Value]), IsDir = (flag[k.Value] & Dir) != 0, Key = k.Key }).Where(h => h.Path != null).ToList();
        }
        finally { gate.ExitReadLock(); }
    }
    static long Head(byte* n, int l) { long k = 0; for (int i = 0; i < 8; i++) k = k << 8 | (i < l ? Fold[n[i]] : (byte)0); return k >> 1 & long.MaxValue; }

    /// 路径（可以是目录链接）对应的占用；不在这块磁盘上返回 -1。
    public long SizeOf(uint volSerial, long id) { if (volSerial != serial) return -1; gate.EnterReadLock(); try { id &= 0xFFFFFFFFFFFF; return id < count && flag[id] != 0 ? size[id] : -1; } finally { gate.ExitReadLock(); } }

    /// 生成空间分析用的目录树：1 MB 以上的目录和 50 MB 以上的文件。
    public DiskScan Tree()
    {
        gate.EnterReadLock();
        try
        {
            var nodes = new Dictionary<uint, Node>(); var top = new Node { Name = Letter + ":\\" }; nodes[Root] = top; for (uint i = 24; i < count; i++) if ((flag[i] & Dir) != 0 && size[i] >= 1 << 20) nodes[i] = new Node { Name = Encoding.UTF8.GetString(pool, (int)off[i], len[i]) };
            foreach (var k in nodes) { if (k.Key == Root) continue; Node p; if (nodes.TryGetValue(parent[k.Key], out p)) { k.Value.Parent = p; p.Kids.Add(k.Value); } }
            fixed (byte* pl = pool) for (uint i = 24; i < count; i++)
                {
                    if (flag[i] != Used) continue; uint u = parent[i]; Node n; int g = 0; while (!nodes.TryGetValue(u, out n) && g++ < 128 && u < count && flag[u] != 0) u = parent[u]; if (n == null) continue; int t = Scanner.TypeOf(pl + off[i], len[i]); long s = size[i], w = Ft(time[i]);
                    if (s >= 50L << 20) { var f = new Node { Name = Encoding.UTF8.GetString(pool, (int)off[i], len[i]), Parent = n, Size = s, Newest = w, IsFile = true, Files = 1 }; f.Types[t] = s; n.Kids.Add(f); }
                    for (; n != null; n = n.Parent) { n.Files++; n.Size += s; n.Types[t] += s; if (w > n.Newest) n.Newest = w; }
                }
            foreach (var n in nodes.Values) { n.Kids.Sort((a, b) => b.Size.CompareTo(a.Size)); n.Kids.TrimExcess(); } var di = new DriveInfo(top.Name); return new DiskScan { Full = true, Root = top, When = DateTime.Now, Hidden = Math.Max(0, di.TotalSize - di.TotalFreeSpace - top.Size) };
        }
        finally { gate.ExitReadLock(); }
    }
    public void Dispose() { vol.Dispose(); }
}

/// 系统盘写入统计：按应用目录累计净增量，删除会扣减，所以缓存反复读写不会误报。
unsafe class WriteWatch
{
    readonly SafeFileHandle vol; Journal log; readonly string root; readonly Dictionary<long, KeyValuePair<string, long>> files = new Dictionary<long, KeyValuePair<string, long>>(); readonly Dictionary<string, Bucket> sums = new Dictionary<string, Bucket>(StringComparer.OrdinalIgnoreCase);
    public class Bucket { public string Path; public long Bytes, Told; public DateTime Last; public bool New; }
    public WriteWatch(char d) { root = d + ":\\"; vol = Nt.Volume(d); log = new Journal(vol); }
    public void Poll()
    {
        var ch = log.Read(); if (ch == null) { log = new Journal(vol); files.Clear(); return; } if (files.Count > 200000) { files.Clear(); sums.Clear(); }
        foreach (var g in ch.GroupBy(c => c.Frn))
        {
            uint why = 0; foreach (var c in g) why |= c.Reason; KeyValuePair<string, long> old; bool had = files.TryGetValue(g.Key, out old); if ((why & 0x200) != 0) { if (had) { sums[old.Key].Bytes -= old.Value; files.Remove(g.Key); } continue; } if ((why & 0x107) == 0) continue;
            var f = new Nt.FileId { Size = 24, Id = g.Key }; using (var h = Nt.OpenFileById(vol, ref f, 0x80, 7, IntPtr.Zero, 0x02200000))
            {
                if (h.IsInvalid) continue; Nt.Info i; if (!Nt.GetFileInformationByHandle(h, out i) || (i.Attr & 0x10) != 0 || (i.Attr & 0x401000) != 0) continue; long s = (long)i.SizeHigh << 32 | i.SizeLow; if (had) { sums[old.Key].Bytes += s - old.Value; if (s > old.Value) sums[old.Key].Last = DateTime.Now; files[g.Key] = new KeyValuePair<string, long>(old.Key, s); continue; }
                if ((why & 0x100) == 0) s = -s; var b = new StringBuilder(1024); if (Nt.GetFinalPathNameByHandleW(h, b, 1024, 0) >= 1024) continue; string p = b.ToString().Substring(4), k = Owner(p); if (k == null) continue;
                Bucket q; if (!sums.TryGetValue(k, out q)) { DateTime made = DateTime.MinValue; try { made = Directory.GetCreationTime(k); } catch (Exception) { } sums[k] = q = new Bucket { Path = k, New = DateTime.Now - made < TimeSpan.FromMinutes(30) }; }
                if (s < 0) { files[g.Key] = new KeyValuePair<string, long>(k, -s); continue; } files[g.Key] = new KeyValuePair<string, long>(k, s); q.Bytes += s; q.Last = DateTime.Now; // 原有文件只记基准，之后的增长才计入
            }
        }
    }
    /// 写入归属的应用目录；系统自身的写入返回 null。
    public string Owner(string p)
    {
        if (!p.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null; var s = p.Substring(3).Split('\\'); if (s.Length < 2) return null; string a = s[0].ToLowerInvariant(); int n;
        if (a == "windows" || a.StartsWith("$") || a == "system volume information" || a == "recovery" || a == "programdata" && s[1].Equals("microsoft", StringComparison.OrdinalIgnoreCase) || a == "config.msi") return null;
        if (a == "users" && s.Length > 3) { if (s[2].Equals("AppData", StringComparison.OrdinalIgnoreCase)) { if (s.Length < 6) return null; string v = s[4].ToLowerInvariant(); if (v == "temp" || v == "voluma") return null; n = v == "packages" || v == "programs" || v == "microsoft" || v == "google" || v == "tencent" ? 6 : 5; if (s.Length <= n) return null; } else n = 3; }
        else if (a == "users") return null; else n = a.StartsWith("program") ? 2 : 1; return s.Length <= n ? null : root + string.Join("\\", s.Take(n));
    }
    /// 需要提醒的目录：新应用写满 20 MB，或已有应用的净增量超过阈值；写入停顿后才报告。
    public List<Bucket> Due(long limit, int calm)
    { var r = sums.Values.Where(b => b.Bytes - b.Told >= (b.New && b.Told == 0 ? Math.Min(limit, 20L << 20) : limit) && (DateTime.Now - b.Last).TotalSeconds >= calm).ToList(); var o = r.Select(b => new Bucket { Path = b.Path, New = b.New && b.Told == 0, Bytes = b.Bytes - b.Told }).ToList(); foreach (var b in r) b.Told = b.Bytes; return o; }
}
