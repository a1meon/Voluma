using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

/// 识别后的一项内容，可能由好几个文件夹合成。Level：2 已识别，1 按内容归类，0 未识别。
public class Item
{
    public string Name, Desc, Cat, Advice, Exe; public int Level; public List<Node> Nodes = new List<Node>(); public long Size;
    public long Newest { get { return Nodes.Count == 0 ? 0 : Nodes.Max(n => n.Newest); } }
    public int Files { get { return Nodes.Sum(n => n.Files); } }
}

/// 识别顺序：内置表和用户表 → 系统登记的安装位置 → 游戏平台清单 → 名称匹配 → 文件夹结构 → 程序版本信息 → 文件类型。
public static class Explain
{
    public static readonly string[] Cats = { "系统", "应用程序", "应用数据", "游戏", "开发与 AI", "用户文件", "受保护内容" };
    class Entry { public string Name, Cat, Desc = "", Advice = "", Exe, Loc; public bool Box, Shared; }
    static Dictionary<string, Entry> exact, app, byName, publisher, games, installed; static List<KeyValuePair<Regex, Entry>> wild, wildName; static Dictionary<string, string> packages;
    static readonly string Prof = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static Dictionary<string, T> Map<T>() { return new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase); }

    // ---------- 识别依据 ----------
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint f, IntPtr t, out IntPtr p);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int SHLoadIndirectString(string s, StringBuilder o, int n, IntPtr r);
    public static void Reset() { lock (Cats) exact = null; }
    static void Init()
    {
        lock (Cats)
        {
            if (exact != null) return; var e = Map<Entry>(); app = Map<Entry>(); wild = new List<KeyValuePair<Regex, Entry>>(); wildName = new List<KeyValuePair<Regex, Entry>>();
            string own = Path.Combine(Core.Dir, "known.tsv"); Rules(e, Core.Res("known.tsv")); if (File.Exists(own)) { int w = wild.Count; Rules(e, File.ReadAllLines(own, Encoding.UTF8)); wild.Reverse(0, wild.Count); }
            // 用户可能把“文档”“下载”等移到了别的盘
            var kf = new[] { "FDD39AD0-238F-46AF-ADB4-6C85480369C7|文档", "374DE290-123F-4565-9164-39C4925E467B|下载", "B4BFCC3A-DB2C-424C-B029-7FE99A87C641|桌面", "33E28130-4E1E-4676-835A-98395C3BC3BB|图片", "18989B1D-99B5-455B-841C-AB7C74E4DDFC|视频", "4BD8D571-6D19-48D3-BE97-422220080E43|音乐" };
            foreach (var k in kf) { IntPtr q; if (SHGetKnownFolderPath(new Guid(k.Split('|')[0]), 0x4000, IntPtr.Zero, out q) == 0) { string f = Marshal.PtrToStringUni(q); if (!e.ContainsKey(f)) e[f] = new Entry { Name = k.Split('|')[1], Cat = "用户文件", Desc = "用户目录" }; Marshal.FreeCoTaskMem(q); } }
            if (Core.CacheRoot != "") { e[Core.CacheRoot] = new Entry { Cat = "应用数据", Box = true }; e[Core.CacheRoot + "\\tools"] = new Entry { Name = "开发工具缓存", Cat = "开发与 AI", Desc = "pip · NuGet", Advice = "可重建" }; e[Core.CacheRoot + "\\Temp"] = new Entry { Name = "临时文件", Cat = "应用数据", Desc = "系统与应用临时目录", Advice = "待确认" }; }
            Installed(); Games(); Packages(); exact = e;
        }
    }
    static void Rules(Dictionary<string, Entry> e, string[] lines)
    {
        foreach (var l in lines)
        {
            if (l == "" || l[0] == '#') continue; var p = l.Split('\t'); if (p.Length < 3) continue;
            var r = new Entry { Name = p[1].TrimStart('+'), Box = p[1].StartsWith("+"), Cat = p[2], Desc = p.Length > 3 ? p[3] : "", Advice = p.Length > 4 ? p[4] : "" }; bool name = p[0][0] == '@';
            foreach (var k in (name ? p[0].Substring(1) : p[0]).Split('|'))
            {
                string q = name ? k : k.Replace("~", Prof).Replace("%SYS%", Core.Sys.TrimEnd('\\'));
                if (q.Contains("*") || q.StartsWith("?")) (name ? wildName : wild).Add(new KeyValuePair<Regex, Entry>(new Regex("^" + Regex.Escape(q).Replace(@"\*", @"[^\\]*").Replace(@"\?:", "[A-Z]:") + "$", RegexOptions.IgnoreCase), r)); else if (name) app[q] = r; else e[q] = r;
            }
        }
    }
    /// 去掉版本号、位数和标点，用来比较“软件名”和“文件夹名”。
    static string Norm(string s) { s = Regex.Replace(s ?? "", @"(?i)\(.*?\)|\b(x64|x86|64[- ]?bit|32[- ]?bit|version|user|setup|edition)\b|\bv?\d+(\.\d+)+\S*", " "); return Regex.Replace(s, @"[^\p{L}\p{Nd}]", "").ToLowerInvariant(); }
    static string Clean(string s) { return Regex.Replace(Regex.Replace(s.Replace("®", "").Replace("™", ""), @"(?i)\s*\((x64|x86|64-bit|32-bit|user|zh-cn|en-us|[^)]*bit[^)]*)\)", ""), @"\s+(version\s+|版本\s*)?v?\d+(\.\d+)+\S*$", "").Trim(); }
    static void Installed()
    {
        installed = Map<Entry>(); byName = Map<Entry>(); publisher = Map<Entry>();
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser }) foreach (var sub in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
            using (var k = hive.OpenSubKey(sub)) if (k != null) foreach (var n in k.GetSubKeyNames()) using (var s = k.OpenSubKey(n))
            {
                string d = s == null ? null : s.GetValue("DisplayName") as string; if (string.IsNullOrWhiteSpace(d) || (s.GetValue("SystemComponent") as int? ?? 0) == 1) continue;
                string icon = (s.GetValue("DisplayIcon") as string ?? "").Trim('"', ' '), loc = (s.GetValue("InstallLocation") as string ?? "").Trim('"', ' ').Replace('/', '\\').TrimEnd('\\'), exe = Regex.Replace(icon, @",-?\d+$", "").Trim('"');
                bool isExe = exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !Regex.IsMatch(exe, @"(?i)\\(unins|uninst|setup)[^\\]*$|\\Installer\\|\\Package Cache\\");
                try { if (loc == "" && isExe) loc = Path.GetDirectoryName(exe); } catch (ArgumentException) { }
                var e = new Entry { Name = Clean(d), Cat = "应用程序", Desc = (s.GetValue("Publisher") as string ?? "").Trim(), Exe = isExe ? exe : null, Loc = loc.Length > 4 ? loc : null }; if (e.Name == "") e.Name = d;
                if (loc.Length > 4 && !loc.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase)) { Entry old; if (installed.TryGetValue(loc, out old) && old.Name != e.Name) old.Shared = true; else installed[loc] = e; }
                foreach (var key in new[] { e.Name, loc == "" ? "" : loc.Substring(loc.LastIndexOf('\\') + 1), isExe ? Path.GetFileNameWithoutExtension(exe) : "" }) { string z = Norm(key); if (z.Length >= 3 && !Common.Contains(z) && !byName.ContainsKey(z)) byName[z] = e; }
                string pb = Norm(Regex.Replace(e.Desc, @"(?i),?\s*\b(inc|llc|ltd|gmbh|corp(oration)?|co|limited|s\.?r\.?o|technologies|technology|software|team)\b\.?", "")); if (pb.Length >= 3 && !publisher.ContainsKey(pb)) publisher[pb] = new Entry { Name = Regex.Replace(e.Desc, @"(?i),?\s*\b(inc|llc|ltd|gmbh|corp(oration)?|co|limited)\b\.?", "").Trim(' ', ',', '.'), Cat = "应用数据" };
            }
    }
    static readonly HashSet<string> Common = new HashSet<string> { "bin", "app", "application", "launcher", "update", "updater", "client", "main", "microsoft", "windows", "common", "programs", "data", "cache", "temp", "java", "tools", "system", "current", "win64", "resources" };
    static void Games()
    {
        games = Map<Entry>();
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
            if (Directory.Exists(dir)) foreach (var f in Directory.GetFiles(dir, "*.item"))
            {
                string t = File.ReadAllText(f); Func<string, string> g = k => { var m = Regex.Match(t, "\"" + k + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\""); return m.Success ? Regex.Unescape(m.Groups[1].Value.Replace("\\/", "/")) : ""; };
                string loc = g("InstallLocation").Replace('/', '\\').TrimEnd('\\'), nm = g("DisplayName"); if (loc == "" || nm == "" || games.ContainsKey(loc)) continue;
                bool ue = loc.IndexOf("\\UE_", StringComparison.OrdinalIgnoreCase) > 0; string ln = g("LaunchExecutable"); games[loc] = new Entry { Name = ue ? "Unreal Engine " + loc.Substring(loc.LastIndexOf("UE_") + 3) : nm, Cat = ue ? "开发与 AI" : "游戏", Desc = ue ? "游戏引擎" : "Epic 游戏", Exe = ln == "" ? null : Path.Combine(loc, ln.Replace('/', '\\')) };
            }
        }
        catch (Exception) { }
    }
    static void Packages()
    {
        packages = Map<string>(); var pub = Map<string>();
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages")) if (k != null) foreach (var n in k.GetSubKeyNames()) using (var s = k.OpenSubKey(n))
            {
                var p = n.Split('_'); if (p.Length < 5) continue; string fam = p[0] + "_" + p[p.Length - 1], d = s.GetValue("DisplayName") as string ?? ""; if (packages.ContainsKey(fam)) continue;
                if (d.StartsWith("@{")) { var b = new StringBuilder(512); d = SHLoadIndirectString(d, b, 512, IntPtr.Zero) == 0 ? b.ToString() : ""; } if (d != "" && !d.StartsWith("ms-resource")) packages[fam] = d;
            }
        }
        catch (Exception) { }
    }

    // ---------- 单个文件夹 ----------
    static string Origin(string p) { return Core.CacheRoot != "" && p.StartsWith(Core.CacheRoot + "\\", StringComparison.OrdinalIgnoreCase) ? Prof + p.Substring(Core.CacheRoot.Length) : p; }
    static Entry Match(string path)
    {
        Entry r; if (exact.TryGetValue(path, out r)) return r; string o = Origin(path); if (o != path && exact.TryGetValue(o, out r)) return r;
        foreach (var w in wild) if (w.Key.IsMatch(path) || (o != path && w.Key.IsMatch(o))) return w.Value; return null;
    }
    static Entry ByFolder(string n) { Entry r; if (app.TryGetValue(n, out r)) return r; foreach (var w in wildName) if (w.Key.IsMatch(n)) return w.Value; return null; }
    static bool Has(Node n, params string[] names) { return names.Any(x => { try { string p = Path.Combine(n.Path, x); return x.Contains("*") ? Directory.EnumerateFiles(n.Path, x).Any() : File.Exists(p) || Directory.Exists(p); } catch (Exception) { return false; } }); }
    static bool All(Node n, params string[] names) { return names.All(x => Has(n, x)); }
    /// 按文件夹里的标志性文件判断。
    static Entry Shape(Node n)
    {
        Func<string, string, string, string, Entry> E = (nm, cat, d, a) => new Entry { Name = nm, Cat = cat, Desc = d, Advice = a }; string f = n.Name;
        if (Has(n, "xwechat_files", "WeChat Files") || f == "xwechat_files" || f == "WeChat Files") return E("微信聊天文件", "用户文件", "聊天记录 · 视频 · 图片 · 文件", "用户数据");
        if (f == "Tencent Files" || Has(n, "Tencent Files")) return E("QQ 聊天文件", "用户文件", "聊天记录 · 图片 · 文件", "用户数据");
        if (f == "WXWork" || Has(n, "WXWork Files")) return E("企业微信聊天文件", "用户文件", "聊天记录 · 文件", "用户数据");
        if (Has(n, "*.uproject")) return E(f, "用户文件", "Unreal 工程", "用户数据"); if (All(n, "Assets", "ProjectSettings")) return E(f, "用户文件", "Unity 工程", "用户数据"); if (Has(n, "project.godot")) return E(f, "用户文件", "Godot 工程", "用户数据");
        if (Has(n, "comfyui", "ComfyUI") && Has(n, "models", @"ComfyUI\models") || All(n, "comfy", "custom_nodes")) return E("ComfyUI", "开发与 AI", "AI 图像与视频模型", "用户数据"); if (Has(n, "webui.py", "webui-user.bat")) return E("Stable Diffusion WebUI", "开发与 AI", "AI 图像生成", "用户数据");
        if (Regex.IsMatch(f, "(?i)minecraft") || Has(n, ".minecraft") || All(n, "versions", "assets", "libraries")) return E("Minecraft", "游戏", "游戏版本 · 存档 · 资源", "待确认"); if (Has(n, "pyvenv.cfg")) return E(f, "开发与 AI", "Python 虚拟环境", "可重建"); if (Has(n, "conda-meta")) return E("Conda", "开发与 AI", "Python 发行版", "需卸载");
        if (f == "node_modules" || f == ".pnpm-store") return E("开发依赖包", "开发与 AI", "Node.js", "可重建"); if (All(n, "hub", "version.txt") || Has(n, "models--*")) return E("Hugging Face 模型", "开发与 AI", "AI 模型", "可重建");
        if (Has(n, ".git", "package.json", "pom.xml", "build.gradle", "Cargo.toml", "go.mod", "pyproject.toml", "CMakeLists.txt", "*.sln", "requirements.txt")) return E(f, "开发与 AI", "代码项目", "用户数据"); if (Has(n, "DCIM")) return E(f, "用户文件", "相机照片与视频", "用户数据"); if (Has(n, "draft_content.json", "root_meta_info.json")) return E("剪映草稿", "用户文件", "剪辑工程与素材", "用户数据");
        if (Has(n, "*.vhdx", "*.vmdk", "*.vdi")) return E(f, "开发与 AI", "虚拟机磁盘", "用户数据"); if (All(n, "bin", "include", "lib")) return E(f, "开发与 AI", "开发工具", "需卸载"); return null;
    }
    /// 自己没有标志、但里面主要是同一类内容的文件夹，例如装着多个工程的目录。
    static Entry Inside(Node n)
    {
        var g = n.Kids.Where(k => !k.IsFile).Take(40).SelectMany(k => k.Size * 5 > n.Size ? new[] { k }.Concat(k.Kids.Where(x => !x.IsFile && x.Size * 5 > n.Size)) : new[] { k }).Select(k => new { k, e = Shape(k) }).Where(x => x.e != null).GroupBy(x => x.e.Desc + "|" + x.e.Cat).OrderByDescending(x => x.Sum(y => y.k.Size)).FirstOrDefault();
        if (g == null || g.Sum(x => x.k.Size) * 10 < n.Size * 4) return null; var e0 = g.First().e; return new Entry { Name = n.Name, Cat = e0.Cat, Desc = e0.Desc, Advice = e0.Advice == "可重建" ? "待确认" : e0.Advice };
    }
    static Entry ByWord(string n)
    {
        if (Regex.IsMatch(n, "(?i)cache|缓存")) return new Entry { Cat = "应用数据", Desc = "缓存", Advice = "待确认" }; if (Regex.IsMatch(n, "(?i)backup|备份")) return new Entry { Cat = "用户文件", Desc = "备份", Advice = "待确认" };
        if (Regex.IsMatch(n, "(?i)te?mp$|^te?mp|临时")) return new Entry { Cat = "用户文件", Desc = "临时文件", Advice = "待确认" }; if (Regex.IsMatch(n, "(?i)download|下载")) return new Entry { Cat = "用户文件", Desc = "下载文件" }; if (Regex.IsMatch(n, "(?i)builds?$|release|构建")) return new Entry { Cat = "开发与 AI", Desc = "构建产物", Advice = "待确认" }; return null;
    }
    static readonly Dictionary<string, string> exes = Map<string>();
    /// 目录里最像主程序的 exe：优先同名，其次最大。
    static string MainExe(string dir)
    {
        lock (exes)
        {
            string r; if (exes.TryGetValue(dir, out r)) return r; r = null;
            try
            {
                Func<string, List<FileInfo>> top = d => new DirectoryInfo(d).EnumerateFiles("*.exe").Take(60).Where(f => !Regex.IsMatch(f.Name, @"(?i)unins|setup|crash|report|helper|update|install|vc_?redist|dxsetup")).ToList();
                var l = top(dir); if (l.Count == 0) foreach (var s in new DirectoryInfo(dir).EnumerateDirectories().Take(12)) try { l.AddRange(top(s.FullName)); } catch (Exception) { }
                string z = Norm(Path.GetFileName(dir)); var hit = l.OrderByDescending(f => Norm(Path.GetFileNameWithoutExtension(f.Name)) == z).ThenByDescending(f => z.Length > 2 && Norm(f.Name).StartsWith(z)).ThenByDescending(f => f.Length).FirstOrDefault(); if (hit != null) r = hit.FullName;
            }
            catch (Exception) { }
            return exes[dir] = r;
        }
    }
    static Entry FromExe(string dir)
    {
        string x = MainExe(dir); if (x == null) return null;
        try
        {
            var v = FileVersionInfo.GetVersionInfo(x); string p = (v.ProductName ?? "").Trim(); if (Norm(p).Length < 2 || Regex.IsMatch(p, @"(?i)operating system|^electron$|node\.?js|^python$|^(TODO|unity|bootstrap|installer?)|<")) p = (v.FileDescription ?? "").Trim();
            if (Norm(p).Length < 2 || p.Length > 60 || p.StartsWith("TODO")) return new Entry { Exe = x }; return new Entry { Name = Clean(p), Cat = "应用程序", Desc = (v.CompanyName ?? "").Trim(), Exe = x };
        }
        catch (Exception) { return new Entry { Exe = x }; }
    }
    static Entry InstalledAt(string path)
    {
        Entry s; if (installed.TryGetValue(path, out s)) return s; var hit = installed.Where(k => k.Key.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase)).Select(k => k.Value).ToList(); return hit.Count > 0 && hit.Select(h => h.Name).Distinct().Count() == 1 ? hit[0] : null;
    }
    /// 数据文件夹名对应哪个已安装的软件。
    static Entry NameLike(string folder)
    {
        string f = Regex.Replace(folder, @"(?i)^(com|org|io|net|cn)\.|[-_. ](desktop|app|client)$", ""); Entry e; string z = Norm(f); if (z.Length < 3 || Common.Contains(z) || Holder.IsMatch(folder)) return null;
        if (byName.TryGetValue(z, out e) || publisher.TryGetValue(z, out e)) return e; string last = Norm(f.Substring(f.LastIndexOf('.') + 1)); if (last.Length >= 4 && !Common.Contains(last) && byName.TryGetValue(last, out e)) return e;
        if (z.Length >= 5 && !Common.Contains(z)) { var h = byName.Where(k => k.Key.StartsWith(z) || k.Key.Length >= 5 && z.StartsWith(k.Key)).Select(k => k.Value).GroupBy(v => v.Name).ToList(); if (h.Count == 1) return h[0].First(); } return null;
    }
    public static string Content(Node n)
    {
        if (n.Size == 0) return "";
        return string.Join(" · ", n.Types.Select((v, i) => new { v, i }).Where(x => x.i < n.Types.Length - 1 && x.v * 100 / n.Size >= 15).OrderByDescending(x => x.v).Take(2).Select(x => Scanner.TypeNames[x.i] + " " + x.v * 100 / n.Size + "%"));
    }
    static int TopType(Node n) { int i = Array.IndexOf(n.Types, n.Types.Max()); return n.Size > 0 && i < n.Types.Length - 1 && n.Types[i] * 100 / n.Size >= 50 ? i : -1; }

    /// 目录对应的应用名称，用于提醒。
    public static string Label(string path)
    { try { Init(); Entry g = Match(path); if (g != null && !g.Box) return g.Name; if (installed.TryGetValue(path, out g) && !g.Shared) return g.Name; string n = Path.GetFileName(path); g = InstalledAt(path) ?? ByFolder(n); if (g != null && !g.Box && g.Name != "") return g.Name; g = NameLike(n); return g != null ? g.Name : n; } catch (Exception) { return Path.GetFileName(path); } }

    // ---------- 整块磁盘 ----------
    public static string DefaultAdvice(string cat) { return cat == "系统" ? "请勿删除" : cat == "应用程序" || cat == "游戏" ? "需卸载" : cat == "用户文件" ? "用户数据" : "应用管理"; }
    public static List<Item> Build(DiskScan s)
    {
        Init(); var d = new Dictionary<string, Item>(); Walk(s.Root, "", d, 0);
        if (s.Hidden > 200L << 20) d["hidden"] = new Item { Name = s.Full ? "系统保留空间" : "受保护内容", Cat = "受保护内容", Desc = s.Full ? "文件系统 · 保留空间" : "还原点 · 其他账户回收站", Advice = "请勿删除", Level = 2, Size = s.Hidden };
        var res = new List<Item>();
        foreach (var g in d.Values.GroupBy(i => i.Cat)) foreach (var h in g.GroupBy(i => i.Level))
        {
            var big = h.Where(i => i.Size >= 100L << 20 || i.Cat == "受保护内容").ToList(); res.AddRange(big); var small = h.Except(big).Where(i => i.Size > 0).OrderByDescending(i => i.Size).ToList(); if (small.Count == 0) continue; if (small.Count == 1) { res.Add(small[0]); continue; }
            res.Add(new Item { Name = "其他 " + small.Count + " 项", Cat = g.Key, Desc = "单项小于 100 MB", Advice = "", Level = h.Key, Size = small.Sum(i => i.Size), Nodes = small.SelectMany(i => i.Nodes).Distinct().OrderByDescending(n => n.Size).ToList() });
        }
        foreach (var i in res.Where(i => i.Exe == null && i.Nodes.Count > 0 && (i.Cat == "应用程序" || i.Cat == "应用数据" || i.Cat == "游戏" || i.Cat == "开发与 AI") && !i.Name.StartsWith("其他 ")))
        { Entry e; if (byName.TryGetValue(Norm(i.Name), out e) || (e = NameLike(i.Nodes[0].Name)) != null) i.Exe = e.Exe ?? (e.Loc == null ? null : MainExe(e.Loc)); if (i.Exe == null && i.Cat != "应用数据" && !i.Nodes[0].IsFile) i.Exe = MainExe(i.Nodes[0].Path); }
        return res.OrderByDescending(i => i.Size).ToList();
    }
    static void Add(Dictionary<string, Item> d, Entry e, string cat, int level, Node n, long size)
    {
        if (!string.IsNullOrEmpty(e.Cat)) cat = e.Cat; Item i; string key = cat + "|" + e.Name.ToLowerInvariant(); if (!d.TryGetValue(key, out i)) d[key] = i = new Item { Name = e.Name, Cat = cat, Desc = e.Desc, Advice = e.Advice == "" ? DefaultAdvice(cat) : e.Advice, Level = level, Exe = e.Exe };
        if (i.Exe == null) i.Exe = e.Exe; i.Nodes.Add(n); i.Size += size;
    }
    static readonly Regex Holder = new Regex(@"(?i)^(games?|software|softwares|soft|apps?|applications?|programs?|tools?|install(ed)?|游戏|软件|应用|程序|工具|安装)$");
    static void Walk(Node n, string cat, Dictionary<string, Item> d, int depth)
    {
        long loose = n.Size - n.Kids.Sum(k => k.Size); bool data = cat == "应用数据", prog = cat == "应用程序" || cat == "游戏";
        foreach (var k in n.Kids)
        {
            string p = k.Path; Entry r = Match(p), g; if (r != null) { if (r.Box) Walk(k, r.Cat, d, depth + 1); else Add(d, r, cat, 2, k, k.Size); continue; }
            if (!k.IsFile)
            {
                var steam = k.Name.Equals("steamapps", StringComparison.OrdinalIgnoreCase) ? k : k.Kids.FirstOrDefault(x => x.Name.Equals("steamapps", StringComparison.OrdinalIgnoreCase)); if (steam != null) { Steam(k, steam, d); continue; }
                if (games.TryGetValue(p, out g)) { Add(d, g, g.Cat, 2, k, k.Size); continue; }
                if (depth < 4 && games.Keys.Any(x => x.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase))) { Walk(k, prog ? cat : "应用程序", d, depth + 1); continue; }
                if (!(data && installed.ContainsKey(p)) && cat != "" && cat != "用户文件" && (r = ByFolder(k.Name)) != null) { if (r.Box) Walk(k, r.Cat == "" ? cat : r.Cat, d, depth + 1); else Add(d, r, cat, 2, k, k.Size); continue; }
                if (installed.TryGetValue(p, out g) && g.Shared && k.Kids.Count(x => !x.IsFile) > 1 && depth < 4) { Walk(k, "应用程序", d, depth + 1); continue; }
                if (installed.TryGetValue(p, out g)) { Add(d, Game(k) ? new Entry { Name = g.Name, Desc = g.Desc, Exe = g.Exe, Cat = "游戏" } : g, "", 2, k, k.Size); continue; }
                if (cat == "") { r = Shape(k); if (r != null) { Add(d, r, "", 2, k, k.Size); continue; } if ((r = Inside(k)) != null) { Add(d, r, "", 2, k, k.Size); continue; } if (Holder.IsMatch(k.Name) || InstalledUnder(p)) { Walk(k, "应用程序", d, depth + 1); continue; } }
                if (prog)
                {
                    g = InstalledAt(p); if (g != null) { Add(d, g, "应用程序", 2, k, k.Size); continue; } if (depth < 4 && InstalledUnder(p)) { Walk(k, cat, d, depth + 1); continue; }
                    r = Shape(k); if (r != null && r.Desc != "开发工具") { Add(d, r, "", 2, k, k.Size); continue; } bool game = Game(k); if (byName.TryGetValue(Norm(k.Name), out g)) { Add(d, new Entry { Name = g.Name, Desc = g.Desc, Exe = g.Exe ?? MainExe(p), Cat = game ? "游戏" : "应用程序" }, "", 2, k, k.Size); continue; }
                    g = FromExe(p); if (g != null && g.Desc != null && g.Desc.Length > 2 && k.Name.StartsWith(g.Desc.Split(' ', ',')[0] + " ", StringComparison.OrdinalIgnoreCase)) { g.Name = k.Name; g.Cat = "应用程序"; }
                    if (g != null && g.Name != null) { if (game) g.Cat = "游戏"; if (g.Desc == "") g.Desc = "应用程序"; Add(d, g, "", 2, k, k.Size); continue; } if (game) { Add(d, new Entry { Name = k.Name, Desc = "游戏本体", Exe = MainExe(p) }, "游戏", 2, k, k.Size); continue; }
                    g = NameLike(k.Name) ?? (depth > 1 && !Holder.IsMatch(n.Name) ? NameLike(n.Name) : null); if (g != null) { Add(d, new Entry { Name = g.Name, Desc = g.Desc, Exe = g.Exe }, cat, 2, k, k.Size); continue; }
                    r = r ?? Inside(k); if (r != null) { Add(d, r, "", 2, k, k.Size); continue; }
                }
                if (data)
                {
                    if (n.Name.Equals("Packages", StringComparison.OrdinalIgnoreCase)) { string pn; if (packages.TryGetValue(k.Name, out pn)) Add(d, new Entry { Name = pn, Desc = "Microsoft Store 应用数据" }, cat, 2, k, k.Size); else Add(d, new Entry { Name = "Microsoft Store 应用数据", Desc = "配置与缓存" }, cat, 2, k, k.Size); continue; }
                    if (k.Name.EndsWith("-updater", StringComparison.OrdinalIgnoreCase)) { Add(d, new Entry { Name = "应用更新包", Desc = "安装包缓存", Advice = "可重建" }, cat, 2, k, k.Size); continue; }
                    g = InstalledAt(p) ?? NameLike(k.Name); if (g != null) { Add(d, new Entry { Name = g.Name, Desc = g.Desc, Exe = g.Exe }, cat, 2, k, k.Size); continue; }
                    r = Shape(k); if (r != null) { Add(d, r, "", 2, k, k.Size); continue; } g = FromExe(p); if (g != null && g.Name != null) { g.Cat = ""; Add(d, g, cat, 2, k, k.Size); continue; }
                    string t = Content(k); Add(d, new Entry { Name = k.Name, Desc = Has(k, "Local Storage", "IndexedDB", "GPUCache") ? "Electron 应用数据" : "应用数据" + (t == "" ? "" : " · " + t), Advice = "待确认" }, cat, Has(k, "Local Storage", "IndexedDB", "GPUCache") ? 1 : 0, k, k.Size); continue;
                }
            }
            if (!k.IsFile && !prog && (r = ByWord(k.Name)) != null) { Add(d, new Entry { Name = k.Name, Desc = r.Desc, Advice = r.Advice, Cat = r.Cat }, "", 1, k, k.Size); continue; }
            string c = Content(k); int m = TopType(k); string c2 = cat == "" ? "用户文件" : cat; if (cat == "" && (m == 6 || m == 8)) c2 = "开发与 AI"; if (cat == "" && !k.IsFile && Game(k)) c2 = "游戏";
            Add(d, new Entry { Name = k.Name, Desc = (k.IsFile ? "文件" : "文件夹") + (c == "" ? "" : " · " + c), Advice = prog ? "待确认" : "" }, c2, m >= 0 ? 1 : 0, k, k.Size);
        }
        if (loose > 0) Add(d, new Entry { Name = "未归类小文件", Desc = "" }, cat == "" ? "用户文件" : cat, 1, n, loose);
    }
    static bool InstalledUnder(string p) { return installed.Keys.Any(x => x.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase)); }
    static bool Game(Node k) { return Has(k, "UnityPlayer.dll", "steam_api64.dll", "steam_appid.txt") || k.Size > 300L << 20 && k.Types[7] * 100 / k.Size >= 50; }
    static void Steam(Node lib, Node apps, Dictionary<string, Item> d)
    {
        var names = Map<string>(); try { foreach (var f in Directory.GetFiles(apps.Path, "appmanifest_*.acf")) { string t = File.ReadAllText(f); var a = Regex.Match(t, "\"name\"\\s+\"([^\"]+)\""); var b = Regex.Match(t, "\"installdir\"\\s+\"([^\"]+)\""); if (a.Success && b.Success) names[b.Groups[1].Value] = a.Groups[1].Value; } } catch (Exception) { }
        var common = apps.Kids.FirstOrDefault(x => x.Name.Equals("common", StringComparison.OrdinalIgnoreCase)); long used = 0;
        if (common != null) foreach (var k in common.Kids.Where(k => !k.IsFile)) { string nm; Add(d, new Entry { Name = names.TryGetValue(k.Name, out nm) ? nm : k.Name, Desc = "Steam 游戏", Exe = MainExe(k.Path) }, "游戏", 2, k, k.Size); used += k.Size; }
        if (lib.Size > used) Add(d, new Entry { Name = "Steam", Desc = "平台文件 · 创意工坊" }, "游戏", 2, lib, lib.Size - used);
    }
    /// 展开文件夹时的名称和类型。
    public static string One(Node n, out string name, out string exe)
    {
        Init(); exe = null; name = n.Name; string c = Content(n);
        if (n.IsFile) { int t = Array.FindIndex(n.Types, v => v > 0); if (n.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe = n.Path; return t >= 0 && t < n.Types.Length - 1 ? Scanner.TypeNames[t].Replace("压缩包和安装包", "压缩包 / 安装包") : "数据文件"; }
        string p = n.Path; Entry g, r = Match(p); if (r == null && p.IndexOf("AppData", StringComparison.OrdinalIgnoreCase) > 0) r = ByFolder(n.Name); if (r != null && !r.Box) { if (r.Name != n.Name) name = n.Name + "（" + r.Name + "）"; if (r.Desc != "") return r.Desc; }
        if (games.TryGetValue(p, out g) || installed.TryGetValue(p, out g)) { exe = g.Exe; if (g.Name != n.Name) name = n.Name + "（" + g.Name + "）"; return g.Desc == "" ? "应用程序" : g.Desc; } string pn; if (packages.TryGetValue(n.Name, out pn)) { name = pn; return "Microsoft Store 应用数据"; }
        string w; if (Words.TryGetValue(n.Name, out w)) return w + (c == "" ? "" : " · " + c); return c == "" ? "混合内容" : c;
    }
    static readonly Dictionary<string, string> Words = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
        {"cache","缓存"},{"caches","缓存"},{"code cache","缓存"},{"gpucache","显卡缓存"},{"cachestorage","网页缓存"},{"logs","运行日志"},{"log","运行日志"},{"temp","临时文件"},{"tmp","临时文件"},
        {"backup","备份"},{"backups","备份"},{"plugins","插件"},{"extensions","扩展插件"},{"models","模型文件"},{"user data","用户配置"},{"node_modules","开发依赖包"},{"downloads","下载的文件"},{"download","下载的文件"},
        {"DerivedDataCache","Unreal 派生数据缓存"},{"Intermediate","编译中间文件"},{"Saved","工程日志与自动备份"},{"Content","工程素材"},{"Binaries","编译出的程序"},{".git","Git 版本库"},{"steamapps","Steam 游戏"},{"msg","聊天附件"},{"video","视频"},{"file","文件"},{"image","图片"},{"images","图片"},{"saved games","游戏存档"},{"mods","模组"},{"steamapps\\common","Steam 游戏"},{"src","源代码"},{"dist","构建产物"},{"build","构建产物"},{"target","构建产物"},{"obj","编译中间文件"},{".venv","Python 虚拟环境"},{"venv","Python 虚拟环境"},{"checkpoints","AI 模型"},{"loras","AI 模型"},{"attach","聊天图片和附件"},{"db_storage","聊天记录数据库"},{"FileStorage","旧版微信的聊天文件"},{"WinSxS","Windows 组件存储"},{"System32","Windows 核心文件"},{"Installer","安装程序缓存"},{"com.lveditor.draft","剪映草稿"},{"WeChat Files","旧版微信的聊天文件"},{"Tencent Files","QQ 的聊天文件"},{"saves","游戏存档"} };
}
