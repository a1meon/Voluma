using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WF = System.Windows.Forms;

/// 表格的一行。
public class Row : INotifyPropertyChanged
{
    public string Name { get; set; } public string Desc { get; set; } public string Cat { get; set; } public string Status { get; set; } public string Path { get; set; } public string Glyph { get; set; } public string PctText { get { return Pct >= 0.0995 ? (Pct * 100).ToString("0") + "%" : Pct >= 0.001 ? (Pct * 100).ToString("0.0") + "%" : "<0.1%"; } }
    public Brush Brush { get; set; } public Brush StatusBrush { get; set; } public long Size; public int Files; public long Date; public double Pct; public List<Node> Nodes; public string Exe; public bool IsFile; ImageSource icon;
    public ImageSource Icon { get { return icon; } set { icon = value; Glyph = ""; if (PropertyChanged != null) { PropertyChanged(this, new PropertyChangedEventArgs("Icon")); PropertyChanged(this, new PropertyChangedEventArgs("Glyph")); } } }
    public string SizeText { get { return Fmt.Size(Size); } } public string FilesText { get { return Files > 0 ? Files.ToString("N0") : ""; } } public bool Stamp; public string DateText { get { return Date > 0 ? DateTime.FromFileTime(Date).ToString(Stamp ? "yyyy-MM-dd HH:mm" : "yyyy-MM-dd") : ""; } } public double Bar { get { return Math.Max(2, 60 * Pct); } }
    public string Label { get { return Name + "，" + (Cat ?? "") + "，" + SizeText; } } public event PropertyChangedEventHandler PropertyChanged;
    public bool CanEnter { get { return Nodes.Count > 0 && !(Nodes.Count == 1 && (Nodes[0].IsFile || Nodes[0].Kids.Count == 0)); } }
}

class Ui
{
    static readonly Dictionary<string, Color> Hue = new Dictionary<string, string> { { "应用程序", "#3987E5" }, { "应用数据", "#9085E9" }, { "用户文件", "#D55181" }, { "开发与 AI", "#199E70" }, { "游戏", "#D95926" }, { "系统", "#7C8494" }, { "受保护内容", "#5A616E" } }.ToDictionary(k => k.Key, k => (Color)ColorConverter.ConvertFromString(k.Value));
    static readonly Dictionary<string, string> Mark = new Dictionary<string, string> { { "请勿删除", "#F0908F" }, { "可清理", "#6CCB9F" }, { "可重建", "#6CCB9F" }, { "待确认", "#E3B25A" } };
    class Level { public string Title; public string Cat; public List<Node> Nodes; }
    readonly Window w; readonly StackPanel page; readonly bool shot; readonly Treemap map = new Treemap(); readonly ListView table; bool busy, quit; string drive = Core.Sys, sort = "Size"; bool desc = true;
    readonly List<Level> trail = new List<Level>(); readonly Dictionary<string, DiskScan> scans = new Dictionary<string, DiskScan>(); readonly Dictionary<string, List<Item>> items = new Dictionary<string, List<Item>>(); List<Row> rows = new List<Row>(); string scanning; int iconRun;
    readonly DispatcherTimer toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) }, findTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };

    T F<T>(string n) where T : class { return w.FindName(n) as T; }
    static Brush B(string c) { var b = (Brush)new BrushConverter().ConvertFromString(c); b.Freeze(); return b; }
    static Brush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    static TextBlock T(string s, double size = 12.5, string color = "#E8EAEE", bool bold = false) { return new TextBlock { Text = s, FontSize = size, Foreground = B(color), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap }; }
    const string Soft = "#949BA8";
    static Border Card(UIElement c, double pad = 16) { return new Border { Background = B("#14161A"), CornerRadius = new CornerRadius(5), BorderBrush = B("#23262D"), BorderThickness = new Thickness(1), Padding = new Thickness(pad), Margin = new Thickness(0, 0, 0, 12), Child = c }; }
    Button Btn(string text, string style, Action act) { var b = new Button { Content = text, Style = (Style)w.FindResource(style), VerticalAlignment = VerticalAlignment.Center }; b.Click += (s, e) => act(); return b; }
    static StackPanel V(params UIElement[] e) { var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; foreach (var x in e) if (x != null) s.Children.Add(x); return s; }
    static DockPanel Line(UIElement main, params UIElement[] right) { var d = new DockPanel(); foreach (var r in right.Reverse()) { DockPanel.SetDock(r, Dock.Right); d.Children.Add(r); } d.Children.Add(main); return d; }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
    static readonly string[] Navs = { "NavDisk", "NavCache", "NavGuard", "NavInstall", "NavJunk", "NavMem", "NavSet" };
    Ui(bool shot)
    {
        this.shot = shot; using (var s = typeof(Ui).Assembly.GetManifestResourceStream("Ui.xaml")) w = (Window)XamlReader.Load(s); Treemap.Motion = Motion = !shot && SystemParameters.ClientAreaAnimation;
        page = F<StackPanel>("Page"); table = F<ListView>("Table"); F<Grid>("MapHost").Children.Add(map); using (var ic = new System.Drawing.Icon(System.Drawing.Icon.ExtractAssociatedIcon(Core.Exe), 32, 32)) w.Icon = F<Image>("Logo").Source = Imaging.CreateBitmapSourceFromHIcon(ic.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        w.SourceInitialized += (s, e) => { var h = new WindowInteropHelper(w).Handle; int on = 1, round = 2; if (DwmSetWindowAttribute(h, 20, ref on, 4) != 0) DwmSetWindowAttribute(h, 19, ref on, 4); DwmSetWindowAttribute(h, 33, ref round, 4); };
        F<Button>("CapMin").Click += (s, e) => w.WindowState = WindowState.Minimized; F<Button>("CapMax").Click += (s, e) => w.WindowState = w.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; F<Button>("CapClose").Click += (s, e) => w.Close();
        w.StateChanged += (s, e) => { bool m = w.WindowState == WindowState.Maximized; F<Grid>("Frame").Margin = m ? new Thickness(SystemParameters.WindowResizeBorderThickness.Left + 4) : new Thickness(0); F<Button>("CapMax").Content = m ? "\uE923" : "\uE922"; };
        w.SizeChanged += (s, e) => F<ColumnDefinition>("SideCol").Width = new GridLength(w.ActualWidth < 1140 ? 0 : 268);
        toastTimer.Tick += (s, e) => { toastTimer.Stop(); if (!busy) Out(F<Border>("Toast"), 10); };
        foreach (var n in Navs) { string k = n; F<RadioButton>(n).Checked += (s, e) => { Slide(); if (k != "NavDisk") { quiet = true; F<TextBox>("Find").Text = ""; quiet = false; } Show(k == "NavDisk"); if (k == "NavDisk") Disk(2); else if (k == "NavJunk") JunkPage(); else if (k == "NavCache") Cache(); else if (k == "NavGuard") Guard(); else if (k == "NavInstall") InstallPage(); else if (k == "NavMem") Memory(); else Settings(); }; }
        F<Button>("ScanBtn").Click += (s, e) => Scan(drive); F<Button>("IndexBtn").Click += async (s, e) => { await Index(true); };
        table.SizeChanged += (s, e) => Fit(); table.SelectionChanged += (s, e) => Picked(); table.MouseDoubleClick += (s, e) => { if (Up<ListViewItem>(e.OriginalSource as DependencyObject) != null) Go(table.SelectedItem as Row); };
        table.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) => { var h = e.OriginalSource as GridViewColumnHeader; if (h == null || h.Tag == null) return; string k = (string)h.Tag; if (finding) { if (k != "Name" && k != "Size" && k != "Date") return; if (k == fsort) fdesc = !fdesc; else { fsort = k; fdesc = k != "Name"; } Find_(); return; } if (k == sort) desc = !desc; else { sort = k; desc = k == "Size" || k == "Files" || k == "Date"; } Sort(); }));
        map.Picked += t => { table.SelectedItem = t.Tag; if (t.Tag != null) table.ScrollIntoView(t.Tag); }; map.Opened += t => Enter(t.Tag as Row);
        table.ContextMenu = map.ContextMenu = Menu_(); table.ContextMenuOpening += (s, e) => { if (Up<ListViewItem>(e.OriginalSource as DependencyObject) == null) e.Handled = true; };
        var find = F<TextBox>("Find"); find.TextChanged += (s, e) => { F<TextBlock>("FindHint").Visibility = F<TextBlock>("FindKey").Visibility = find.Text == "" ? Visibility.Visible : Visibility.Collapsed; if (quiet) return; if (find.Text.Trim() != "" && !On("NavDisk")) { quiet = true; F<RadioButton>("NavDisk").IsChecked = true; quiet = false; } findTimer.Stop(); findTimer.Interval = TimeSpan.FromMilliseconds(Link.Up ? 40 : 250); findTimer.Start(); }; findTimer.Tick += (s, e) => { findTimer.Stop(); if (find.Text.Trim() == "") { if (finding) Leave(); } else Find_(); };
        find.GotKeyboardFocus += (s, e) => F<Border>("FindBox").BorderBrush = B("#3E78D8"); find.LostKeyboardFocus += (s, e) => F<Border>("FindBox").BorderBrush = B("#30343D"); F<Border>("FindBox").MouseLeftButtonDown += (s, e) => find.Focus();
        w.PreviewKeyDown += (s, e) =>
        {
            if (e.Key == Key.Escape) { if (ask != null) ask.TrySetResult(false); else if (find.Text != "") find.Text = ""; return; } if (ask != null) return; if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { find.Focus(); find.SelectAll(); e.Handled = true; } if (F<Grid>("DiskPage").Visibility != Visibility.Visible) return;
            if (e.Key == Key.Down && find.IsKeyboardFocused && table.Items.Count > 0) { table.SelectedIndex = 0; table.UpdateLayout(); var it = table.ItemContainerGenerator.ContainerFromIndex(0) as ListViewItem; if (it != null) it.Focus(); e.Handled = true; } if (e.Key == Key.Enter && table.IsKeyboardFocusWithin) { Go(table.SelectedItem as Row); e.Handled = true; } if (e.Key == Key.Back && !find.IsKeyboardFocused && trail.Count > 0 && !finding) { Back(trail.Count - 1); e.Handled = true; } if (e.Key == Key.F5) Scan(drive); if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && table.IsKeyboardFocusWithin) CopyPath(table.SelectedItem as Row);
        };
        w.Drop += (s, e) => { var f = e.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null) Install(f[0]); }; w.Loaded += (s, e) => { Smooth(Down<ScrollViewer>(table)); Smooth(F<ScrollViewer>("Scroll")); Slide(); };
        F<Button>("AskYes").Click += (s, e) => { if (ask != null) ask.TrySetResult(true); }; F<Button>("AskNo").Click += (s, e) => { if (ask != null) ask.TrySetResult(false); };
        w.Closing += (s, e) => { if (quit || shot) return; e.Cancel = true; if (!Core.KeepTray && !busy) { Quit(); return; } w.Hide(); Rest(); string f = Path.Combine(Core.Dir, "tray-told"); if (!File.Exists(f)) { File.WriteAllText(f, ""); tray.ShowBalloonTip(6000, "Voluma 仍在运行", "右键托盘图标可退出", WF.ToolTipIcon.None); } };
    }
    bool quiet, finding, fdesc = true; string fsort = "Rank"; static bool Motion;
    // ---------- 动效 ----------
    static readonly CubicEase EaseOut = new CubicEase { EasingMode = EasingMode.EaseOut };
    static DoubleAnimation To(double to, int ms, double? from = null) { var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = EaseOut }; if (from != null) a.From = from; return a; }
    static TranslateTransform Tr(UIElement e) { var t = e.RenderTransform as TranslateTransform; if (t == null || t.IsFrozen) e.RenderTransform = t = new TranslateTransform(); return t; }
    /// 出现：淡入并轻微上移
    static void In(UIElement e, double dy = 8, int ms = 200) { e.Visibility = Visibility.Visible; if (!Motion) { e.BeginAnimation(UIElement.OpacityProperty, null); return; } e.BeginAnimation(UIElement.OpacityProperty, To(1, ms, 0)); Tr(e).BeginAnimation(TranslateTransform.YProperty, To(0, ms + 60, dy)); }
    static void Out(UIElement e, double dy = 8, int ms = 160) { if (!Motion) { e.Visibility = Visibility.Collapsed; return; } var a = To(0, ms); a.Completed += (s, x) => { if (e.Opacity < 0.01) e.Visibility = Visibility.Collapsed; }; e.BeginAnimation(UIElement.OpacityProperty, a); Tr(e).BeginAnimation(TranslateTransform.YProperty, To(dy, ms)); }
    void Slide() { var n = Navs.Select(F<RadioButton>).FirstOrDefault(r => r.IsChecked == true); if (n == null || !n.IsLoaded) return; var m = F<Border>("NavMark"); double y = n.TranslatePoint(new Point(0, 17), (UIElement)m.Parent).Y; if (Motion) Tr(m).BeginAnimation(TranslateTransform.YProperty, To(y, 260)); else Tr(m).Y = y; }
    void Running(bool on) { var r = F<Border>("Run"); if (on == (r.Visibility == Visibility.Visible)) return; r.Visibility = on ? Visibility.Visible : Visibility.Collapsed; Tr(r).BeginAnimation(TranslateTransform.XProperty, on && Motion ? new DoubleAnimation(-260, w.ActualWidth, TimeSpan.FromMilliseconds(1300)) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } } : null); }
    /// 滚轮平滑滚动
    static void Smooth(ScrollViewer v)
    {
        if (v == null || !Motion) return; double goal = 0; bool run = false; EventHandler step = null; var clock = new Stopwatch(); step = (s, e) => { double dt = Math.Min(50, clock.Elapsed.TotalMilliseconds); clock.Restart(); double d = goal - v.VerticalOffset; if (Math.Abs(d) < 0.6) { v.ScrollToVerticalOffset(goal); CompositionTarget.Rendering -= step; run = false; return; } v.ScrollToVerticalOffset(v.VerticalOffset + d * (1 - Math.Exp(-dt / 55))); };
        v.PreviewMouseWheel += (s, e) => { if (e.Handled || Keyboard.Modifiers != ModifierKeys.None) return; if (!run) goal = v.VerticalOffset; goal = Math.Max(0, Math.Min(v.ScrollableHeight, goal - e.Delta * 0.9)); e.Handled = true; if (!run) { run = true; clock.Restart(); CompositionTarget.Rendering += step; } };
    }
    static TT Down<TT>(DependencyObject d) where TT : DependencyObject { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) { var c = VisualTreeHelper.GetChild(d, i); var r = c as TT ?? Down<TT>(c); if (r != null) return r; } return null; }
    static TT Up<TT>(DependencyObject d) where TT : DependencyObject { while (d != null && !(d is TT)) d = d is Visual ? VisualTreeHelper.GetParent(d) : null; return d as TT; }
    void Show(bool disk) { F<TextBlock>("Info").Text = ""; F<ScrollViewer>("Scroll").Visibility = Visibility.Collapsed; F<Grid>("DiskPage").Visibility = Visibility.Collapsed; if (disk) In(F<Grid>("DiskPage")); else In(F<ScrollViewer>("Scroll")); }
    bool On(string nav) { return F<RadioButton>(nav).IsChecked == true; }

    // ---------- 通用 ----------
    TaskCompletionSource<bool> ask;
    async Task<bool> Ask(string title, string text, string ok, UIElement body = null, bool cancel = true)
    {
        if (ask != null) return false; F<TextBlock>("AskTitle").Text = title; F<TextBlock>("AskText").Text = text; F<TextBlock>("AskText").Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible; F<Button>("AskYes").Content = ok; F<Button>("AskNo").Visibility = cancel ? Visibility.Visible : Visibility.Collapsed;
        var b = F<StackPanel>("AskBody"); b.Children.Clear(); if (body != null) b.Children.Add(body); var o = F<Grid>("Overlay"); o.Visibility = Visibility.Visible; if (Motion) { o.BeginAnimation(UIElement.OpacityProperty, To(1, 160, 0)); var z = (ScaleTransform)F<Border>("Dialog").RenderTransform; if (z.IsFrozen) F<Border>("Dialog").RenderTransform = z = new ScaleTransform(); z.BeginAnimation(ScaleTransform.ScaleXProperty, To(1, 220, 0.96)); z.BeginAnimation(ScaleTransform.ScaleYProperty, To(1, 220, 0.96)); } else o.BeginAnimation(UIElement.OpacityProperty, null); F<Button>(cancel ? "AskNo" : "AskYes").Focus();
        ask = new TaskCompletionSource<bool>(); bool r = await ask.Task; ask = null; if (!Motion) o.Visibility = Visibility.Collapsed; else { var a = To(0, 130); a.Completed += (s, e) => { if (ask == null) o.Visibility = Visibility.Collapsed; }; o.BeginAnimation(UIElement.OpacityProperty, a); } return r;
    }
    void Say(string s) { w.Dispatcher.BeginInvoke((Action)(() => { F<TextBlock>("ToastText").Text = s; var t = F<Border>("Toast"); if (t.Visibility != Visibility.Visible || t.Opacity < 0.9) In(t, 14, 220); toastTimer.Stop(); toastTimer.Start(); })); }
    async Task Work(string text, Func<string> job)
    {
        if (busy) { Say("上一项操作进行中"); return; } busy = true; Say(text); string r; try { r = await Task.Run(job); } catch (Exception e) { r = "未完成：" + e.Message; } busy = false; Say(r);
    }
    void Head(string title) { page.Children.Clear(); F<ScrollViewer>("Scroll").ScrollToTop(); var t = T(title, 18, bold: true); t.Margin = new Thickness(0, 0, 0, 14); page.Children.Add(t); }
    void Sub(string s, UIElement right = null) { var t = T(s, 14, bold: true); t.VerticalAlignment = VerticalAlignment.Center; var l = right == null ? Line(t) : Line(t, right); l.Margin = new Thickness(0, 8, 0, 8); page.Children.Add(l); }
    static void Explorer(string p, bool select) { if (!Directory.Exists(p) && !File.Exists(p)) return; try { Process.Start("explorer.exe", (select ? "/select," : "") + "\"" + p + "\""); } catch (Win32Exception) { } }

    // ---------- 空间分析 ----------
    async void Live() { while (true) { await Task.Delay(700); if (!finding || !w.IsVisible || !Link.Up || indexing) continue; int v = states.Sum(d => d.Version); states = await Link.State(); if (states.Sum(d => d.Version) != v && finding) Find_(true); } }
    void Disk(int move = 0)
    {
        var bar = F<StackPanel>("Drives"); bar.Children.Clear();
        foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && (d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable)))
        {
            string root = d.Name; double use = 1 - (double)d.TotalFreeSpace / d.TotalSize; bool tight = use > 0.9; var g = new Grid { Width = 72, Height = 4, Margin = new Thickness(10, 1, 10, 0), VerticalAlignment = VerticalAlignment.Center }; g.Children.Add(new Border { Background = B("#30343D"), CornerRadius = new CornerRadius(2) }); g.Children.Add(new Border { Background = B(tight ? "#E66767" : "#3987E5"), CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(3, 72 * use) });
            var p = new StackPanel { Orientation = Orientation.Horizontal }; p.Children.Add(T(root.TrimEnd('\\'), 12.5, bold: true)); p.Children.Add(g); p.Children.Add(T("可用 " + Fmt.Size(d.TotalFreeSpace), 12, tight ? "#F0908F" : Soft));
            var b = new RadioButton { GroupName = "drive", Style = (Style)w.FindResource("Tab"), Content = p, IsChecked = root == drive, ToolTip = d.VolumeLabel + "　" + Fmt.Size(d.TotalSize - d.TotalFreeSpace) + " / " + Fmt.Size(d.TotalSize) }; AutomationProperties.SetName(b, root.Substring(0, 1) + " 盘"); b.Checked += (s, e) => { drive = root; trail.Clear(); only = null; bool f = finding; if (f) { quiet = true; F<TextBox>("Find").Text = ""; quiet = false; Layout_(false); } LoadDrive(); Fill(2); }; bar.Children.Add(b);
        }
        if (F<TextBox>("Find").Text.Trim() != "") { Find_(); return; } if (finding) Layout_(false); LoadDrive(); if (rows.Count > 0 && shown == drive) { Picked(); return; } Fill(move);
    }
    void LoadDrive() { if (!scans.ContainsKey(drive) && scanning != drive && loading.Add(drive)) LoadSaved(drive); }
    readonly HashSet<string> loading = new HashSet<string>(), fresh = new HashSet<string>(); string only;
    /// 先显示上次的结果，索引就绪后换成最新的。
    async void LoadSaved(string root)
    {
        var r = await Task.Run(() => { try { var s = Scanner.Load(root); return s == null ? null : Tuple.Create(s, Explain.Build(s)); } catch (Exception) { return null; } }); loading.Remove(root);
        if (r != null && !scans.ContainsKey(root)) { scans[root] = r.Item1; items[root] = r.Item2; } if (On("NavDisk") && drive == root && !finding) Fill(2); if (!fresh.Contains(root) && (Link.Up || r == null)) Scan(root);
    }
    // ---------- 极速索引 ----------
    List<DriveState> states = new List<DriveState>(); bool indexing;
    async Task Index(bool force)
    {
        if (indexing || !force && Link.Refused) return; indexing = true; IndexText();
        if (await Link.Start()) { var load = Link.Load(); do { states = await Link.State(); IndexText(); foreach (var d in states.Where(d => d.Ready)) { string r = d.Letter + ":\\"; if (!fresh.Contains(r) && scanning == null && !loading.Contains(r) && r == drive && w.IsVisible) Scan(r); } if (states.Count > 0 && states.All(d => d.Ready || d.Error != "")) break; await Task.Delay(120); } while (Link.Up); }
        indexing = false; IndexText(); if (finding) Find_();
    }
    void IndexText()
    {
        bool on = Link.Up; F<Button>("IndexBtn").Visibility = !on && !indexing ? Visibility.Visible : Visibility.Collapsed; int n = states.Sum(d => d.Files + d.Dirs); F<TextBlock>("IndexText").Text = !on && !indexing ? "" : indexing && states.Any(d => !d.Ready && d.Error == "") || states.Count == 0 ? "正在建立索引" : n == 0 ? "" : n.ToString("N0") + " 个对象　·　" + (states.Where(d => d.Ready).All(d => d.Live) ? "实时" : "已索引"); Running(indexing || scanning != null || busy);
    }
    /// 窗口隐藏一分钟后释放索引和界面数据，只保留写入监控。
    async void Rest() { int k = ++rest; await Task.Delay(shot ? 0 : 60000); if (k != rest || w.IsVisible || busy) return; scans.Clear(); items.Clear(); fresh.Clear(); states.Clear(); icons.Clear(); extIcons.Clear(); rows = new List<Row>(); shown = null; trail.Clear(); table.ItemsSource = null; map.Set(new Tile[0], false); page.Children.Clear(); F<StackPanel>("Side").Children.Clear(); Explain.Reset(); if (Link.Up) await Link.Drop(); Link.Trim(); }
    int rest;

    static string Ago(DateTime t) { var d = DateTime.Now - t; return d.TotalMinutes < 2 ? "刚刚" : d.TotalHours < 1 ? (int)d.TotalMinutes + " 分钟前" : d.TotalDays < 1 ? (int)d.TotalHours + " 小时前" : (int)d.TotalDays + " 天前"; }
    static Row FromNode(Node n, string cat, long total)
    {
        string nm, exe, ds = Explain.One(n, out nm, out exe); if (n.Denied) ds = "无访问权限";
        return new Row { Name = nm, Desc = ds, Cat = cat, Brush = B(Hue[cat]), Path = n.Path, Size = n.Size, Files = n.IsFile ? 0 : n.Files, Date = n.Newest, Pct = total > 0 ? (double)n.Size / total : 0, Nodes = new List<Node> { n }, Exe = exe, IsFile = n.IsFile, Glyph = n.IsFile ? "\uE8A5" : "\uE8B7" };
    }
    void Fill(int move = 0, object zoom = null)
    {
        shown = drive; DiskScan sc; List<Item> list; var crumbs = F<WrapPanel>("Crumbs"); crumbs.Children.Clear(); F<Button>("ScanBtn").IsEnabled = scanning == null; F<TextBlock>("When").Text = "";
        if (!scans.TryGetValue(drive, out sc) || !items.TryGetValue(drive, out list)) { rows = new List<Row>(); map.Set(new Tile[0], false); table.ItemsSource = null; crumbs.Children.Add(Pad(T(scanning == drive || loading.Contains(drive) || indexing ? "正在读取 " + drive.TrimEnd('\\') : "未读取", 12.5, Soft))); Picked(); return; }
        F<TextBlock>("When").Text = Fmt.Size(sc.Root.Size) + "　·　" + sc.Root.Files.ToString("N0") + " 个文件　·　" + (scanning == drive ? "正在更新" : Ago(sc.When)); bool grouped = false; long total;
        if (trail.Count == 0) { total = Math.Max(1, list.Sum(i => i.Size)); grouped = only == null; Crumb(drive.TrimEnd('\\'), () => { only = null; Fill(2); }, only == null); if (only != null) { Arrow(); Crumb(only, () => { }, true); } rows = list.Where(i => only == null || i.Cat == only).Select(i => FromItem(i, total)).ToList(); }
        else
        {
            Crumb(drive.TrimEnd('\\'), () => Back(0), false); for (int i = 0; i < trail.Count; i++) { int k = i; Arrow(); Crumb(trail[i].Title, () => Back(k + 1), i == trail.Count - 1); }
            var lv = trail.Last(); var one = lv.Nodes.Count == 1 ? lv.Nodes[0] : null; var kids = one != null ? one.Kids : lv.Nodes; total = Math.Max(1, lv.Nodes.Sum(n => n.Size)); rows = kids.OrderByDescending(k => k.Size).Take(500).Select(k => FromNode(k, lv.Cat, total)).ToList(); long left = total - rows.Sum(r => r.Size);
            if (left > 1 << 20) rows.Add(new Row { Name = "其他文件", Desc = "", Cat = lv.Cat, Brush = B(Hue[lv.Cat]), Size = left, Pct = (double)left / total, Nodes = new List<Node>(), Path = one == null ? "" : one.Path, Glyph = "\uE8A5" });
        }
        map.Set(rows.Select(Tile_), grouped, move, zoom); Sort(); if (move != 0) In(table, 0, 180); if (move == 0 || !Motion) Icons(rows); else { var now = rows; Task.Delay(320).ContinueWith(_ => w.Dispatcher.BeginInvoke((Action)(() => { if (rows == now) Icons(now); }), DispatcherPriority.Background)); }
    }
    string shown;
    static UIElement Pad(FrameworkElement e) { e.Margin = new Thickness(8, 0, 0, 0); e.VerticalAlignment = VerticalAlignment.Center; return e; }
    void Crumb(string t, Action a, bool last) { var b = Btn(t, "Ghost", a); if (last) b.FontWeight = FontWeights.SemiBold; else b.Foreground = B("#8FBCF5"); F<WrapPanel>("Crumbs").Children.Add(b); }
    void Arrow() { F<WrapPanel>("Crumbs").Children.Add(new TextBlock { Text = "\uE76C", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 8, Foreground = B(Soft), VerticalAlignment = VerticalAlignment.Center }); }
    /// 回到第 n 级
    void Back(int n) { if (n >= trail.Count) return; string from = trail[n].Title; trail.RemoveRange(n, trail.Count - n); table.SelectedItem = null; Fill(-1, from); }

    // ---------- 搜索 ----------
    int findRun; string keepSel;
    void Layout_(bool find)
    {
        finding = find; shown = null; F<StackPanel>("Drives").Opacity = find ? 0.5 : 1; F<Border>("MapBox").Visibility = F<GridSplitter>("Split").Visibility = find ? Visibility.Collapsed : Visibility.Visible; F<RowDefinition>("MapRow").Height = find ? new GridLength(0) : new GridLength(1.05, GridUnitType.Star); F<RowDefinition>("GapRow").Height = new GridLength(find ? 0 : 8);
        var c = ((GridView)table.View).Columns; ((GridViewColumnHeader)c[1].Header).Content = find ? "位置" : "说明"; double[] full = { 0, 0, 96, 76, 78, 122, 80, 92 }; foreach (int i in new[] { 2, 3, 5, 6 }) c[i].Width = find ? 0 : full[i]; c[7].Width = find ? 128 : 92; Fit();
    }
    void Fit() { var cs = ((GridView)table.View).Columns; double left = table.ActualWidth - 16 - cs.Where((c, i) => i > 1).Sum(c => c.Width); if (left > 260) { cs[0].Width = Math.Floor(left * (finding ? 0.42 : 0.55)); cs[1].Width = Math.Floor(left * (finding ? 0.58 : 0.45)); } }
    void Leave() { Layout_(false); Fill(2); }
    async void Find_(bool again = false)
    {
        string q = F<TextBox>("Find").Text.Trim(); if (q == "") return; int run = ++findRun; bool first = !finding; if (first) { Layout_(true); table.SelectedItem = null; } var crumbs = F<WrapPanel>("Crumbs");
        if (Link.Up)
        {
            var r = await Link.Search(q, fsort, fdesc, 500); if (run != findRun || !finding || r == null || again && r.Total == rows.Count && r.Items.Select(i => i.Path).SequenceEqual(rows.Select(x => x.Path))) return; keepSel = again && table.SelectedItem is Row ? ((Row)table.SelectedItem).Path : null; rows = r.Items.Select(FromFound).ToList(); crumbs.Children.Clear(); crumbs.Children.Add(Pad(T(r.Total.ToString("N0") + " 项", 12.5, bold: true))); F<TextBlock>("When").Text = (r.Total > rows.Count ? "显示前 " + rows.Count + " 项　·　" : "") + r.Ms.ToString("0") + " 毫秒" + (r.Ready == "" ? "　·　正在建立索引" : "");
        }
        else
        {
            var hits = new List<Node>(); foreach (var s in scans.Values) { var st = new Stack<Node>(s.Root.Kids); while (st.Count > 0) { var n = st.Pop(); if (n.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) hits.Add(n); foreach (var k in n.Kids) st.Push(k); } } rows = hits.OrderByDescending(n => n.Size).Take(500).Select(n => FromFound(new Found { Path = n.Path, Size = n.Size, Date = n.Newest, IsDir = !n.IsFile })).ToList(); crumbs.Children.Clear(); crumbs.Children.Add(Pad(T(hits.Count.ToString("N0") + " 项", 12.5, bold: true))); F<TextBlock>("When").Text = "仅包含大文件和文件夹";
        }
        table.ItemsSource = rows; Heads(fsort, fdesc); if (again) { if (keepSel != null) table.SelectedItem = rows.FirstOrDefault(x => x.Path == keepSel); Icons(rows); return; } if (first) In(table, 6, 180); if (rows.Count > 0) table.ScrollIntoView(rows[0]); Picked(); Icons(rows);
    }
    static Row FromFound(Found f) { int i = f.Path.LastIndexOf('\\'); return new Row { Name = f.Path.Substring(i + 1), Desc = i <= 2 ? f.Path.Substring(0, 3) : f.Path.Substring(0, i), Path = f.Path, Size = f.Size, Date = f.Date, IsFile = !f.IsDir, Nodes = new List<Node>(), Glyph = f.IsDir ? "\uE8B7" : "\uE8A5", Stamp = true, Exe = f.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? f.Path : null }; }

    static string CatOf(List<Item> list, Node n) { for (var p = n; p != null; p = p.Parent) foreach (var i in list) if (i.Nodes.Contains(p) && p.Parent != null) return i.Cat; return "用户文件"; }
    static Tile Tile_(Row r) { return new Tile { Name = r.Name, Group = r.Cat, Detail = r.Desc, Size = r.Size, Color = Hue[r.Cat], Tag = r }; }
    static Row FromItem(Item i, long total)
    {
        string m; return new Row { Name = i.Name, Desc = i.Desc, Cat = i.Cat, Brush = B(Hue[i.Cat]), Status = i.Advice, StatusBrush = B(i.Advice != null && Mark.TryGetValue(i.Advice, out m) ? m : Soft), Path = i.Nodes.Count == 0 ? "" : string.Join("\n", i.Nodes.Take(6).Select(n => n.Path)), Size = i.Size, Files = i.Files, Date = i.Newest, Pct = (double)i.Size / total, Nodes = i.Nodes, Exe = i.Exe, IsFile = i.Nodes.Count == 1 && i.Nodes[0].IsFile, Glyph = i.Cat == "系统" || i.Cat == "受保护内容" ? "\uE770" : i.Cat == "游戏" ? "\uE7FC" : i.Cat == "应用程序" || i.Cat == "应用数据" ? "\uE71D" : i.Cat == "开发与 AI" ? "\uE943" : "\uE8B7" };
    }
    void Sort()
    {
        Func<Row, object> k = r => sort == "Name" ? r.Name : sort == "Desc" ? r.Desc : sort == "Cat" ? r.Cat : sort == "Status" ? r.Status ?? "" : sort == "Files" ? r.Files : sort == "Date" ? r.Date : (object)r.Size; var sel = table.SelectedItem;
        table.ItemsSource = desc ? rows.OrderByDescending(k).ToList() : rows.OrderBy(k).ToList(); Heads(sort, desc); table.SelectedItem = sel; Picked();
    }
    void Heads(string key, bool down) { foreach (var c in ((GridView)table.View).Columns) { var h = (GridViewColumnHeader)c.Header; string t = ((string)h.Content).TrimEnd(' ', '↑', '↓'); h.Content = (string)h.Tag == key && t != "占比" ? t + (down ? " ↓" : " ↑") : t; } }
    void Picked()
    {
        var r = table.SelectedItem as Row; map.Select(r); if (On("NavDisk")) F<TextBlock>("Info").Text = r == null ? (rows.Count > 0 && !finding ? rows.Count + " 项" : "") : r.Path.Split('\n')[0] + (r.Nodes.Count > 1 ? "　等 " + r.Nodes.Count + " 个位置" : ""); SidePanel(r);
    }
    // ---------- 详情面板 ----------
    int sideRun;
    static UIElement Kv(string k, string v) { var a = T(k, 12, Soft); var b = T(v, 12); b.HorizontalAlignment = HorizontalAlignment.Right; var l = Line(a, b); l.Margin = new Thickness(0, 4, 0, 4); return l; }
    static Border Rule() { return new Border { Height = 1, Background = B("#23262D"), Margin = new Thickness(0, 12, 0, 10) }; }
    async void SidePanel(Row r)
    {
        int run = ++sideRun; var s = F<StackPanel>("Side"); s.Children.Clear(); DiskScan sc; List<Item> list;
        if (r == null)
        {
            if (finding || !scans.TryGetValue(drive, out sc) || !items.TryGetValue(drive, out list)) return; DriveInfo d; try { d = new DriveInfo(drive); if (!d.IsReady) return; } catch (IOException) { return; } long used = d.TotalSize - d.TotalFreeSpace; s.Children.Add(T(drive.TrimEnd('\\') + (d.VolumeLabel == "" ? "" : "　" + d.VolumeLabel), 12, Soft)); var big = T(Fmt.Size(used), 26, bold: true); big.Margin = new Thickness(0, 2, 0, 0); s.Children.Add(big); s.Children.Add(T("共 " + Fmt.Size(d.TotalSize) + "　可用 " + Fmt.Size(d.TotalFreeSpace), 12, Soft));
            var gs = list.GroupBy(i => i.Cat).Select(g => new { g.Key, Size = g.Sum(i => i.Size) }).OrderByDescending(g => g.Size).ToList(); double all = Math.Max(1, gs.Sum(g => g.Size)); var bar = new Grid { Height = 6, Margin = new Thickness(0, 14, 0, 12) }; int c = 0; foreach (var g in gs) { bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.004, g.Size / all), GridUnitType.Star) }); var seg = new Border { Background = B(Hue[g.Key]), Margin = new Thickness(0, 0, 1.5, 0), CornerRadius = new CornerRadius(1) }; Grid.SetColumn(seg, c++); bar.Children.Add(seg); } s.Children.Add(bar);
            foreach (var g in gs) { string k = g.Key; var dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(2), Background = B(Hue[k]), Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(dot, Dock.Left); var l = new DockPanel(); l.Children.Add(dot); var z = T(Fmt.Size(g.Size), 12, Soft); DockPanel.SetDock(z, Dock.Right); l.Children.Add(z); l.Children.Add(T(k, 12.5, bold: only == k)); var b = Btn("", "Ghost", () => { if (trail.Count > 0) { trail.Clear(); only = k; } else only = only == k ? null : k; Fill(2); }); b.Content = l; b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Margin = new Thickness(-7, 0, -7, 0); AutomationProperties.SetName(b, "筛选 " + k); if (only == k) b.Background = B("#1B2A44"); s.Children.Add(b); }
            return;
        }
        var ic = new Grid { Width = 32, Height = 32, HorizontalAlignment = HorizontalAlignment.Left }; if (r.Icon != null) { var im = new Image { Source = r.Icon }; RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality); ic.Children.Add(im); } else ic.Children.Add(new TextBlock { Text = r.Glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 26, Foreground = r.Brush ?? B(Soft) });
        s.Children.Add(ic); var nm = T(r.Name, 15, bold: true); nm.Margin = new Thickness(0, 10, 0, 2); s.Children.Add(nm); if (!string.IsNullOrEmpty(r.Desc) && !finding) s.Children.Add(T(r.Desc, 12, Soft)); s.Children.Add(Rule());
        s.Children.Add(Kv("大小", r.SizeText)); if (!string.IsNullOrEmpty(r.Cat)) s.Children.Add(Kv("类型", r.Cat)); if (!finding) s.Children.Add(Kv("占比", r.PctText)); if (!string.IsNullOrEmpty(r.Status)) s.Children.Add(Kv("状态", r.Status)); if (r.Files > 0) s.Children.Add(Kv("文件数", r.FilesText)); if (r.DateText != "") s.Children.Add(Kv("修改日期", r.DateText));
        if (r.Path != "") { s.Children.Add(Rule()); foreach (var p in r.Path.Split('\n').Take(3)) { var t = T(p, 11.5, Soft); t.Margin = new Thickness(0, 0, 0, 6); s.Children.Add(t); } }
        var act = new StackPanel { Margin = new Thickness(0, 10, 0, 0) }; Action<string, string, Action> add = (t, st, a) => { var b = Btn(t, st, a); b.Margin = new Thickness(0, 0, 0, 6); act.Children.Add(b); }; if (r.Path != "") add("打开文件位置", "Primary", () => Reveal(r)); if (r.CanEnter) add("展开", "Btn", () => Enter(r)); if (r.Path != "") add("复制路径", "Btn", () => CopyPath(r)); s.Children.Add(act);
        if (r.Path == "" || r.IsFile && r.Exe == null || r.Cat == "系统" || shot) return; await Task.Delay(180); if (run != sideRun) return; var ps = await Task.Run(() => Core.Using(r.Path.Split('\n').Where(Directory.Exists), r.Exe).Where(Core.CanQuit).ToList()); if (run != sideRun || ps.Count == 0) return; s.Children.Insert(s.Children.IndexOf(act), Rule()); var tt = T("运行中　" + ps.Count + " 个进程", 12, "#6CCB9F"); s.Children.Insert(s.Children.IndexOf(act), tt); add("强制退出", "Danger", async () => { await ForceQuit(ps, r.Name); Picked(); }); In(tt, 4); 
    }
    async Task<bool> ForceQuit(List<Proc> ps, string name)
    {
        var body = new StackPanel(); foreach (var g in ps.GroupBy(p => p.Title).OrderByDescending(g => g.Count()).Take(8)) body.Children.Add(Kv(g.Key, g.Count() + " 个进程")); if (!await Ask("强制退出 " + name, "未保存的内容将丢失", "强制退出", body)) return false; List<string> bad = null; await Work("正在退出 " + name, () => { bad = Core.Quit(ps); return bad.Count == 0 ? "已退出 " + name : "未能退出：" + string.Join("、", bad); }); return bad != null && bad.Count == 0;
    }
    // ---------- 右键菜单 ----------
    ContextMenu Menu_()
    {
        var m = new ContextMenu(); Func<string, string, string, Action<Row>, MenuItem> mi = (t, g, key, a) => { var i = new MenuItem { Header = t, Tag = g, InputGestureText = key }; i.Click += (s, e) => { var r = table.SelectedItem as Row; if (r != null) a(r); }; m.Items.Add(i); return i; };
        var open = mi("打开", "\uE8E5", "", Open_); var rev = mi("打开文件位置", "\uE838", "", Reveal); var ent = mi("展开", "\uE740", "Enter", Enter); m.Items.Add(new Separator()); var cp = mi("复制路径", "\uE8C8", "Ctrl C", CopyPath); var cn = mi("复制名称", "\uE8C8", "", r => { try { Clipboard.SetText(r.Name); Say("已复制"); } catch (COMException) { } }); m.Items.Add(new Separator());
        var kill = mi("强制退出", "\uE711", "", async r => { var ps = await Task.Run(() => Core.Using(r.Path.Split('\n').Where(Directory.Exists), r.Exe).Where(Core.CanQuit).ToList()); if (ps.Count == 0) { Say("没有正在运行的进程"); return; } await ForceQuit(ps, r.Name); Picked(); }); var prop = mi("属性", "\uE946", "", r => Shell(r.Path.Split('\n')[0], "properties"));
        m.Opened += (s, e) => { var r = table.SelectedItem as Row; bool p = r != null && r.Path != ""; open.IsEnabled = rev.IsEnabled = cp.IsEnabled = prop.IsEnabled = p; ent.IsEnabled = r != null && r.CanEnter; kill.IsEnabled = p && r.Cat != "系统" && (!r.IsFile || r.Exe != null); In((UIElement)VisualTreeHelper.GetChild(m, 0), -6, 130); }; return m;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct ShellInfo { public int Size, Mask; public IntPtr Wnd; public string Verb, File, Params, Dir; public int Show; public IntPtr Inst, IdList; public string Class; public IntPtr Key; public int Hot; public IntPtr Icon, Proc; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool ShellExecuteExW(ref ShellInfo i);
    void Shell(string path, string verb) { var i = new ShellInfo { Mask = 0xC, Verb = verb, File = path, Show = 5, Wnd = new WindowInteropHelper(w).Handle }; i.Size = Marshal.SizeOf(i); ShellExecuteExW(ref i); }
    void Open_(Row r) { string p = r.Path.Split('\n')[0]; if (Directory.Exists(p)) { Explorer(p, false); return; } try { Process.Start(new ProcessStartInfo(p) { UseShellExecute = true }); } catch (Exception e) { Say("无法打开：" + e.Message); } }
    void CopyPath(Row r) { if (r == null || r.Path == "") return; try { Clipboard.SetText(r.Path.Replace("\n", "\r\n")); Say("已复制路径"); } catch (COMException) { } }
    void Go(Row r) { if (r == null) return; if (finding) Reveal(r); else Enter(r); }
    void Enter(Row r)
    {
        if (r == null || !r.CanEnter) return; var n = r.Nodes.Distinct().ToList(); while (n.Count == 1 && n[0].Kids.Count > 0 && !n[0].Kids[0].IsFile && n[0].Kids[0].Kids.Count > 0 && n[0].Kids[0].Size > n[0].Size * 0.98) n = new List<Node> { n[0].Kids[0] };
        trail.Add(new Level { Title = r.Name, Cat = r.Cat, Nodes = n }); table.SelectedItem = null; Fill(1, r);
    }
    void Reveal(Row r) { if (r == null || r.Path == "") return; Explorer(r.Path.Split('\n')[0], true); }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct FileIcon { public IntPtr Icon; public int Index; public uint Attr; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Type; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SHGetFileInfoW(string p, uint a, ref FileIcon i, int n, uint f); [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    static readonly Dictionary<string, ImageSource> extIcons = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
    /// 按扩展名取系统图标，不读文件本身
    static ImageSource ExtIcon(string name, bool dir) { string x = dir ? "\\" : Path.GetExtension(name); ImageSource s; if (extIcons.TryGetValue(x, out s)) return s; var i = new FileIcon(); SHGetFileInfoW(dir ? "x" : "x" + x, dir ? 0x10u : 0x80u, ref i, Marshal.SizeOf(i), 0x111 & ~1u); if (i.Icon != IntPtr.Zero) { s = Imaging.CreateBitmapSourceFromHIcon(i.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); s.Freeze(); DestroyIcon(i.Icon); } return extIcons[x] = s; }
    static readonly Dictionary<string, ImageSource> icons = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
    void Icons(List<Row> rs)
    {
        int run = ++iconRun; foreach (var r in rs.Where(r => string.IsNullOrEmpty(r.Exe) && (finding || trail.Count > 0) && r.Path != "" && r.Name != "其他文件")) { try { var s = ExtIcon(r.Name, !r.IsFile); if (s != null) r.Icon = s; } catch (Exception) { } } var todo = rs.Where(r => !string.IsNullOrEmpty(r.Exe)).Take(200).ToList(); foreach (var r in todo) { ImageSource s; if (icons.TryGetValue(r.Exe, out s) && s != null) r.Icon = s; }
        Task.Run(() => { foreach (var r in todo.Where(r => r.Icon == null)) { if (run != iconRun) return; ImageSource s = null; try { using (var ic = System.Drawing.Icon.ExtractAssociatedIcon(r.Exe)) { s = Imaging.CreateBitmapSourceFromHIcon(ic.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); s.Freeze(); } } catch (Exception) { } var row = r; w.Dispatcher.BeginInvoke((Action)(() => { icons[row.Exe] = s; if (s != null) row.Icon = s; })); } });
    }
    async void Scan(string root)
    {
        if (scanning != null) return; scanning = root; IndexText(); if (On("NavDisk") && drive == root && !finding) { if (scans.ContainsKey(root)) F<TextBlock>("When").Text = F<TextBlock>("When").Text.Replace(Ago(scans[root].When), "正在更新"); else Fill(); }
        try
        {
            var s = Link.Up ? await Link.Tree(root) : null; if (s == null) s = await Task.Run(() => Scanner.Run(root, (f, b) => w.Dispatcher.BeginInvoke((Action)(() => { if (scanning == root && drive == root && !finding) F<TextBlock>("When").Text = "正在读取　·　" + Fmt.Size(b) + "　·　" + f.ToString("N0") + " 个文件"; })), CancellationToken.None));
            var its = await Task.Run(() => { Scanner.Save(s); Explain.Reset(); return Explain.Build(s); }); bool had = scans.ContainsKey(root); fresh.Add(root); scanning = null;
            var at = drive == root ? trail.Select(l => l.Title).ToList() : null; scans[root] = s; items[root] = its; if (on_(root)) { if (trail.Count > 0) { trail.Clear(); Fill(); } else { var sel = table.SelectedItem as Row; Fill(had ? 0 : 2); if (sel != null) table.SelectedItem = rows.FirstOrDefault(r => r.Name == sel.Name && r.Cat == sel.Cat); } }
        }
        catch (Exception e) { scanning = null; Say("读取失败：" + e.Message); }
        F<Button>("ScanBtn").IsEnabled = true; IndexText();
    }
    bool on_(string root) { return drive == root && On("NavDisk") && !finding && w.IsVisible; }

    // ---------- 缓存迁移 ----------
    class Job { public Rule R; public long Size; public bool Moved; public List<Proc> Run; public CheckBox Pick; public TextBlock State; public Button Act; }
    List<Job> jobs = new List<Job>(); Button all_; bool stop;
    async void Cache()
    {
        Head("缓存迁移"); if (Core.CacheRoot == "") { page.Children.Add(Card(Line(T("未设置存储位置", 12.5, Soft), Btn("设置", "Primary", () => F<RadioButton>("NavSet").IsChecked = true)))); return; }
        var wait = T("正在统计", 12.5, Soft); page.Children.Add(wait); var rules = await Task.Run(() => Core.Rules().Where(r => Directory.Exists(r.Path)).Select(r => new Job { R = r, Moved = Core.IsLink(r.Path) }).ToList()); Func<bool, Task<List<Job>>> measure = async m => { var js = rules.Where(j => j.Moved == m).ToList(); long[] sz = Link.Up ? await Link.Sizes(js.Select(j => j.R.Path).ToList(), m) : null; return await Task.Run(() => js.AsParallel().AsOrdered().Select((j, i) => { j.Size = sz != null && sz[i] >= 0 ? sz[i] : Core.SizeOf(j.R.Path); j.Run = m ? new List<Proc>() : Core.Using(j.R); return j; }).ToList()); }; var ls = await measure(false); if (!On("NavCache") || !page.Children.Contains(wait)) return; page.Children.Remove(wait); jobs = ls;
        var todo = ls.Where(x => !x.Moved && x.Size >= 20L << 20).OrderByDescending(x => x.Size).ToList(); 
        all_ = Btn("一键迁移", "Primary", () => Batch(todo.Where(x => x.Pick.IsChecked == true).ToList())); all_.Padding = new Thickness(20, 8, 20, 8); all_.FontWeight = FontWeights.SemiBold; var sum = T("", 22, bold: true); var sub = T("", 12, Soft); Action tally = () => { var on = todo.Where(x => x.Pick.IsChecked == true).ToList(); sum.Text = Fmt.Size(on.Sum(x => x.Size)); sub.Text = on.Count + " 项　→　" + Core.CacheRoot; all_.IsEnabled = on.Count > 0; };
        var chg = Btn("更改位置", "Btn", () => F<RadioButton>("NavSet").IsChecked = true); chg.Margin = new Thickness(0, 0, 8, 0); var head = Card(Line(V(sum, sub), chg, all_), 18); page.Children.Add(head);
        Sub("可迁移", Btn("查找缓存", "Btn", Discover)); var a = new StackPanel(); if (todo.Count == 0) a.Children.Add(new Border { Padding = new Thickness(12, 9, 12, 9), Child = T("无可迁移项目", 12.5, Soft) });
        foreach (var x0 in todo)
        {
            var x = x0; x.Pick = new CheckBox { Style = (Style)w.FindResource("Check"), IsChecked = true }; AutomationProperties.SetName(x.Pick, "选择 " + Nice(x.R.Name)); x.Pick.Checked += (s, e) => tally(); x.Pick.Unchecked += (s, e) => tally(); x.State = T(x.Run.Count > 0 ? "运行中" : "", 12, x.Run.Count > 0 ? "#E3B25A" : Soft); x.State.TextWrapping = TextWrapping.NoWrap;
            UIElement kill = null; if (x.Run.Count > 0) { var k = Btn("强制退出", "Danger", async () => { if (await ForceQuit(x.Run, Nice(x.R.Name).Split('·')[0].Trim())) Cache(); }); k.Margin = new Thickness(0, 0, 8, 0); AutomationProperties.SetName(k, "强制退出 " + Nice(x.R.Name)); kill = k; }
            x.Act = Btn("迁移", "Btn", () => Batch(new List<Job> { x })); AutomationProperties.SetName(x.Act, "迁移 " + Nice(x.R.Name)); a.Children.Add(Item_(x, x.Pick, kill, x.Act));
        }
        page.Children.Add(Card(a, 3)); tally(); if (rules.All(j => !j.Moved)) return; var later = T("正在统计", 12, Soft); later.Margin = new Thickness(2, 16, 0, 0); page.Children.Add(later); var done = (await measure(true)).OrderByDescending(x => x.Size).ToList(); if (!On("NavCache") || !page.Children.Contains(later)) return; page.Children.Remove(later); Sub("已迁移　" + Fmt.Size(done.Sum(x => Math.Max(0, x.Size)))); var c = new StackPanel();
        foreach (var x0 in done) { var x = x0; x.State = T("", 12, Soft); var b = Btn("还原", "Btn", async () => { if (!await Ask("还原到 " + Core.SysName + "：" + Nice(x.R.Name), "占用 " + Core.SysName + "空间 " + Fmt.Size(x.Size), "还原")) return; await Retry("正在还原 " + Nice(x.R.Name), Nice(x.R.Name), () => Nice(x.R.Name) + "：" + Core.Restore(x.R)); Cache(); }); AutomationProperties.SetName(b, "还原 " + Nice(x.R.Name)); c.Children.Add(Item_(x, null, null, b)); } page.Children.Add(Card(c, 3));
    }
    static UIElement Item_(Job x, UIElement pick, UIElement kill, UIElement act)
    {
        var p = T(x.R.Path, 11.5, Soft); p.TextWrapping = TextWrapping.NoWrap; p.TextTrimming = TextTrimming.CharacterEllipsis; var s = T(Fmt.Size(x.Size)); s.VerticalAlignment = VerticalAlignment.Center; s.Width = 74; s.TextAlignment = TextAlignment.Right; s.Margin = new Thickness(12, 0, 16, 0); x.State.VerticalAlignment = VerticalAlignment.Center; var right = new List<UIElement> { x.State, s }; if (kill != null) right.Add(kill); right.Add(act);
        var l = Line(V(T(Nice(x.R.Name)), p), right.ToArray()); if (pick != null) { DockPanel.SetDock(pick, Dock.Left); l.Children.Insert(0, pick); } return new Border { Padding = new Thickness(12, 7, 10, 7), Child = l };
    }
    /// 被占用时提供退出并重试
    async Task Retry(string text, string name, Func<string> job)
    { for (int i = 0; i < 3; i++) { LockedException who = null; await Work(text, () => { try { return job(); } catch (LockedException e) { who = e; return "未完成：" + e.Message; } }); if (who == null || !who.Who.Any(Core.CanQuit) || !await ForceQuit(who.Who, string.Join("、", who.Who.Select(p => p.Title).Distinct().Take(2)))) return; } }
    async void Batch(List<Job> todo)
    {
        if (busy || todo.Count == 0) return; var run = todo.Where(x => x.Run.Count > 0).ToList(); var body = new StackPanel(); var picks = new Dictionary<Job, CheckBox>(); if (run.Count > 0) { var t = T("强制退出并迁移", 12, Soft); t.Margin = new Thickness(0, 0, 0, 6); body.Children.Add(t); foreach (var x in run) { var c = new CheckBox { Style = (Style)w.FindResource("Check"), Content = Nice(x.R.Name) + "　" + Fmt.Size(x.Size), Margin = new Thickness(0, 5, 0, 5) }; AutomationProperties.SetName(c, "强制退出并迁移 " + Nice(x.R.Name)); picks[x] = c; body.Children.Add(c); } var n = T("未勾选的运行中应用将跳过；强制退出会丢失未保存的内容", 12, "#E3B25A"); n.Margin = new Thickness(0, 8, 0, 0); body.Children.Add(n); }
        if (!await Ask("迁移 " + todo.Count + " 项　" + Fmt.Size(todo.Sum(x => x.Size)), "目标：" + Core.CacheRoot, "开始迁移", body)) return; todo = todo.Where(x => !picks.ContainsKey(x) || picks[x].IsChecked == true).ToList(); if (todo.Count == 0) { Say("没有可迁移的项目"); return; }
        busy = true; stop = false; IndexText(); foreach (var j in jobs) if (j.Act != null) j.Act.IsEnabled = false; var title = T("", 14, bold: true); var sub = T("", 12, Soft); var track = new Grid { Height = 5, Margin = new Thickness(0, 12, 0, 0) }; track.Children.Add(new Border { Background = B("#262A31"), CornerRadius = new CornerRadius(2.5) }); var fill = new Border { Background = B("#3987E5"), CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 }; track.Children.Add(fill);
        Button halt = null; halt = Btn("停止", "Btn", () => { stop = true; halt.IsEnabled = false; halt.Content = "完成当前项后停止"; }); var card = Card(V(Line(V(title, sub), halt), track), 18); page.Children.RemoveAt(1); page.Children.Insert(1, card); In(card, 6); long all = Math.Max(1, todo.Sum(x => x.Size)), gone = 0, saved = 0; int ok = 0; var bad = new List<string>();
        for (int i = 0; i < todo.Count && !stop; i++)
        {
            var x = todo[i]; string nm = Nice(x.R.Name); title.Text = "正在迁移　" + nm; sub.Text = (i + 1) + " / " + todo.Count + "　·　" + Fmt.Size(gone) + " / " + Fmt.Size(all); if (x.State != null) { x.State.Text = "迁移中"; x.State.Foreground = B("#8FBCF5"); }
            string err = await Task.Run(() => { try { if (picks.ContainsKey(x)) { var k = Core.Quit(Core.Using(x.R)); if (k.Count > 0) return "未能退出 " + string.Join("、", k); } Core.Move(x.R); return null; } catch (Exception e) { return e.Message; } });
            gone += x.Size; if (err == null) { ok++; saved += x.Size; } else bad.Add(nm + "：" + err); if (x.State != null) { x.State.Text = err == null ? "已迁移" : "未完成"; x.State.ToolTip = err; x.State.Foreground = B(err == null ? "#6CCB9F" : "#F0908F"); } double to = track.ActualWidth * gone / all; if (Motion) fill.BeginAnimation(FrameworkElement.WidthProperty, To(to, 350)); else fill.Width = to;
        }
        busy = false; IndexText(); bool stay = On("NavCache"); if (stay) Cache(); if (bad.Count > 0) { var l = new StackPanel(); foreach (var b in bad) { var t = T(b, 12, Soft); t.Margin = new Thickness(0, 3, 0, 3); l.Children.Add(t); } await Ask("已迁移 " + ok + " 项　" + Fmt.Size(saved), bad.Count + " 项未完成，原数据未改动", "关闭", l, false); } else Say("已迁移 " + ok + " 项，" + Core.SysName + "释放 " + Fmt.Size(saved));
    }
    static string Nice(string n) { int i = n.IndexOf('-'); return i < 0 ? n : n.Substring(0, i) + " · " + n.Substring(i + 1); }
    UIElement Entry(string name, string sub, long size, string act, string style, bool on, Action click)
    {
        var s = T(Fmt.Size(size), 13); s.VerticalAlignment = VerticalAlignment.Center; s.Margin = new Thickness(16, 0, 18, 0); var b = Btn(act, style, click); b.IsEnabled = on; AutomationProperties.SetName(b, act + " " + Nice(name)); var p = T(sub, 12, Soft); p.TextWrapping = TextWrapping.NoWrap; p.TextTrimming = TextTrimming.CharacterEllipsis; return new Border { Padding = new Thickness(12, 8, 12, 8), Child = Line(V(T(Nice(name)), p), s, b) };
    }
    async void Discover()
    {
        List<KeyValuePair<string, long>> f = null; await Work("正在查找缓存目录", () => { f = Core.Discover(); return f.Count == 0 ? "未发现其他缓存目录" : "发现 " + f.Count + " 个缓存目录"; }); if (f == null || f.Count == 0) return;
        if (!await Ask("发现 " + f.Count + " 个缓存目录", string.Join("\n", f.Take(10).Select(k => Fmt.Size(k.Value) + "　" + Short(k.Key))) + (f.Count > 10 ? "\n…" : ""), "加入列表")) return; foreach (var k in f) Core.AddRule(Path.GetFileName(Path.GetDirectoryName(k.Key)) + "-" + Path.GetFileName(k.Key), k.Key); Cache();
    }
    static string Short(string p) { int i = p.IndexOf("AppData\\", StringComparison.OrdinalIgnoreCase); return i < 0 ? p : p.Substring(i + 8); }

    // ---------- 系统盘防护 ----------
    async void Guard()
    {
        Head("写入防护"); bool ready = Core.CacheRoot != ""; var pend = Core.Pending().Where(r => !Core.IsLink(r.Path)).ToList(); string[] names = { "已关闭", "仅新应用", "新应用与大量写入" }; page.Children.Add(Card(Line(V(T(Core.SysName + "写入提醒", 14, bold: true), T(names[Math.Max(0, Math.Min(2, Core.Alert))] + (Core.Alert > 0 ? "　·　" + (Link.Up ? "实时监控" : "定时检查") : ""), 12, Soft)), Btn("设置", "Btn", () => F<RadioButton>("NavSet").IsChecked = true))));
        if (pend.Count > 0) { Sub("新增内容"); var s = new StackPanel(); page.Children.Add(Card(s, 3)); var szs = await Task.Run(() => pend.Select(r => new { r, z = Core.SizeOf(r.Path), n = Explain.Label(r.Path), run = Core.Using(r) }).ToList()); if (!On("NavGuard") || !page.IsAncestorOf(s)) return; foreach (var x0 in szs) { var x = x0; var r = x.r; var j = new Job { R = new Rule { Name = x.n, Path = r.Path }, Size = x.z, State = T(x.run.Count > 0 ? "运行中" : "", 12, "#E3B25A") }; var ig = Btn("忽略", "Btn", () => { Core.Ignore(r.Path, true); Guard(); }); ig.Margin = new Thickness(0, 0, 8, 0); AutomationProperties.SetName(ig, "忽略 " + x.n); var mv = Btn("迁移", "Btn", async () => { if (!await Ask("迁移 " + x.n, "目标：" + (r.App ? Core.InstallRoot + "\n需要管理员权限" : Core.CacheRoot), "迁移")) return; await Retry("正在迁移 " + x.n, x.n, () => r.App ? Elevated("appmove", r.Path) : Core.Move(r)); Guard(); }); mv.IsEnabled = ready; AutomationProperties.SetName(mv, "迁移 " + x.n); s.Children.Add(Item_(j, null, ig, mv)); } }
        var red = Core.Redirects(); int on = red.Count(r => Core.IsLink(r.Path)); var chips = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) }; foreach (var r in red) { bool k = Core.IsLink(r.Path); chips.Children.Add(new Border { BorderBrush = B(k ? "#2F6B53" : "#363A43"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 6), ToolTip = r.Path + (k ? "" : "\n未启用"), Child = T(r.Name, 12, k ? "#8FD9B8" : Soft) }); }
        var go = Btn(on == 0 ? "启用" : "检查", on == 0 ? "Primary" : "Btn", async () => { if (!await Ask("路径重定向", "现有数据将迁移到 " + Core.CacheRoot + "，原位置保留链接。", "继续")) return; await Work("正在处理", () => { int bad = 0; string last = ""; foreach (var r in Core.Redirects()) try { Core.Redirect(r); } catch (Exception e) { bad++; last = r.Name + "：" + e.Message; } return bad == 0 ? "全部启用" : bad + " 处未启用，例如 " + last; }); Guard(); }); go.IsEnabled = ready;
        page.Children.Add(Card(V(Line(V(T("路径重定向", 14, bold: true), T("已启用 " + on + " / " + red.Count, 12, Soft)), go), chips)));
        var env = Btn("应用", "Btn", async () => { if (await Ask("临时目录与工具缓存", "TEMP · pip · NuGet · Hugging Face · Torch · Yarn\n目标：" + Core.CacheRoot, "应用")) await Work("正在设置", () => { Core.ApplyEnv(); return "已设置，重启后生效"; }); }); env.IsEnabled = ready; page.Children.Add(Card(Line(V(T("临时目录与工具缓存", 14, bold: true), T(ready ? Core.CacheRoot : "未设置存储位置", 12, Soft)), env)));
        string log = Path.Combine(Core.Dir, "monitor-log.txt"); if (File.Exists(log)) { var l = File.ReadAllLines(log).Reverse().Take(8).ToList(); Sub("提醒记录"); var s = new StackPanel(); foreach (var x in l) { var t = T(x, 12, Soft); t.Margin = new Thickness(12, 5, 12, 5); s.Children.Add(t); } page.Children.Add(Card(s, 4)); }
    }
    static string Elevated(string cmd, string path)
    {
        string o = Path.Combine(Core.Dir, "elevated-result.txt"); File.Delete(o); try { using (var p = Process.Start(new ProcessStartInfo(Core.Exe, cmd + " \"" + path + "\" \"" + o + "\" --data \"" + Core.Dir + "\"") { UseShellExecute = true, Verb = "runas" })) p.WaitForExit(); } catch (Win32Exception) { return "未获得管理员权限"; } return File.Exists(o) ? File.ReadAllText(o) : "无返回结果";
    }

    // ---------- 应用安装 ----------
    void InstallPage()
    {
        Head("应用安装");
        string status = !Core.Diverting ? "已关闭" : !Link.Up ? "需要管理员权限" : Link.DivertActive ? "已开启" : "已暂停，请检查目标磁盘";
        page.Children.Add(Card(Line(V(T("安装目录", 12, Soft), T(Core.InstallRoot == "" ? "未设置" : Core.InstallRoot, 14, bold: true), T("自动安装到其他磁盘　" + status, 12, Core.Diverting && Link.Up && Link.DivertActive ? "#6CCB9F" : Soft)), Btn("更改", "Btn", () => F<RadioButton>("NavSet").IsChecked = true))));
        var apps = Core.Moved().Where(k => Core.IsAppPath(k.Key) && Core.IsLink(k.Key)).OrderBy(k => k.Key).ToList();
        if (apps.Count > 0)
        {
            Sub("已换盘的应用");
            var list = new StackPanel();
            foreach (var entry in apps)
            {
                string src = entry.Key, dst = entry.Value, name = Path.GetFileName(src);
                var button = Btn("还原", "Btn", async () =>
                {
                    if (busy || !await Ask("还原 " + name, "请先关闭应用。文件将移回原位置。\n" + src, "还原")) return;
                    await Work("正在还原 " + name, () => Elevated("apprestore", src));
                    if (On("NavInstall")) InstallPage();
                });
                AutomationProperties.SetName(button, "还原 " + name);
                list.Children.Add(new Border { Padding = new Thickness(12, 8, 12, 8), Child = Line(V(T(name), T(dst, 11.5, Soft)), button), ToolTip = src });
            }
            page.Children.Add(Card(list, 3));
        }
        var a = T("拖放安装包", 16, bold: true); a.HorizontalAlignment = HorizontalAlignment.Center; var b = T("EXE · MSI", 12, Soft); b.HorizontalAlignment = HorizontalAlignment.Center; b.Margin = new Thickness(0, 4, 0, 16); var c = Btn("选择文件", "Primary", () => { var d = new Microsoft.Win32.OpenFileDialog { Filter = "安装包|*.exe;*.msi" }; if (d.ShowDialog(w) == true) Install(d.FileName); }); c.HorizontalAlignment = HorizontalAlignment.Center; page.Children.Add(Card(V(a, b, c), 48));
    }
    async void Install(string f)
    {
        if (Core.InstallRoot == "") { Say("未设置安装目录"); return; } string[] p; try { p = Core.InstallerPlan(f); } catch (Exception e) { Say("无法打开：" + e.Message); return; }
        if (!await Ask("安装 " + Path.GetFileName(f), p[0] == null ? "无法预设安装目录，需手动选择：\n" + Core.InstallRoot : "安装目录：\n" + Core.InstallRoot, "开始安装")) return; try { Core.Launched.Add(f); Process.Start(new ProcessStartInfo(p[1], p[2]) { UseShellExecute = true }); } catch (Exception e) { Say("启动失败：" + e.Message); }
    }

    // ---------- 安装自动换盘 ----------
    readonly Dictionary<string, long> lateSize = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase); readonly Dictionary<string, int> lateFail = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    readonly SemaphoreSlim divertLock = new SemaphoreSlim(1, 1);
    async Task SyncDivert()
    {
        await divertLock.WaitAsync();
        try
        {
            if (!Link.Up) return;
            bool before = Link.DivertActive, changed = false;
            foreach (var k in await Link.Diverted(Core.Diverting))
            {
                if (k.Value == "") { if (Core.Diverting) Core.Later(k.Key, true); continue; }
                Core.AddMoved(k.Key, k.Value); changed = true;
                Balloon("安装位置已更改：" + Path.GetFileName(k.Key), k.Value, () => Explorer(k.Value, false));
            }
            if ((changed || before != Link.DivertActive) && On("NavInstall") && w.IsVisible) InstallPage();
        }
        finally { divertLock.Release(); }
    }
    void ForgetInstall(string path)
    {
        Core.Later(path, false); lateSize.Remove(path); lateFail.Remove(path);
    }
    async Task DivertTick()
    {
        if (!Link.Up) return;
        await SyncDivert();
        if (!Core.Diverting || !Link.DivertActive || tick % 5 != 0) return;
        await Task.Run(() => Core.Sweep());
        foreach (var p in Core.Later())
        {
            if (!Core.Diverting || !Link.Up || busy) break;
            if (!Core.IsAppPath(p) || Core.Kept(Path.GetFileName(p)) || !Directory.Exists(p) || Core.IsLink(p))
            { ForgetInstall(p); continue; }
            long z = await Task.Run(() => Core.SizeOf(p)), was;
            if (z <= 0 || !lateSize.TryGetValue(p, out was) || was != z) { lateSize[p] = z; continue; }
            if (!Core.Diverting || !Link.DivertActive || busy) break;
            busy = true; string m;
            try { m = await Link.AppMove(p); } finally { busy = false; }
            if (m.StartsWith("1")) continue;
            int n; lateFail.TryGetValue(p, out n);
            if (m.StartsWith("2") && !m.Contains("驱动") && !m.Contains("内部含链接") && (lateFail[p] = n + 1) < 5) continue;
            ForgetInstall(p);
            if (m.StartsWith("0"))
            {
                if (Core.IsLink(p)) Balloon("安装位置已更改：" + Path.GetFileName(p), Core.InstallRoot, () => Explorer(p, false));
                if (On("NavInstall") && w.IsVisible) InstallPage();
            }
            else Balloon("未能更改安装位置：" + Path.GetFileName(p), m.Substring(2), () => Open("NavGuard"));
        }
    }
    async void SetDivert(bool on)
    {
        if (on && !Core.TargetOk(Core.InstallRoot)) { Say("请选择其他固定磁盘上的普通文件夹，剩余空间需超过 10 GB"); Settings(); return; }
        if (on && !Link.Up && !await Link.Start()) { Say("需要管理员权限"); Settings(); return; }
        Core.Diverting = on;
        await SyncDivert();
        if (on != Core.Diverting) return;
        if (on && (!Link.Up || !Link.DivertActive))
        {
            Core.Diverting = false; Core.SaveSettings(); Say("无法启用，请检查安装目录和管理员权限"); Settings(); return;
        }
        Core.SaveSettings();
        if (!on) foreach (var p in Core.Later()) ForgetInstall(p);
        Say(on ? "已开启，新应用将安装到 " + Core.InstallRoot : "已关闭");
    }
    // ---------- 垃圾清理 ----------
    int junkRun; string junkLast = "";
    async void JunkPage()
    {
        int run = ++junkRun; Head("垃圾清理"); var sum = T("正在扫描", 26, bold: true); var sub = T(junkLast, 12, Soft); sub.Margin = new Thickness(0, 2, 0, 0); var picks = new Dictionary<JunkItem, CheckBox>(); Button go = null; go = Btn("一键清理", "Primary", () => CleanJunk(picks.Where(x => x.Value.IsChecked == true).Select(x => x.Key).ToList())); go.IsEnabled = false; go.Padding = new Thickness(20, 8, 20, 8); var again = Btn("重新扫描", "Btn", JunkPage); again.Margin = new Thickness(0, 0, 8, 0); again.IsEnabled = false; page.Children.Add(Card(Line(V(sum, sub), again, go), 18));
        List<JunkItem> all; try { var mine = Task.Run(() => Junk.Scan()); if (!Link.Up && !Link.Refused) for (int i = 0; i < 40 && !Link.Up && !Link.Refused; i++) await Task.Delay(100); all = Link.Up ? await Link.JunkAdmin() : new List<JunkItem>(); all.AddRange(await mine); } catch (Exception e) { if (run == junkRun) { sum.Text = "扫描未完成"; sub.Text = e.InnerException == null ? e.Message : e.InnerException.Message; again.IsEnabled = true; } return; }
        if (run != junkRun || !On("NavJunk") || !page.IsAncestorOf(sum)) return; again.IsEnabled = true; all = all.Where(i => i.Size >= 1 << 20).OrderByDescending(i => i.Size).ToList();
        Action tally = () => { var on = picks.Where(x => x.Value.IsChecked == true).Select(x => x.Key).ToList(); sum.Text = Fmt.Size(on.Sum(i => i.Size)); sub.Text = "已选 " + on.Count + " 项　·　共发现 " + Fmt.Size(all.Sum(i => i.Size)) + junkLast; go.IsEnabled = on.Count > 0; };
        foreach (var g in all.GroupBy(i => i.Id.StartsWith("web:")).OrderBy(g => g.Key))
        {
            Sub(g.Key ? "应用缓存" : "系统与临时文件"); var s = new StackPanel(); page.Children.Add(Card(s, 3));
            foreach (var i0 in g)
            {
                var i = i0; string name = Nice(i.Name); var c = new CheckBox { Style = (Style)w.FindResource("Check"), IsChecked = i.On, IsEnabled = !i.Busy }; AutomationProperties.SetName(c, "选择 " + name); c.Checked += (x, e) => tally(); c.Unchecked += (x, e) => tally(); if (!i.Busy) picks[i] = c;
                var p = T(i.Id == "bin" ? "全部磁盘" : i.Path, 11.5, Soft); p.TextWrapping = TextWrapping.NoWrap; p.TextTrimming = TextTrimming.CharacterEllipsis; var st = T(i.Busy ? "使用中" : i.Id == "temp" || i.Id == "systemp" || i.Id == "update" ? "7 天以上未使用" : "", 12, i.Busy ? "#E3B25A" : Soft); st.VerticalAlignment = VerticalAlignment.Center; var n = T(i.Count.ToString("N0") + " 个文件", 12, Soft); n.Width = 104; n.TextAlignment = TextAlignment.Right; n.VerticalAlignment = VerticalAlignment.Center; var z = T(Fmt.Size(i.Size), 12.5, bold: true); z.Width = 74; z.TextAlignment = TextAlignment.Right; z.VerticalAlignment = VerticalAlignment.Center; z.Margin = new Thickness(8, 0, 16, 0);
                var o = Btn("打开位置", "Btn", () => { if (i.Id == "bin") Process.Start("explorer.exe", "shell:RecycleBinFolder"); else Explorer(i.Path, false); }); if (i.Id.Contains("\n")) o.Visibility = Visibility.Hidden; AutomationProperties.SetName(o, "打开位置 " + name); var l = Line(V(T(name), p), st, n, z, o); DockPanel.SetDock(c, Dock.Left); l.Children.Insert(0, c); s.Children.Add(new Border { Padding = new Thickness(12, 7, 10, 7), Child = l });
            }
        }
        tally(); if (all.Count == 0) sum.Text = "未发现垃圾文件";
    }
    async void CleanJunk(List<JunkItem> l)
    {
        if (l.Count == 0 || busy) return; var body = new StackPanel(); foreach (var i in l.OrderByDescending(i => i.Size).Take(9)) body.Children.Add(Kv(Nice(i.Name), Fmt.Size(i.Size))); if (l.Count > 9) body.Children.Add(Kv("其他 " + (l.Count - 9) + " 项", Fmt.Size(l.OrderByDescending(i => i.Size).Skip(9).Sum(i => i.Size))));
        if (!await Ask("清理 " + Fmt.Size(l.Sum(i => i.Size)), "永久删除，无法恢复", "清理", body)) return;
        await Work("正在清理", () => { var r = Junk.Clean(l.Where(i => !i.Admin).Select(i => i.Id)); string bad = ""; if (l.Any(i => i.Admin)) { string m = Elevated("junk", string.Join(",", l.Where(i => i.Admin).Select(i => i.Id))); var x = Junk.Result.Parse(m); if (x != null) r.Add(x); else bad = "　·　系统文件：" + m; } string t = "已清理 " + Fmt.Size(r.Size) + (r.Skipped > 0 ? "　·　跳过 " + r.Skipped.ToString("N0") + " 项使用中的内容" : "") + bad; junkLast = "　·　" + t; return t; });
        if (On("NavJunk")) JunkPage();
    }
    // ---------- 内存 ----------
    bool cleaning; string memLast = ""; int memRun; Action memTick;
    async void Memory()
    {
        int run = ++memRun; Head("内存优化"); long total = Mem.Total; var big = T("", 26, bold: true); var sub = T("", 12, Soft); sub.Margin = new Thickness(0, 2, 0, 0); var go = Btn(cleaning ? "正在优化" : "一键优化", "Primary", CleanMemory); go.IsEnabled = !cleaning;
        var scale = new ScaleTransform(0, 1); var fill = new Border { Background = B("#3987E5"), CornerRadius = new CornerRadius(3), RenderTransform = scale }; var bar = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = B("#23262D"), ClipToBounds = true, Margin = new Thickness(0, 14, 0, 0), Child = fill }; page.Children.Add(Card(V(Line(V(big, sub), go), bar), 18));
        memTick = () =>
        {
            long free = Mem.Free; double f = 1 - (double)free / total; big.Text = f.ToString("0%"); sub.Text = "已用 " + Fmt.Size(total - free) + " / " + Fmt.Size(total) + "　·　可用 " + Fmt.Size(free) + memLast; go.Content = cleaning ? "正在优化" : "一键优化"; go.IsEnabled = !cleaning; fill.Background = B(f >= 0.9 ? "#D95926" : "#3987E5");
            if (Motion) scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(f, TimeSpan.FromMilliseconds(420)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }); else scale.ScaleX = f;
        };
        memTick(); Sub("应用占用"); var s = new StackPanel(); page.Children.Add(Card(s, 3)); var apps = await Task.Run(() => Mem.Apps().Take(20).ToList()); if (run != memRun || !On("NavMem")) return; var live = new Dictionary<Mem.App, TextBlock>();
        foreach (var a0 in apps)
        {
            var a = a0; var im = new Image { Width = 18, Height = 18, Margin = new Thickness(0, 0, 10, 0) }; ImageSource ic = null; if (a.Exe != null && (!icons.TryGetValue(a.Exe, out ic) || ic == null)) try { using (var x = System.Drawing.Icon.ExtractAssociatedIcon(a.Exe)) { ic = Imaging.CreateBitmapSourceFromHIcon(x.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); ic.Freeze(); icons[a.Exe] = ic; } } catch (Exception) { } im.Source = ic;
            var size = T(Fmt.Size(a.Bytes), 12.5, bold: true); size.Width = 76; size.TextAlignment = TextAlignment.Right; size.VerticalAlignment = VerticalAlignment.Center; size.Margin = new Thickness(0, 0, 14, 0); live[a] = size; var n = T(a.Procs.Count + " 个进程", 12, Soft); n.Width = 80; n.VerticalAlignment = VerticalAlignment.Center;
            var k = Btn("强制退出", "Danger", async () => { if (await ForceQuit(a.Procs, a.Name) && On("NavMem")) Memory(); }); AutomationProperties.SetName(k, "强制退出 " + a.Name); var name = T(a.Name); name.VerticalAlignment = VerticalAlignment.Center; name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis; var l = Line(name, n, size, k); DockPanel.SetDock(im, Dock.Left); l.Children.Insert(0, im); s.Children.Add(new Border { Padding = new Thickness(12, 7, 12, 7), Child = l });
        }
        while (!shot) { await Task.Delay(2000); if (run != memRun || !On("NavMem") || !w.IsVisible) return; memTick(); var m = await Task.Run(() => Mem.Private()); if (run != memRun) return; long z; foreach (var x in live) x.Value.Text = Fmt.Size(x.Key.Procs.Sum(p => m.TryGetValue(p.Pid, out z) ? z : 0)); }
    }
    async void CleanMemory()
    {
        if (cleaning || shot) return; cleaning = true; int front = Mem.Front; if (On("NavMem") && memTick != null) memTick(); long before = Mem.Free; string done;
        try { await Link.Clean(front); await Task.Delay(1500); long got = Mem.Free - before; done = got >= 1 << 20 ? "已释放 " + Fmt.Size(got) : "没有可释放的内存"; } catch (Exception e) { done = "优化失败：" + e.Message; }
        cleaning = false; memLast = "　·　" + done; if (w.IsVisible) { Say(done); if (On("NavMem")) Memory(); } else Balloon(done, "可用 " + Fmt.Size(Mem.Free), () => Open("NavMem"));
    }
    // ---------- 设置 ----------
    StackPanel DriveList(Action<string> pick)
    {
        var s = new StackPanel(); string cur = Core.CacheRoot == "" ? null : Path.GetPathRoot(Core.CacheRoot); var ts = Core.Targets(); foreach (var d in ts) { string root = d.Name; var r = new RadioButton { Style = (Style)w.FindResource("Pick"), GroupName = "target", IsChecked = cur == null ? d == ts[0] : root.Equals(cur, StringComparison.OrdinalIgnoreCase), Content = Line(T(root.TrimEnd('\\') + (d.VolumeLabel == "" ? "" : "　" + d.VolumeLabel), 12.5, bold: true), T("可用 " + Fmt.Size(d.AvailableFreeSpace), 12, Soft)) }; AutomationProperties.SetName(r, "存储到 " + root.TrimEnd('\\')); r.Checked += (x, e) => pick(root); s.Children.Add(r); }
        if (ts.Count == 0) s.Children.Add(T("未检测到可用的内置数据盘，迁移与防护功能不可用", 13, Soft)); else if (cur == null) pick(ts[0].Name); return s;
    }
    CheckBox Sw(string name, bool on, Action<bool> set) { var c = new CheckBox { Style = (Style)w.FindResource("Switch"), IsChecked = on }; AutomationProperties.SetName(c, name); c.Checked += (s, e) => set(true); c.Unchecked += (s, e) => set(false); return c; }
    UIElement Opt(string name, UIElement right) { var t = T(name); t.VerticalAlignment = VerticalAlignment.Center; return new Border { Padding = new Thickness(12, 9, 12, 9), Child = Line(t, right) }; }
    UIElement Seg(string group, string[] names, int cur, Action<int> set) { var p = new StackPanel { Orientation = Orientation.Horizontal }; for (int i = 0; i < names.Length; i++) { int k = i; var b = new RadioButton { Style = (Style)w.FindResource("Seg"), GroupName = group, Content = T(names[i], 12), IsChecked = i == cur }; AutomationProperties.SetName(b, names[i]); b.Checked += (s, e) => set(k); p.Children.Add(b); } return p; }
    async Task Setup()
    {
        string root = null; bool auto = false; var l = T("存储位置", 12, Soft); l.Margin = new Thickness(0, 0, 0, 6); var a = Line(T("开机启动"), Sw("开机启动", false, v => auto = v)); a.Margin = new Thickness(0, 10, 0, 4); var c = Line(T(Core.SysName + "写入提醒"), Sw("写入提醒", true, v => Core.Alert = v ? 2 : 0)); c.Margin = new Thickness(0, 6, 0, 4);
        await Ask("初始设置", "", "开始使用", V(l, DriveList(r => root = r), c, a), false); if (root != null) Core.UseDrive(root); Core.SaveSettings(); if (auto) Core.AutoStart = true;
    }
    void Settings()
    {
        Head("设置"); string pick = null; Button save = null; save = Btn("应用", "Primary", () => { if (pick == null) return; Core.UseDrive(pick); Core.SaveSettings(); Explain.Reset(); Say("已保存"); Settings(); }); save.IsEnabled = false;
        Sub("存储位置", save); if (Core.CacheRoot != "") page.Children.Add(Card(V(Folder("缓存目录", Core.CacheRoot, p => Core.CacheRoot = p), Folder("安装目录", Core.InstallRoot, p => Core.InstallRoot = p)), 3)); page.Children.Add(DriveList(r => { pick = r; save.IsEnabled = true; }));
        Sub(Core.SysName + "写入提醒"); int[] mb = { 200, 1024, 5120, 10240 }; page.Children.Add(Card(V(Opt("提醒范围", Seg("alert", new[] { "关闭", "仅新应用", "新应用与大量写入" }, Core.Alert, v => { Core.Alert = v; Core.SaveSettings(); })), Opt("写入量阈值", Seg("limit", new[] { "200 MB", "1 GB", "5 GB", "10 GB" }, Array.IndexOf(mb, Core.LimitMb), v => { Core.LimitMb = mb[v]; Core.SaveSettings(); })), Opt("全屏时静默", Sw("全屏时静默", Core.Quiet, v => { Core.Quiet = v; Core.SaveSettings(); }))), 3));
        var ig = Core.Ignored(); if (ig.Count > 0) { Sub("已忽略"); var s = new StackPanel(); foreach (var p0 in ig) { var p = p0; s.Children.Add(Opt(p, Btn("移除", "Btn", () => { Core.Ignore(p, false); Settings(); }))); } page.Children.Add(Card(s, 3)); }
        Sub("应用安装"); var hint = T("仅处理系统盘 Program Files 下的新目录，需要管理员权限。关闭后已换盘的应用保留原状。", 11.5, Soft);
        hint.Margin = new Thickness(12, 0, 12, 9);
        page.Children.Add(Card(V(Opt("自动安装到其他磁盘", Sw("自动安装到其他磁盘", Core.Diverting, SetDivert)), hint), 3));
        Sub("常规"); page.Children.Add(Card(V(Opt("开机启动", Sw("开机启动", Core.AutoStart, v => Core.AutoStart = v)), Opt("关闭窗口后保留在托盘", Sw("关闭窗口后保留在托盘", Core.KeepTray, v => { Core.KeepTray = v; Core.SaveSettings(); }))), 3));
        Sub("更新"); page.Children.Add(Card(V(UpdateRow(), Opt("自动检查更新", Sw("自动检查更新", Core.AutoUpdate, v => { Core.AutoUpdate = v; Core.SaveSettings(); }))), 3));
        Sub("数据"); page.Children.Add(Card(Opt(Core.Dir, Btn("打开数据目录", "Btn", () => Explorer(Core.Dir, false))), 3));
    }
    // ---------- 更新 ----------
    string upText = ""; bool upBusy; Border upRow;
    UIElement UpdateRow()
    {
        string s = upText != "" ? upText : Update.Latest != null ? "可更新到 " + Update.Latest + (Update.Size > 0 ? "　·　" + (Update.Partial ? "增量 " : "完整 ") + Fmt.Size(Update.Size) : "") : Update.Checked != DateTime.MinValue ? "已是最新版本" : ""; var right = new StackPanel { Orientation = Orientation.Horizontal };
        if (Update.Latest != null) { var n = Btn("更新内容", "Btn", () => { try { Process.Start(new ProcessStartInfo(Update.Page) { UseShellExecute = true }); } catch (Exception e) { Say(e.Message); } }); n.Margin = new Thickness(0, 0, 8, 0); right.Children.Add(n); }
        var b = Update.Latest != null ? Btn("更新并重启", "Primary", Upgrade) : Btn("检查更新", "Btn", () => CheckUpdate(true)); b.IsEnabled = !upBusy; right.Children.Add(b); return upRow = new Border { Padding = new Thickness(12, 9, 12, 9), Child = Line(V(T("Voluma " + Update.Now, 14, bold: true), T(s, 12, Update.Latest != null ? "#8FBCF5" : Soft)), right) };
    }
    void UpRefresh() { if (upRow == null || !On("NavSet")) return; var p = upRow.Parent as Panel; if (p == null) return; int i = p.Children.IndexOf(upRow); p.Children.RemoveAt(i); p.Children.Insert(i, UpdateRow()); }
    async void CheckUpdate(bool asked)
    {
        if (upBusy) return; upBusy = true; if (asked) upText = "正在检查"; UpRefresh(); string err = null; await Task.Run(() => { try { Update.Check(); } catch (Exception e) { err = e.Message; } }); upBusy = false; upText = asked && err != null ? "检查失败：" + err : ""; UpRefresh();
        if (asked || err != null || Update.Latest == null) return; string f = Path.Combine(Core.Dir, "update-told"), v = Update.Latest.ToString(); if (File.Exists(f) && File.ReadAllText(f) == v || DateTime.Now < mute || Core.Quiet && Core.Fullscreen) return; File.WriteAllText(f, v); Balloon("Voluma " + v + " 可更新", "", () => Open("NavSet"));
    }
    async void Upgrade()
    {
        if (upBusy) return; if (busy) { Say("操作进行中"); return; } upBusy = true; upText = "正在下载"; UpRefresh(); string err = null; int last = -1; await Task.Run(() => { try { Update.Download(p => { if (p == last) return; last = p; w.Dispatcher.BeginInvoke((Action)(() => { if (upBusy) { upText = "正在下载　" + p + "%"; UpRefresh(); } })); }); } catch (Exception e) { err = e.Message; } });
        while (busy) await Task.Delay(500); if (err == null) try { Update.Apply(); Quit(); return; } catch (Exception e) { err = e.Message; } upBusy = false; upText = "更新失败：" + err; UpRefresh();
    }
    UIElement Folder(string name, string path, Action<string> set)
    {
        return new Border { Padding = new Thickness(12, 8, 12, 8), Child = Line(V(T(name, 12, Soft), T(path)), Btn("选择目录", "Btn", () => { using (var d = new WF.FolderBrowserDialog { SelectedPath = path }) if (!busy && d.ShowDialog() == WF.DialogResult.OK) { string y = Core.DriveIssue(d.SelectedPath); if (y != null) { Say(y); return; } if (d.SelectedPath.Length <= 3) { Say("请选择文件夹"); return; } set(d.SelectedPath); Core.SaveSettings(); Explain.Reset(); Settings(); } })) };
    }

    // ---------- 托盘和监控 ----------
    readonly WF.NotifyIcon tray = new WF.NotifyIcon(); Action onBalloon; int tick; bool ticking; DateTime mute; readonly List<WriteAlert> held = new List<WriteAlert>(); readonly Dictionary<string, DateTime> told = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
    void Quit() { quit = true; tray.Visible = false; Application.Current.Shutdown(); }
    void Balloon(string t, string s, Action click) { if (shot) return; onBalloon = click; File.AppendAllText(Path.Combine(Core.Dir, "monitor-log.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm　") + t + (s == "" ? "" : "　" + s) + "\r\n"); tray.ShowBalloonTip(8000, t, s == "" ? " " : s, WF.ToolTipIcon.None); }
    async void Open(string nav)
    {
        rest++; bool was = w.IsVisible; w.Show(); if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; w.Activate(); if (!Core.Configured && ask == null) await Setup(); var idx = Index(false); var n = F<RadioButton>(nav ?? "NavDisk");
        if (n.IsChecked == true && (nav != null || !was)) { if (nav == "NavGuard") Guard(); else if (nav == null) Disk(2); } else if (nav != null || !Navs.Any(On)) n.IsChecked = true; else if (!was) { if (On("NavJunk")) JunkPage(); else if (On("NavDisk")) Disk(2); else if (On("NavCache")) Cache(); else if (On("NavGuard")) Guard(); else if (On("NavSet")) Settings(); else if (On("NavInstall")) InstallPage(); else if (On("NavMem")) Memory(); }
    }
    class Dark : WF.ProfessionalColorTable { static System.Drawing.Color C(int v) { return System.Drawing.Color.FromArgb(255, v >> 16 & 255, v >> 8 & 255, v & 255); } public override System.Drawing.Color ToolStripDropDownBackground { get { return C(0x1D2026); } } public override System.Drawing.Color MenuBorder { get { return C(0x3A3F49); } } public override System.Drawing.Color MenuItemBorder { get { return C(0x2F3540); } } public override System.Drawing.Color MenuItemSelected { get { return C(0x2F3540); } } public override System.Drawing.Color ImageMarginGradientBegin { get { return C(0x1D2026); } } public override System.Drawing.Color ImageMarginGradientMiddle { get { return C(0x1D2026); } } public override System.Drawing.Color ImageMarginGradientEnd { get { return C(0x1D2026); } } public override System.Drawing.Color SeparatorDark { get { return C(0x30343D); } } public override System.Drawing.Color SeparatorLight { get { return C(0x1D2026); } } }
    void StartTray(EventWaitHandle signal)
    {
        tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Core.Exe); tray.Text = "Voluma"; tray.Visible = true; var m = new WF.ContextMenuStrip { Renderer = new WF.ToolStripProfessionalRenderer(new Dark()), ForeColor = System.Drawing.Color.FromArgb(232, 234, 238), ShowImageMargin = false, Font = new System.Drawing.Font("Microsoft YaHei UI", 9f) }; m.Items.Add("打开 Voluma", null, (s, e) => Open(null)); m.Items.Add("优化内存", null, (s, e) => CleanMemory()); var mu = m.Items.Add("暂停提醒 1 小时"); mu.Click += (s, e) => { mute = DateTime.Now < mute ? DateTime.MinValue : DateTime.Now.AddHours(1); }; m.Items.Add(new WF.ToolStripSeparator()); m.Items.Add("退出", null, (s, e) => { if (busy) { Open(null); Say("操作进行中"); return; } Quit(); }); m.Opening += (s, e) => mu.Text = DateTime.Now < mute ? "恢复提醒" : "暂停提醒 1 小时"; tray.ContextMenuStrip = m; tray.MouseClick += (s, e) => { if (e.Button == WF.MouseButtons.Left) Open(null); }; tray.BalloonTipClicked += (s, e) => { if (onBalloon != null) onBalloon(); };
        var sig = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) }; sig.Tick += (s, e) => { if (signal.WaitOne(0)) Open(null); }; sig.Start(); var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) }; t.Tick += async (s, e) =>
        {
            if (busy || ticking) return; ticking = true; tick++;
            try
            {
                if (Core.Diverting) await DivertTick(); if (Core.Alert > 0 && !(Core.Diverting && Link.Up && Link.DivertActive)) { var ins = await Task.Run(() => Core.NewInstallers()); if (ins.Count > 0 && Core.InstallRoot != "" && DateTime.Now > mute) { string f = ins[0]; Balloon("安装程序已启动：" + Path.GetFileName(f), "点击更改安装目录：" + Core.InstallRoot, async () => { Open("NavInstall"); if (await Ask("更改安装目录", "请先关闭当前安装程序，再重新启动。", "重新启动")) Install(f); }); } }
                bool live = Link.Up; if (tick % 5 == 0) { bool z = tick % 200 == 0; var hits = await Task.Run(() => Core.Watch(z)); if (!live) held.AddRange(hits.Select(h => new WriteAlert { Path = h.Path, New = true, Bytes = h.App ? 0 : 200L << 20 })); }
                if (Core.AutoUpdate && tick % 28800 == 20) CheckUpdate(false);
                if (live) held.AddRange(await Link.Writes((long)Core.LimitMb << 20)); if (held.Count > 0) await Deliver(); if (tick % 1200 == 10 && Core.Alert > 0 && new DriveInfo(Core.Sys).AvailableFreeSpace < 15L << 30) Balloon(Core.SysName + "空间不足 15 GB", "", () => Open("NavDisk"));
            }
            catch (Exception x) { File.AppendAllText(Path.Combine(Core.Dir, "error-log.txt"), DateTime.Now + " 监控 " + x + "\r\n"); } ticking = false;
        }; t.Start(); if (Link.Silent) Link.Start().ContinueWith(_ => { });
    }
    /// 合并成一条提醒；全屏或已暂停时先攒着；同一应用 24 小时内只提醒一次。
    async Task Deliver()
    {
        if (Core.Alert == 0) { held.Clear(); return; } if (DateTime.Now < mute || Core.Quiet && Core.Fullscreen) return; DateTime d; var l = held.GroupBy(a => a.Path, StringComparer.OrdinalIgnoreCase).Select(g => new WriteAlert { Path = g.Key, New = g.Any(a => a.New), Bytes = g.Sum(a => a.Bytes) }).Where(a => (a.New || Core.Alert == 2) && !Core.IsIgnored(a.Path) && !(told.TryGetValue(a.Path, out d) && DateTime.Now - d < TimeSpan.FromHours(24))).OrderByDescending(a => a.Bytes).ToList(); held.Clear(); if (l.Count == 0) return;
        var named = await Task.Run(() => l.Select(a => { if (Core.Movable(a.Path)) Core.Note(a.Path); return new { a, n = Explain.Label(a.Path) }; }).ToList()); foreach (var a in l) told[a.Path] = DateTime.Now; var f = named[0]; bool guard = l.Any(a => Core.Movable(a.Path)); string p = f.a.Path;
        if (named.Count == 1) Balloon(f.n + (f.a.New ? " 在 " + Core.SysName + "新建目录" : " 正在写入 " + Core.SysName), (f.a.Bytes > 0 ? Fmt.Size(f.a.Bytes) + "　" : "") + p, () => { if (guard) Open("NavGuard"); else Explorer(p, true); });
        else Balloon(named.Count + " 个应用写入 " + Core.SysName + "　" + Fmt.Size(l.Sum(a => a.Bytes)), string.Join("、", named.Select(x => x.n).Distinct().Take(4)), () => Open(guard ? "NavGuard" : "NavDisk"));
    }

    // ---------- 启动 ----------
    async Task Shots(string dir)
    {
        w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -6000; w.Top = 0; w.ShowInTaskbar = false; w.ShowActivated = false; w.Show(); int n = 0;
        async Task Snap(string name, int wait = 900) { await Task.Delay(wait); w.UpdateLayout(); var c = (FrameworkElement)w.Content; var rt = new RenderTargetBitmap((int)c.ActualWidth, (int)c.ActualHeight, 96, 96, PixelFormats.Pbgra32); rt.Render(w); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(rt)); using (var s = File.Create(Path.Combine(dir, ++n + "-" + name + ".png"))) e.Save(s); }
        if (Link.Silent) await Index(true); F<RadioButton>("NavDisk").IsChecked = true; while (rows.Count == 0) await Task.Delay(200); await Task.Delay(1500); await Snap("disk-sys"); table.SelectedIndex = 2; await Snap("picked"); drive = "D:\\"; Disk(); for (int i = 0; i < 50 && rows.Count == 0; i++) await Task.Delay(200); await Snap("disk-D", 1500);
        drive = Core.Sys; Disk(); await Task.Delay(800); Enter(rows.First(r => r.CanEnter && r.Cat == "应用数据")); await Snap("drill"); F<TextBox>("Find").Text = "*.mp4"; await Snap("find", 1500); table.SelectedIndex = 1; await Snap("find2"); table.ContextMenu.PlacementTarget = table; table.ContextMenu.IsOpen = true; await Task.Delay(600); { var c = (FrameworkElement)VisualTreeHelper.GetChild(table.ContextMenu, 0); var rt = new RenderTargetBitmap((int)c.ActualWidth, (int)c.ActualHeight, 96, 96, PixelFormats.Pbgra32); rt.Render(c); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(rt)); using (var s = File.Create(Path.Combine(dir, "menu.png"))) e.Save(s); } table.ContextMenu.IsOpen = false; F<TextBox>("Find").Text = "";
        F<RadioButton>("NavCache").IsChecked = true; await Snap("cache", 5000); F<RadioButton>("NavGuard").IsChecked = true; await Snap("guard", 2500); F<RadioButton>("NavInstall").IsChecked = true; await Snap("install"); F<RadioButton>("NavMem").IsChecked = true; await Snap("memory", 2500); F<RadioButton>("NavJunk").IsChecked = true; await Snap("junk", 9000); F<RadioButton>("NavSet").IsChecked = true; await Snap("settings"); F<RadioButton>("NavCache").IsChecked = true; await Task.Delay(3000); Batch(jobs.Where(j => !j.Moved && j.Pick != null).ToList()); await Snap("batch"); ask.TrySetResult(false);
    }
    /// 动效帧率实测：真实窗口里反复进入、返回、切页、滚动，记录每帧间隔
    async Task Perf(string file)
    {
        w.Show(); await Index(true); F<RadioButton>("NavDisk").IsChecked = true; while (rows.Count == 0) await Task.Delay(200); await Task.Delay(2500); var log = new List<string>(); TimeSpan last = TimeSpan.Zero; var gaps = new List<double>(); EventHandler h = (s, e) => { var t = ((RenderingEventArgs)e).RenderingTime; if (t == last) return; if (last != TimeSpan.Zero) gaps.Add((t - last).TotalMilliseconds); last = t; };
        async Task M(string name, Action a, int ms) { for (int i = 0; i < 6; i++) { last = TimeSpan.Zero; CompositionTarget.Rendering += h; a(); await Task.Delay(ms); CompositionTarget.Rendering -= h; await Task.Delay(120); if (name == "进入") Back(0); await Task.Delay(name == "进入" ? 400 : 0); } var g = gaps.OrderBy(x => x).ToList(); log.Add(name + "：平均 " + (1000 / g.Average()).ToString("0") + " 帧/秒，95% 的帧间隔 ≤ " + g[(int)(g.Count * 0.95)].ToString("0.0") + " ms，最长 " + g.Last().ToString("0") + " ms"); gaps.Clear(); }
        await M("进入", () => Enter(rows.First(r => r.CanEnter && r.Cat == "应用数据")), 330); int k = 0; await M("切换页面", () => F<RadioButton>(k++ % 2 == 0 ? "NavSet" : "NavDisk").IsChecked = true, 330); F<RadioButton>("NavDisk").IsChecked = true; await Task.Delay(500); var v = Down<ScrollViewer>(table); await M("滚动", () => v.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -360) { RoutedEvent = UIElement.PreviewMouseWheelEvent }), 400); File.WriteAllLines(file, log); Quit();
    }
    [STAThread] static int Main(string[] args)
    {
        if (args.Length > 0 && Cli.Handles(args[0])) return Cli.Run(args);
        Update.Await(args); bool shot = args.Length > 1 && args[0] == "--shot", first = true; EventWaitHandle sig = null; if (!shot) { sig = new EventWaitHandle(false, EventResetMode.AutoReset, "Voluma.Show", out first); if (!first) { sig.Set(); return 0; } }
        Core.LoadSettings(); var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.DispatcherUnhandledException += (s, e) => { File.AppendAllText(Path.Combine(Core.Dir, "error-log.txt"), DateTime.Now + " " + e.Exception + "\r\n"); e.Handled = !shot; };
        app.Startup += async (s, e) => { var u = new Ui(shot); if (shot) { try { await u.Shots(args[1]); } catch (Exception x) { File.WriteAllText(Path.Combine(args[1], "error.txt"), x.ToString()); } app.Shutdown(); return; } if (args.Contains("--perf")) { await u.Perf(args[Array.IndexOf(args, "--perf") + 1]); return; } var clean = Task.Run(() => Update.Clean()); u.Live(); u.StartTray(sig); if (args.Contains("--updated")) u.Say("已更新到 " + Update.Now); if (!args.Contains("--tray")) u.Open(null); else u.Rest(); };
        app.Run(); return 0;
    }
}
