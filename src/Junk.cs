using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

public class JunkItem { public string Id, Name, Path; public long Size; public int Count; public bool On = true, Admin, Busy; }

/// 垃圾清理：只处理下面列出的固定位置。
/// 临时文件以顶层条目为单位，条目内全部内容 7 天内没有新建或修改才算；目录链接一律不进入；使用中的内容跳过。
public static class Junk
{
    const int Days = 7; static string Env(string n) { return Environment.GetEnvironmentVariable(n) ?? ""; } static string Local { get { return Env("LOCALAPPDATA"); } } static string Win { get { return Environment.GetFolderPath(Environment.SpecialFolder.Windows); } } static string Data { get { return Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData); } }
    class Def { public string Id, Name; public string[] Dirs, Files = new string[0]; public bool Old, Admin, Off; }
    static List<Def> Defs()
    {
        // TEMP 可能被改到别处，只认名称确为临时目录的位置
        var tmp = new[] { Local + @"\Temp", Env("TEMP") }.Where(p => p.Length > 3 && new[] { "temp", "tmp" }.Contains(Path.GetFileName(p.TrimEnd('\\')).ToLowerInvariant())).Select(p => Full(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(); string wer = @"\Microsoft\Windows\WER\";
        return new List<Def>
        {
            new Def { Id = "temp", Name = "临时文件", Dirs = tmp, Old = true },
            new Def { Id = "systemp", Name = "系统临时文件", Dirs = new[] { Win + @"\Temp" }, Old = true, Admin = true },
            new Def { Id = "update", Name = "Windows 更新安装包", Dirs = new[] { Win + @"\SoftwareDistribution\Download" }, Old = true, Admin = true },
            new Def { Id = "crash", Name = "应用崩溃转储与错误报告", Dirs = new[] { Local + @"\CrashDumps", Local + wer + "ReportArchive", Local + wer + "ReportQueue" } },
            new Def { Id = "syscrash", Name = "系统崩溃转储与错误报告", Dirs = new[] { Win + @"\Minidump", Win + @"\LiveKernelReports", Data + wer + "ReportArchive", Data + wer + "ReportQueue" }, Files = new[] { Win + @"\MEMORY.DMP" }, Admin = true },
            new Def { Id = "shader", Name = "显卡着色器缓存", Dirs = new[] { Local + @"\D3DSCache", Local + @"\NVIDIA\DXCache", Local + @"\NVIDIA\GLCache", Local + @"\AMD\DxCache" }, Off = true },
        };
    }
    static string Full(string p) { try { return Path.GetFullPath(p).TrimEnd('\\'); } catch (Exception) { return p; } }
    static bool Link(FileSystemInfo i) { return (i.Attributes & FileAttributes.ReparsePoint) != 0; }
    class Sum { public long Size; public int Count; public DateTime Last; public bool Bad; }
    /// stop：出现晚于这个时间的内容就不再统计，该条目不会被清理
    static void Add(FileSystemInfo i, Sum s, DateTime stop)
    {
        if (s.Last >= stop) return; if (i.LastWriteTimeUtc > s.Last) s.Last = i.LastWriteTimeUtc; if (i.CreationTimeUtc > s.Last) s.Last = i.CreationTimeUtc; if (Link(i)) return; var f = i as FileInfo; if (f != null) { s.Size += f.Length; s.Count++; return; }
        try { foreach (var k in ((DirectoryInfo)i).EnumerateFileSystemInfos()) Add(k, s, stop); } catch (UnauthorizedAccessException) { s.Bad = true; } catch (IOException) { s.Bad = true; }
    }
    /// 一个分类下可删除的条目
    static List<KeyValuePair<FileSystemInfo, Sum>> Units(Def d)
    {
        var l = new List<KeyValuePair<FileSystemInfo, Sum>>(); var exes = d.Old ? Core.All().Where(p => p.Exe != null).Select(p => p.Exe).ToList() : null; var limit = DateTime.UtcNow.AddDays(-Days);
        foreach (var root in d.Dirs) try
        {
            var r = new DirectoryInfo(root); if (!r.Exists) continue;
            l.AddRange(r.EnumerateFileSystemInfos().ToList().AsParallel().Where(i => !Link(i)).Select(i => { var s = new Sum(); try { Add(i, s, d.Old ? limit : DateTime.MaxValue); } catch (IOException) { s.Bad = true; } return new KeyValuePair<FileSystemInfo, Sum>(i, s); }).Where(k => !d.Old || !k.Value.Bad && k.Value.Last < limit && !exes.Any(e => e.Equals(k.Key.FullName, StringComparison.OrdinalIgnoreCase) || e.StartsWith(k.Key.FullName + "\\", StringComparison.OrdinalIgnoreCase)) && !(Core.Dir + "\\").StartsWith(k.Key.FullName + "\\", StringComparison.OrdinalIgnoreCase)));
        }
        catch (UnauthorizedAccessException) { } catch (IOException) { }
        foreach (var p in d.Files) { var f = new FileInfo(p); if (f.Exists && !Link(f)) l.Add(new KeyValuePair<FileSystemInfo, Sum>(f, new Sum { Size = f.Length, Count = 1 })); } return l;
    }
    // ---- 应用的网页缓存（Chromium 内核的浏览器和应用），按目录特征识别 ----
    static readonly string[] Parts = { @"Cache\Cache_Data", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache", "GrShaderCache", "ShaderCache" };
    static Dictionary<string, List<string>> Web()
    {
        var found = new List<KeyValuePair<string, string>>(); foreach (var root in new[] { Local, Env("APPDATA") }.Where(Directory.Exists)) foreach (var x in Subs(root).AsParallel().Where(d => !new[] { "Temp", "Voluma", "Package Cache" }.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)).SelectMany(d => { var l = new List<string>(); Walk(d, 5, l); return l; }).ToList())
        {
            var seg = x.Substring(root.Length + 1).Split('\\'); bool one = seg.Length < 3 || new[] { "User Data", "EBWebView", "Default", "Partitions" }.Contains(seg[1], StringComparer.OrdinalIgnoreCase); found.Add(new KeyValuePair<string, string>(root + "\\" + seg[0] + (one ? "" : "\\" + seg[1]), x));
        }
        return found.GroupBy(k => k.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.SelectMany(k => Parts.Select(p => k.Value + "\\" + p)).Where(Directory.Exists).ToList(), StringComparer.OrdinalIgnoreCase);
    }
    static List<string> Subs(string d) { try { return new DirectoryInfo(d).EnumerateDirectories().Where(i => !Link(i)).Select(i => i.FullName).ToList(); } catch (UnauthorizedAccessException) { } catch (IOException) { } return new List<string>(); }
    static void Walk(string d, int left, List<string> l) { if (Directory.Exists(d + @"\Cache\Cache_Data")) l.Add(d); if (left > 0) foreach (var s in Subs(d)) if (!s.EndsWith("node_modules", StringComparison.OrdinalIgnoreCase)) Walk(s, left - 1, l); }
    /// 缓存索引正被打开，说明应用在运行
    static bool Busy(List<string> dirs)
    {
        foreach (var d in dirs) foreach (var n in new[] { "index", "data_0", "data_1" }) { string f = d + "\\" + n; if (!File.Exists(f)) continue; try { using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None)) { } } catch (UnauthorizedAccessException) { return true; } catch (IOException) { return true; } } return false;
    }
    static Def WebDef(List<string> dirs) { return new Def { Dirs = dirs.ToArray() }; }

    [StructLayout(LayoutKind.Sequential)] struct Bin { public int Len; public long Size, Count; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBinW(string root, ref Bin b);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBinW(IntPtr h, string root, int flags);

    static JunkItem Item(Def d) { var u = Units(d); return new JunkItem { Id = d.Id, Name = d.Name, Path = d.Dirs.FirstOrDefault(Directory.Exists) ?? d.Dirs.FirstOrDefault() ?? "", Admin = d.Admin, On = !d.Off, Size = u.Sum(k => k.Value.Size), Count = u.Sum(k => k.Value.Count) }; }
    /// 普通权限可见的项目
    public static List<JunkItem> Scan()
    {
        var l = Defs().Where(d => !d.Admin).AsParallel().Select(Item).ToList(); var b = new Bin { Len = Marshal.SizeOf(typeof(Bin)) }; if (SHQueryRecycleBinW(null, ref b) == 0) l.Add(new JunkItem { Id = "bin", Name = "回收站", Path = "", Size = b.Size, Count = (int)Math.Min(int.MaxValue, b.Count), On = false });
        foreach (var x in Web().AsParallel().Select(g => { var i = Item(WebDef(g.Value)); i.Id = "web:" + g.Key; i.Path = g.Key; i.Name = Title(g.Key); i.Busy = Busy(g.Value); i.On = !i.Busy; return i; }).Where(i => i.Size >= 1 << 20).GroupBy(i => i.Busy || i.Size >= 50 << 20)) { if (x.Key) l.AddRange(x.Where(i => i.Size >= 10 << 20)); else l.Add(new JunkItem { Id = string.Join("\n", x.Select(i => i.Id)), Name = "其他应用（" + x.Count() + " 个）", Path = string.Join("、", x.OrderByDescending(i => i.Size).Select(i => i.Name)), Size = x.Sum(i => i.Size), Count = x.Sum(i => i.Count) }); } return l;
    }
    /// 子目录名没有识别结果时，带上所属应用的名称
    static string Title(string p) { string n = Explain.Label(p), leaf = Path.GetFileName(p), up = Path.GetDirectoryName(p); if (n != leaf || up.Equals(Local, StringComparison.OrdinalIgnoreCase) || up.Equals(Env("APPDATA"), StringComparison.OrdinalIgnoreCase)) return n; if (up.EndsWith(@"\Packages", StringComparison.OrdinalIgnoreCase)) return leaf.Split('_')[0]; return Explain.Label(up) + " · " + leaf; }
#if CLI
    public static void Time() { var t = System.Diagnostics.Stopwatch.StartNew(); foreach (var d in Defs().Where(d => !d.Admin)) { Item(d); Console.WriteLine(d.Id + " " + t.ElapsedMilliseconds); t.Restart(); } var w = Web(); Console.WriteLine("web " + t.ElapsedMilliseconds); t.Restart(); foreach (var g in w) Title(g.Key); Console.WriteLine("title " + t.ElapsedMilliseconds); t.Restart(); w.AsParallel().Select(g => Item(WebDef(g.Value)).Size).Sum(); Console.WriteLine("size " + t.ElapsedMilliseconds); foreach (var root in new[] { Local, Env("APPDATA") }) foreach (var d in Subs(root)) { t.Restart(); Walk(d, 5, new List<string>()); if (t.ElapsedMilliseconds > 250) Console.WriteLine("  " + t.ElapsedMilliseconds + " " + d); } }
#endif
    /// 需要管理员权限的项目，由索引进程统计
    public static List<JunkItem> ScanAdmin() { return Defs().Where(d => d.Admin).AsParallel().Select(Item).ToList(); }

    public class Result { public long Size; public int Count, Skipped; public void Add(Result r) { Size += r.Size; Count += r.Count; Skipped += r.Skipped; } public override string ToString() { return Size + "|" + Count + "|" + Skipped; } public static Result Parse(string s) { var a = s.Split('|'); long z; int n, k; return a.Length == 3 && long.TryParse(a[0], out z) && int.TryParse(a[1], out n) && int.TryParse(a[2], out k) ? new Result { Size = z, Count = n, Skipped = k } : null; } }
    /// 清理时重新判断一遍，不沿用扫描时的结果
    public static Result Clean(IEnumerable<string> ids)
    {
        var r = new Result(); var defs = Defs(); Dictionary<string, List<string>> web = null;
        foreach (var id in ids.SelectMany(i => i.Split('\n')))
        {
            if (id == "bin") { var b = new Bin { Len = Marshal.SizeOf(typeof(Bin)) }; SHQueryRecycleBinW(null, ref b); if (b.Count > 0) { if (SHEmptyRecycleBinW(IntPtr.Zero, null, 7) == 0) { r.Size += b.Size; r.Count += (int)Math.Min(int.MaxValue, b.Count); } else r.Skipped++; } continue; }
            Def d; if (id.StartsWith("web:")) { web = web ?? Web(); List<string> dirs; if (!web.TryGetValue(id.Substring(4), out dirs)) continue; if (Busy(dirs)) { r.Skipped++; continue; } d = WebDef(dirs); } else d = defs.FirstOrDefault(x => x.Id == id); if (d == null) continue;
            foreach (var u in Units(d)) Delete(u.Key, r);
        }
        return r;
    }
    static void Delete(FileSystemInfo i, Result r)
    {
        try
        {
            i.Refresh(); if (Link(i)) { r.Skipped++; return; } var f = i as FileInfo; if (f != null) { long z = f.Length; if (f.IsReadOnly) f.IsReadOnly = false; f.Delete(); r.Size += z; r.Count++; return; }
            var d = (DirectoryInfo)i; foreach (var k in d.EnumerateFileSystemInfos().ToList()) Delete(k, r); if (!d.EnumerateFileSystemInfos().Any()) d.Delete();
        }
        catch (UnauthorizedAccessException) { r.Skipped++; } catch (IOException) { r.Skipped++; }
    }
}
