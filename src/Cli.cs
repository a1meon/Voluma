using System; using System.Linq; using System.Text;
static class Cli
{
    public static bool Handles(string c) { return c == "appmove" || c == "apprestore" || c == "index" || c == "junk"; }
#if CLI
    static int Main(string[] a) { Console.OutputEncoding = Encoding.UTF8; return Run(a); }
#endif
    public static int Run(string[] a)
    {
        int cut = Array.IndexOf(a, "--data"); if (cut >= 0) a = a.Where((x, i) => i != cut && i != cut + 1).ToArray(); Core.LoadSettings(); int fail = 0;
        string cmd = a.Length > 0 ? a[0] : "list";
        if (cmd == "index") return Link.Serve(a[1], int.Parse(a[2]));
        // 提权清理：只接受内置分类的名称，不接受路径
        if (cmd == "junk") { string m; try { m = Junk.Clean(a[1].Split(',').Where(x => x == "systemp" || x == "update" || x == "syscrash")).ToString(); } catch (Exception e) { m = e.Message; fail = 1; } if (a.Length > 2) System.IO.File.WriteAllText(a[2], m, Encoding.UTF8); return fail; }
#if CLI
        if (cmd == "junkscan") { var t = System.Diagnostics.Stopwatch.StartNew(); foreach (var i in Junk.Scan().Concat(a.Length > 1 ? Junk.ScanAdmin() : new System.Collections.Generic.List<JunkItem>()).OrderByDescending(i => i.Size)) Console.WriteLine((i.Size >> 20) + " MB\t" + i.Count + "\t" + i.Name + "\t" + (i.Busy ? "使用中" : i.On ? "默认勾选" : "不勾选") + "\t" + i.Path); Console.WriteLine(t.ElapsedMilliseconds + " ms"); return 0; }
        if (cmd == "junktime") { Junk.Time(); return 0; }
        if (cmd == "junkadmin") { if (!Link.Start().Result) return 1; foreach (var i in Link.JunkAdmin().Result) Console.WriteLine(i.Size + "\t" + i.Count + "\t" + i.Name + "\t" + i.Path); return 0; }
        if (cmd == "diff")
        {
            string keep = Core.Dir; var x = Scanner.Load(a[1] + ":\\"); Core.Dir = a[2]; var y = Scanner.Load(a[1] + ":\\"); Core.Dir = keep; Action<Node, Node, int> go = null; go = (p, q, lv) => { foreach (var k in p.Kids.Concat(q.Kids).GroupBy(k => k.Name.ToLowerInvariant())) { var u = p.Kids.FirstOrDefault(z => z.Name.ToLowerInvariant() == k.Key); var v = q.Kids.FirstOrDefault(z => z.Name.ToLowerInvariant() == k.Key); long g = (u == null ? 0 : u.Size) - (v == null ? 0 : v.Size); if (Math.Abs(g) < 700L << 20) continue; Console.WriteLine(new string(' ', lv * 2) + k.First().Name + " " + Core.Gb(Math.Abs(g)) + (g > 0 ? " 旧多" : " 新多")); if (u != null && v != null && lv < 5) go(u, v, lv + 1); } }; go(x.Root, y.Root, 0); return 0;
        }
        if (cmd == "patch")
        {
            var old = System.IO.File.ReadAllBytes(a[1]); var now = System.IO.File.ReadAllBytes(a[2]); byte[] best = null; foreach (long t in new long[] { 0x1, 0xF, 0x3F, 0x7F, 0x1FF }) try { var d = Patch.Create(old, now, t); Console.WriteLine("0x" + t.ToString("X") + " " + d.Length); if (best == null || d.Length < best.Length) best = d; } catch (Exception e) { Console.WriteLine("0x" + t.ToString("X") + " " + e.Message); }
            if (best == null || !Patch.Apply(old, best).SequenceEqual(now)) { Console.WriteLine("补丁校验失败"); return 1; } System.IO.File.WriteAllBytes(a[3], best); return 0;
        }
        if (cmd == "sleep") { System.IO.FileStream f = a.Length > 1 ? new System.IO.FileStream(a[1], System.IO.FileMode.OpenOrCreate, System.IO.FileAccess.ReadWrite, System.IO.FileShare.None) : null; System.Threading.Thread.Sleep(90000); if (f != null) f.Dispose(); return 0; }
        if (cmd == "holders") { foreach (var p in Core.Holders(a[1])) Console.WriteLine(p.Name); return 0; }
        if (cmd == "bench")
        {
            var t = System.Diagnostics.Stopwatch.StartNew(); if (!Link.Start().Result) { Console.WriteLine("未能提权"); return 1; } Console.WriteLine("启动索引进程 " + t.ElapsedMilliseconds + " ms"); t.Restart(); Link.Load().Wait(); System.Collections.Generic.List<DriveState> st; do { System.Threading.Thread.Sleep(50); st = Link.State().Result; } while (st.Any(d => !d.Ready && d.Error == "") || st.Count == 0); Console.WriteLine("全部磁盘就绪 " + t.ElapsedMilliseconds + " ms");
            foreach (var d in st) Console.WriteLine(d.Letter + " 文件 " + d.Files + " 目录 " + d.Dirs + " 用时 " + d.Seconds.ToString("0.00") + " s 实时 " + d.Live + " " + d.Error);
            foreach (var q in new[] { "e", "cache", "微信", "*.mp4", "steamapps", "vale docs", "voluma\\src", "UnrealEditor.exe" }) { t.Restart(); var r = Link.Search(q, "Rank", true, 500).Result; Console.WriteLine("搜 " + q + "：" + r.Total + " 项，查询 " + r.Ms.ToString("0.0") + " ms，往返 " + t.ElapsedMilliseconds + " ms，首条 " + (r.Items.Count > 0 ? r.Items[0].Path : "")); }
            foreach (var d in st.Where(d => d.Ready)) { t.Restart(); var s = Link.Tree(d.Letter + ":").Result; Console.WriteLine("树 " + d.Letter + " " + Core.Gb(s.Root.Size) + " files=" + s.Root.Files + " hidden=" + Core.Gb(s.Hidden) + " " + t.ElapsedMilliseconds + " ms"); if (a.Length > 1) Scanner.Save(s); }
            string f = System.IO.Path.Combine(Core.Dir, "实时 测试 zqx.bin"); System.IO.File.WriteAllBytes(f, new byte[12345]); t.Restart(); SearchResult x; do { System.Threading.Thread.Sleep(50); x = Link.Search("zqx.bin", "Rank", true, 9).Result; } while (x.Total == 0 && t.ElapsedMilliseconds < 5000); Console.WriteLine("新文件可搜到 " + t.ElapsedMilliseconds + " ms，大小 " + (x.Total > 0 ? x.Items[0].Size : -1)); System.IO.File.Delete(f); t.Restart(); do { System.Threading.Thread.Sleep(50); x = Link.Search("zqx.bin", "Rank", true, 9).Result; } while (x.Total > 0 && t.ElapsedMilliseconds < 5000); Console.WriteLine("删除后消失 " + t.ElapsedMilliseconds + " ms，剩 " + x.Total);
            Func<string> mem = () => string.Join(" ", System.Diagnostics.Process.GetProcessesByName("voluma-cli").Where(p => p.Id != System.Diagnostics.Process.GetCurrentProcess().Id).Select(p => p.PrivateMemorySize64 / 1048576 + " MB")); Console.WriteLine("索引进程内存 " + mem()); Link.Drop().Wait(); Console.WriteLine("释放后 " + mem()); return 0;
        }
#endif
        if (cmd == "env") { foreach (var l in Core.ApplyEnv()) Console.WriteLine(l); return 0; }
        if (cmd == "discover") { foreach (var k in Core.Discover()) Console.WriteLine(Core.Gb(k.Value) + "  " + k.Key); return 0; }
        if (cmd == "plan") { Console.WriteLine(string.Join(" | ", Core.InstallerPlan(a[1]).Select(x => x ?? "未知"))); return 0; }
        if (cmd == "packaged") { Console.WriteLine(Core.IsPackaged()); return 0; }
        if (cmd == "redirect")
        {
            foreach (var x in Core.Redirects()) { string m; try { m = Core.Redirect(x); } catch (Exception e) { m = "失败：" + e.Message; fail++; } Console.WriteLine(x.Name + "\t" + m); }
            Console.WriteLine("DONE fail=" + fail); return fail;
        }
        if (cmd == "scan") { var t = System.Diagnostics.Stopwatch.StartNew(); var r = Scanner.Run(a[1] + ":\\", null, System.Threading.CancellationToken.None); Scanner.Save(r); Console.WriteLine(a[1] + " " + Core.Gb(r.Root.Size) + " files=" + r.Root.Files + " hidden=" + Core.Gb(r.Hidden) + " sec=" + t.Elapsed.TotalSeconds.ToString("0")); return 0; }
        if (cmd == "disk")
        {
            var r = Scanner.Load(a[1] + ":\\"); double min = a.Length > 2 ? double.Parse(a[2]) : 0.1; var its = Explain.Build(r); long tot = its.Sum(i => i.Size); Console.WriteLine("识别 " + its.Where(i => i.Level == 2).Sum(i => i.Size) * 100 / tot + "%  按内容 " + its.Where(i => i.Level == 1).Sum(i => i.Size) * 100 / tot + "%  未识别 " + its.Where(i => i.Level == 0).Sum(i => i.Size) * 100 / tot + "%");
            foreach (var g in its.GroupBy(i => i.Cat).OrderByDescending(g => g.Sum(i => i.Size))) { Console.WriteLine("### " + g.Key + "  " + Core.Gb(g.Sum(i => i.Size))); foreach (var i in g) if (i.Size > min * 1073741824) Console.WriteLine((i.Level == 2 ? "  " : i.Level == 1 ? "~ " : "? ") + Core.Gb(i.Size) + "  " + i.Name + " | " + i.Desc + " | " + i.Advice + " | " + string.Join(" ; ", i.Nodes.Take(3).Select(n => n.Path))); }
            return 0;
        }
        if (cmd == "targets") { foreach (var d in System.IO.DriveInfo.GetDrives()) Console.WriteLine(d.Name + " " + (Core.DriveIssue(d.Name) ?? "可用")); return 0; }
        if (cmd == "watch") { foreach (var x in Core.Watch(true)) Console.WriteLine("NEW " + x.Name + "\t" + x.Path); return 0; }
        if (cmd == "autostart") { if (a.Length > 1) Core.AutoStart = a[1] == "on"; Console.WriteLine(Core.AutoStart); return 0; }
        if (cmd == "appmove" || cmd == "apprestore")
        {
            string m; try { m = cmd == "appmove" ? Core.Move(Core.AppRule(a[1])) : Core.Restore(Core.AppRule(a[1])); } catch (Exception e) { m = "失败：" + e.Message; fail = 1; }
            Console.WriteLine(m); if (a.Length > 2) System.IO.File.WriteAllText(a[2], m, Encoding.UTF8); return fail;
        }
        var rules = Core.Rules(); int id;
        for (int i = 0; i < rules.Count; i++)
        {
            if (cmd != "list" && !(a.Length > 1 && (a[1] == "all" || (int.TryParse(a[1], out id) && id == i)))) continue;
            string r; try { r = cmd == "move" ? Core.Move(rules[i]) : cmd == "restore" ? Core.Restore(rules[i]) : (Core.IsLink(rules[i].Path) ? "已迁移 " : "") + Core.Gb(Core.SizeOf(rules[i].Path)); }
            catch (Exception e) { r = "失败：" + e.Message; fail++; }
            Console.WriteLine(i + "\t" + rules[i].Name + "\t" + r);
        }
        Console.WriteLine("DONE fail=" + fail); return fail;
    }
}
