using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

/// 目录树上的一个节点。大文件单独成节点，小文件只计入所在目录。
public class Node
{
    public string Name; public Node Parent; public List<Node> Kids = new List<Node>();
    public long Size, Newest; public int Files; public bool IsFile, Denied; public long[] Types = new long[Scanner.TypeNames.Length];
    public string Path { get { return Parent == null ? Name : Parent.Path.TrimEnd('\\') + "\\" + Name; } }
}

public class DiskScan { public Node Root; public DateTime When; public long Hidden; public bool Full; }

/// 只读扫描整块磁盘。低优先级、少量线程，不跟随链接，不触发网盘文件下载。
public static class Scanner
{
    public static readonly string[] TypeNames = { "视频", "图片", "音频", "压缩包和安装包", "文档", "程序文件", "AI 模型", "游戏和三维资源", "虚拟磁盘", "其他数据" };
    static readonly Dictionary<string, int> Ext = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    static Scanner()
    {
        string[] e = { "mp4 mov mkv avi flv wmv m4v ts webm mxf braw r3d dvcc mts m2ts mcpr", "jpg jpeg png gif bmp webp psd tif tiff heic raw cr2 cr3 nef arw dng ai svg exr hdr psb", "mp3 wav flac aac m4a ogg wma aif aiff ncm mflac mgg pek cfa",
            "zip rar 7z gz tar xz bz2 iso msi msix msixbundle appx cab wim esd vsix apk dmg img whl", "doc docx xls xlsx ppt pptx pdf txt md csv epub wps et dps srt ass", "exe dll sys pyd so lib pdb node mui efi ocx jar class py js",
            "safetensors gguf onnx pt pth ckpt bin2 tflite pb", "pak ucas utoc uasset umap ubulk unity3d assets bundle vpk wad fbx obj blend abc glb gltf usd usdz mca", "vhd vhdx vmdk vdi qcow2 avhdx" };
        for (int i = 0; i < e.Length; i++) foreach (var x in e[i].Split(' ')) { Ext[x] = i; uint h = 2166136261; foreach (char c in x) h = (h ^ c) * 16777619; ExtHash[h] = i; }
    }

    static readonly Dictionary<uint, int> ExtHash = new Dictionary<uint, int>();
    public static unsafe int TypeOf(byte* n, int len) { int i = len - 1; while (i >= 0 && n[i] != '.' && len - i < 14) i--; if (i < 0 || n[i] != '.') return TypeNames.Length - 1; uint h = 2166136261; for (i++; i < len; i++) h = (h ^ (byte)(n[i] >= 'A' && n[i] <= 'Z' ? n[i] + 32 : n[i])) * 16777619; int t; return ExtHash.TryGetValue(h, out t) ? t : TypeNames.Length - 1; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Find { public uint Attr, c1, c2, a1, a2, w1, w2, SizeHigh, SizeLow, Tag, r1; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Alt; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr FindFirstFileExW(string p, int level, out Find d, int op, IntPtr f, int flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool FindNextFileW(IntPtr h, out Find d);
    [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr h);

    public static DiskScan Run(string root, Action<long, long> progress, CancellationToken stop)
    {
        var top = new Node { Name = root }; var q = new BlockingCollection<Node>(new ConcurrentStack<Node>());
        int left = 1; long files = 0, bytes = 0; q.Add(top);
        ThreadStart body = () =>
        {
            foreach (var n in q.GetConsumingEnumerable())
            {
                if (!stop.IsCancellationRequested) List(n, k => { Interlocked.Increment(ref left); q.Add(k); });
                Interlocked.Add(ref files, n.Files); Interlocked.Add(ref bytes, n.Size);
                if (Interlocked.Decrement(ref left) == 0) q.CompleteAdding();
            }
        };
        var ts = Enumerable.Range(0, 6).Select(i => new Thread(body) { IsBackground = true, Priority = ThreadPriority.BelowNormal }).ToList();
        ts.ForEach(t => t.Start());
        while (!ts.All(t => t.Join(150))) if (progress != null) progress(Interlocked.Read(ref files), Interlocked.Read(ref bytes));
        stop.ThrowIfCancellationRequested();
        Sum(top); var di = new DriveInfo(root);
        return new DiskScan { Root = top, When = DateTime.Now, Hidden = Math.Max(0, di.TotalSize - di.TotalFreeSpace - top.Size) };
    }
    static void List(Node n, Action<Node> add)
    {
        Find d; IntPtr h = FindFirstFileExW(@"\\?\" + n.Path.TrimEnd('\\') + @"\*", 1, out d, 0, IntPtr.Zero, 2);
        if (h == new IntPtr(-1)) { n.Denied = Marshal.GetLastWin32Error() == 5; return; }
        do
        {
            if (d.Name == "." || d.Name == "..") continue;
            bool link = (d.Attr & 0x400) != 0 && (d.Tag == 0xA0000003 || d.Tag == 0xA000000C); if (link) continue;
            if ((d.Attr & 0x10) != 0) { var k = new Node { Name = d.Name, Parent = n }; n.Kids.Add(k); add(k); continue; }
            long s = (d.Attr & 0x441000) != 0 ? 0 : ((long)d.SizeHigh << 32) | d.SizeLow, w = ((long)d.w2 << 32) | d.w1;
            int dot = d.Name.LastIndexOf('.'), t; if (dot < 0 || !Ext.TryGetValue(d.Name.Substring(dot + 1), out t)) t = TypeNames.Length - 1;
            n.Files++; n.Size += s; n.Types[t] += s; if (w > n.Newest) n.Newest = w;
            if (s >= 50L << 20) { var f = new Node { Name = d.Name, Parent = n, Size = s, Newest = w, IsFile = true, Files = 1 }; f.Types[t] = s; n.Kids.Add(f); }
        } while (FindNextFileW(h, out d));
        FindClose(h);
    }
    static void Sum(Node n)
    {
        foreach (var k in n.Kids) { if (k.IsFile) continue; Sum(k); n.Size += k.Size; n.Files += k.Files; if (k.Newest > n.Newest) n.Newest = k.Newest; for (int i = 0; i < n.Types.Length; i++) n.Types[i] += k.Types[i]; }
        n.Kids = n.Kids.Where(k => k.Size >= 1 << 20 || k.Denied).OrderByDescending(k => k.Size).ToList();
    }

    static string File_(string root) { return System.IO.Path.Combine(Core.Dir, "scan", root.Substring(0, 1) + ".bin"); }
    public static void Save(DiskScan s)
    {
        Directory.CreateDirectory(System.IO.Path.Combine(Core.Dir, "scan"));
        using (var f = File.Create(File_(s.Root.Name))) Write(f, s);
    }
    public static void Write(Stream f, DiskScan s) { var w = new BinaryWriter(new BufferedStream(f, 1 << 16), Encoding.UTF8); w.Write(3); w.Write(s.Full); w.Write(s.When.ToBinary()); w.Write(s.Hidden); Put(w, s.Root); w.Flush(); }
    public static DiskScan Read(Stream f) { var r = new BinaryReader(f, Encoding.UTF8); if (r.ReadInt32() != 3) return null; return new DiskScan { Full = r.ReadBoolean(), When = DateTime.FromBinary(r.ReadInt64()), Hidden = r.ReadInt64(), Root = Get(r, null) }; }
    static void Put(BinaryWriter w, Node n)
    {
        w.Write(n.Name); w.Write(n.Size); w.Write(n.Newest); w.Write(n.Files); w.Write((byte)((n.IsFile ? 1 : 0) | (n.Denied ? 2 : 0)));
        foreach (var t in n.Types) w.Write(t); w.Write(n.Kids.Count); foreach (var k in n.Kids) Put(w, k);
    }
    public static DiskScan Load(string root)
    {
        try { using (var f = new BufferedStream(File.OpenRead(File_(root)), 1 << 16)) return Read(f); }
        catch (Exception) { return null; }
    }
    static Node Get(BinaryReader r, Node p)
    {
        var n = new Node { Parent = p, Name = r.ReadString(), Size = r.ReadInt64(), Newest = r.ReadInt64(), Files = r.ReadInt32() }; int f = r.ReadByte(); n.IsFile = (f & 1) != 0; n.Denied = (f & 2) != 0;
        for (int i = 0; i < n.Types.Length; i++) n.Types[i] = r.ReadInt64(); int c = r.ReadInt32(); for (int i = 0; i < c; i++) n.Kids.Add(Get(r, n)); return n;
    }
}

