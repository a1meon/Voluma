using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

/// 安装自动换盘：安装程序在 Program Files 建好新目录、尚未写入文件时，把这个空目录就地变成指向其他磁盘的目录链接。
/// 系统只允许空目录变成链接，来不及时会失败，不影响安装；这类目录在安装结束后再迁移。运行在索引进程（管理员）里。
public static class Divert
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string n, uint a, uint s, IntPtr p, uint c, uint f, IntPtr t);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool ReadDirectoryChangesW(SafeFileHandle h, byte[] b, int len, bool tree, int filter, out int got, IntPtr o, IntPtr r);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] i, int il, IntPtr o, int ol, out int got, IntPtr v);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateDirectoryW(string path, ref SecurityAttributes attrs);
    [StructLayout(LayoutKind.Sequential)]
    struct SecurityAttributes { public int Length; public IntPtr Descriptor; public int Inherit; }

    static readonly object gate = new object();
    static readonly HashSet<string> watching = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    static readonly List<KeyValuePair<string, string>> done = new List<KeyValuePair<string, string>>();
    static string root;
    static bool warm;

    /// 停用操作和最后一次改向互斥，返回后不会再创建链接。
    public static List<KeyValuePair<string, string>> Set(bool on, string to, out bool active)
    {
        lock (gate)
        {
            root = null;
            if (on && Core.TargetOk(to))
            {
                try
                {
                    Directory.CreateDirectory(to);
                    if (!warm) { Warm(); warm = true; }
                    foreach (var dir in Core.AppRoots.Where(Directory.Exists))
                    {
                        if (watching.Contains(dir) || Core.IsLink(dir)) continue;
                        var h = CreateFileW(dir, 1, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
                        if (h.IsInvalid) { h.Dispose(); continue; }
                        watching.Add(dir);
                        new Thread(() => Watch(dir, h)) { IsBackground = true, Priority = ThreadPriority.Highest }.Start();
                    }
                    if (watching.Count > 0) root = to;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            active = root != null;
            var result = done.ToList(); done.Clear(); return result;
        }
    }

    static void Warm()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Voluma." + Guid.NewGuid().ToString("N"));
        string x = Path.Combine(dir, "a"), y = Path.Combine(dir, "b");
        try { Directory.CreateDirectory(x); if (Reserve(x, dir, "b") == y) Join(x, y); }
        catch (Exception) { }
        finally { DropEmpty(x); DropEmpty(y); DropEmpty(dir); }
    }
    static void DropEmpty(string path)
    {
        try { Directory.Delete(path, false); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    static void Watch(string dir, SafeFileHandle h)
    {
        string previous = null;
        try
        {
            using (h)
            {
                var b = new byte[32768]; int n;
                while (ReadDirectoryChangesW(h, b, b.Length, false, 2, out n, IntPtr.Zero, IntPtr.Zero))
                    for (int p = 0; n > 0; )
                    {
                        int next = BitConverter.ToInt32(b, p), act = BitConverter.ToInt32(b, p + 4);
                        string name = Encoding.Unicode.GetString(b, p + 12, BitConverter.ToInt32(b, p + 8));
                        // 还原和失败回滚会把 .~moving 改回原名，跳过这对重命名事件。
                        if (act == 1 || (act == 5 && !Core.IsRestore(previous, name))) Seen(dir, name);
                        previous = act == 4 ? name : null;
                        if (next == 0) break; p += next;
                    }
            }
        }
        finally { lock (gate) watching.Remove(dir); }
    }

    /// 使用源目录的访问规则原子创建目录。同名文件、空目录和链接一律不复用。
    public static unsafe string Reserve(string src, string to, string name)
    {
        var acl = Directory.GetAccessControl(src, System.Security.AccessControl.AccessControlSections.Access);
        acl.SetAccessRuleProtection(true, true);
        byte[] descriptor = acl.GetSecurityDescriptorBinaryForm();
        fixed (byte* data = descriptor)
        {
            var sa = new SecurityAttributes { Length = Marshal.SizeOf(typeof(SecurityAttributes)), Descriptor = (IntPtr)data };
            for (int i = 1; i <= 99; i++)
            {
                string dst = Path.Combine(to, i == 1 ? name : name + " (" + i + ")");
                if (CreateDirectoryW(dst, ref sa)) return dst;
                int error = Marshal.GetLastWin32Error();
                if (error != 183 && error != 80) throw new IOException("无法创建安装目录，错误 " + error);
            }
        }
        throw new IOException("安装目录重名过多");
    }

    static void Seen(string dir, string name)
    {
        lock (gate)
        {
            if (root == null || Core.Kept(name)) return;
            string src = Path.Combine(dir, name), dst = null;
            bool ok = false;
            try
            {
                if (!Directory.Exists(src) || Core.IsLink(src) || Core.Moving(src) || !Core.PlainFolder(root)) return;
                dst = Reserve(src, root, name);
                ok = Join(src, dst);
            }
            catch (Exception) { }
            finally { if (!ok && dst != null) DropEmpty(dst); }
            if (ok || Directory.Exists(src) && !Core.IsLink(src))
                done.Add(new KeyValuePair<string, string>(src, ok ? dst : ""));
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle h, StringBuilder path, uint len, uint flags);
    public static void Reconnect(string src, string dst)
    {
        Directory.CreateDirectory(src);
        if (!Join(src, dst)) throw new IOException("无法恢复链接，已保留目标目录和还原副本");
    }
    /// 只有链接实际指向登记的目录时，才允许还原应用。
    public static bool PointsTo(string src, string dst)
    {
        if (!Core.IsLink(src) || !Directory.Exists(dst) || !Core.PlainFolder(dst)) return false;
        using (var h = CreateFileW(src, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero))
        {
            if (h.IsInvalid) return false;
            var path = new StringBuilder(32768);
            uint n = GetFinalPathNameByHandleW(h, path, (uint)path.Capacity, 0);
            return n > 0 && n < path.Capacity && string.Equals(path.ToString(), @"\\?\" + Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase);
        }
    }
    /// 把已有的空目录变成目录链接；目录不空时系统会拒绝
    static bool Join(string src, string dst)
    {
        var sub = Encoding.Unicode.GetBytes(@"\??\" + dst); var show = Encoding.Unicode.GetBytes(dst); var m = new MemoryStream(); var w = new BinaryWriter(m);
        w.Write(0xA0000003u); w.Write((ushort)(12 + sub.Length + show.Length)); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)sub.Length); w.Write((ushort)(sub.Length + 2)); w.Write((ushort)show.Length); w.Write(sub); w.Write((ushort)0); w.Write(show); w.Write((ushort)0); var b = m.ToArray(); int n;
        using (var h = CreateFileW(src, 0x40000000, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero)) return !h.IsInvalid && DeviceIoControl(h, 0x900A4, b, b.Length, IntPtr.Zero, 0, out n, IntPtr.Zero);
    }
}

public static partial class Core
{
    public static bool Diverting;
    static readonly string[] System_ = { "Common Files", "Microsoft", "Windows", "NVIDIA", "Intel", "AMD", "dotnet", "ModifiableWindowsApps", "Internet Explorer", "WSL" };
    /// 不换盘的目录：系统与驱动组件、本程序的中间目录、手动新建的文件夹
    public static bool Kept(string name) { return name.IndexOfAny(new[] { '%', '\t', '\r', '\n' }) >= 0 || name.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase) || name.StartsWith("新建文件夹") || name.StartsWith("New folder", StringComparison.OrdinalIgnoreCase) || System_.Any(k => name.StartsWith(k, StringComparison.OrdinalIgnoreCase)); }
    /// 迁移过程中原内容暂存在旁边，此时原位置新建的是迁移用的链接
    public static bool Moving(string src) { return Directory.Exists(src + Suffix); }
    public static bool IsRestore(string old, string name) { return string.Equals(old, name + Suffix, StringComparison.OrdinalIgnoreCase); }
    public static bool PlainFolder(string p)
    {
        for (var d = new DirectoryInfo(p); d.Parent != null; d = d.Parent)
        {
            try { if ((File.GetAttributes(d.FullName) & FileAttributes.ReparsePoint) != 0) return false; }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return true;
    }
    public static bool TargetOk(string p)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(p) || p.Length <= 3 || p[1] != ':' || p[2] != '\\' || p.Contains("%") ||
                !string.Equals(Path.GetFullPath(p), p, StringComparison.OrdinalIgnoreCase) || File.Exists(p) ||
                AppRoots.Any(a => (p + "\\").StartsWith(a + "\\", StringComparison.OrdinalIgnoreCase))) return false;
            return DriveIssue(p) == null && PlainFolder(p) && Free(p) > KeepFree;
        }
        catch (Exception) { return false; }
    }
    public static void AddMoved(string src, string dst) { var m = Moved(); m[src] = dst; SaveMoved(m); }
    /// 没赶上的目录，安装结束后迁移。文件记录在数据目录，重启后继续
    public static List<string> Later() { return File.Exists(F("divert.txt")) ? File.ReadAllLines(F("divert.txt"), Encoding.UTF8).Where(l => l != "").Distinct(StringComparer.OrdinalIgnoreCase).ToList() : new List<string>(); }
    public static void Later(string p, bool on) { var l = Later(); l.RemoveAll(x => x.Equals(p, StringComparison.OrdinalIgnoreCase)); if (on) l.Add(p); File.WriteAllLines(F("divert.txt"), l, new UTF8Encoding(false)); }
    /// 安装取消或应用卸载后，删掉留下的空目录和记录
    public static void Sweep()
    {
        if (!TargetOk(InstallRoot)) return; var m = Moved(); bool ch = false; foreach (var k in m.Where(k => IsAppPath(k.Key) && string.Equals(Path.GetDirectoryName(k.Value), InstallRoot, StringComparison.OrdinalIgnoreCase) && !Directory.Exists(k.Key) && !IsLink(k.Key)).ToList()) { try { if (Directory.Exists(k.Value)) { if (!PlainFolder(k.Value) || Directory.EnumerateFileSystemEntries(k.Value).Any()) continue; Directory.Delete(k.Value); } } catch (IOException) { continue; } catch (UnauthorizedAccessException) { continue; } m.Remove(k.Key); ch = true; } if (ch) SaveMoved(m);
    }
}
