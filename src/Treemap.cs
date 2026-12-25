using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

public class Tile { public string Name, Group, Detail; public long Size; public Color Color; public object Tag; internal Rect R; }

/// 矩形树图。面积代表大小，颜色代表分类。内容画在独立图层上，进入和返回时只变换图层，悬停只重画描边。
public class Treemap : FrameworkElement
{
    List<Tile> tiles = new List<Tile>(); bool grouped; Tile hover, selected; readonly ToolTip tip = new ToolTip(); readonly VisualCollection layers; DrawingVisual body = new DrawingVisual(); readonly DrawingVisual mark = new DrawingVisual(); 
    readonly List<KeyValuePair<Rect, string>> heads = new List<KeyValuePair<Rect, string>>();
    static readonly Color Surface = Color.FromRgb(0x14, 0x16, 0x1A); static readonly Typeface Face = new Typeface(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), Thin = new Typeface("Segoe UI, Microsoft YaHei UI");
    public event Action<Tile> Picked, Opened; public static bool Motion = true;
    public Treemap() { layers = new VisualCollection(this) { body, mark }; tip.PlacementTarget = this; tip.Placement = System.Windows.Controls.Primitives.PlacementMode.Relative; tip.Opened += (s, e) => Follow(); IsVisibleChanged += (s, e) => HideTip(); wait.Tick += (s, e) => { wait.Stop(); if (hover != null && IsMouseOver) tip.IsOpen = true; }; ClipToBounds = true; SizeChanged += (s, e) => { Arrange_(); Paint(); }; }
    protected override int VisualChildrenCount { get { return layers.Count; } } protected override Visual GetVisualChild(int i) { return layers[i]; }
    protected override HitTestResult HitTestCore(PointHitTestParameters p) { return new PointHitTestResult(this, p.HitPoint); }
    /// move：0 不过渡，1 从 zoom 对应的方块放大进入，-1 缩回上一级，2 淡入
    public void Set(IEnumerable<Tile> t, bool byGroup, int move = 0, object zoom = null)
    {
        var old = body; Rect? r = null; if (move == 1) { var z = tiles.FirstOrDefault(x => x.Tag == zoom); if (z != null && !z.R.IsEmpty) r = z.R; }
        tiles = t.Where(x => x.Size > 0).OrderByDescending(x => x.Size).ToList(); grouped = byGroup; hover = selected = null; HideTip(); Arrange_(); if (move == -1) { var z = tiles.FirstOrDefault(x => zoom != null && zoom.Equals(x.Name)); if (z != null && !z.R.IsEmpty) r = z.R; }
        if (move == 0 || !Motion || ActualWidth < 40) { Paint(); return; }
        foreach (var v in layers.OfType<DrawingVisual>().Where(v => v != old && v != mark).ToList()) layers.Remove(v); body = new DrawingVisual(); layers.Insert(move == -1 ? 0 : 1, body); Paint(); var ease = new CubicEase { EasingMode = EasingMode.EaseInOut }; var full = new Rect(RenderSize); var d = TimeSpan.FromMilliseconds(r == null ? 180 : 300);
        if (r != null) { if (move == 1) { Fly(body, r.Value, full, full, d, ease); Fly(old, full, Grow(r.Value, full), full, d, ease); } else { Fly(body, Grow(r.Value, full), full, full, d, ease); Fly(old, full, r.Value, full, d, ease); } }
        Fade(body, 0, 1, d); Fade(old, 1, 0, d, () => layers.Remove(old));
    }
    static void Fade(DrawingVisual v, double a, double b, TimeSpan d, Action done = null)
    { var m = new SolidColorBrush(Colors.Black) { Opacity = a }; v.OpacityMask = m; var x = new DoubleAnimation(a, b, d) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }; x.Completed += (s, e) => { if (b == 1) v.OpacityMask = null; if (done != null) done(); }; m.BeginAnimation(Brush.OpacityProperty, x); }
    /// 让 r 放大到铺满时，整张图所在的位置
    static Rect Grow(Rect r, Rect f) { double x = f.Width / Math.Max(1, r.Width), y = f.Height / Math.Max(1, r.Height); return new Rect(-r.X * x, -r.Y * y, f.Width * x, f.Height * y); }
    static void Fly(DrawingVisual v, Rect a, Rect b, Rect f, TimeSpan d, IEasingFunction e)
    {
        var s = new ScaleTransform(a.Width / f.Width, a.Height / f.Height); var t = new TranslateTransform(a.X, a.Y); v.Transform = new TransformGroup { Children = { s, t } };
        s.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(b.Width / f.Width, d) { EasingFunction = e }); s.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(b.Height / f.Height, d) { EasingFunction = e }); t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(b.X, d) { EasingFunction = e }); t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(b.Y, d) { EasingFunction = e });
    }
    public void Select(object tag) { selected = tiles.FirstOrDefault(t => t.Tag == tag); Outline(); }

    void Arrange_()
    {
        heads.Clear(); foreach (var t in tiles) t.R = Rect.Empty; var all = new Rect(0, 0, ActualWidth, ActualHeight); if (all.Width < 20 || all.Height < 20) return;
        if (!grouped) Squarify(tiles, t => t.Size, all, (t, r) => t.R = r);
        else
        {
            var g = tiles.GroupBy(t => t.Group).Select(x => new { x.Key, List = x.ToList(), Size = x.Sum(t => t.Size) }).OrderByDescending(x => x.Size).ToList();
            Squarify(g, x => x.Size, all, (x, r) => { r = Shrink(r, 2); double h = r.Height > 60 && r.Width > 70 ? 22 : 0; if (h > 0) heads.Add(new KeyValuePair<Rect, string>(new Rect(r.X, r.Y, r.Width, h), x.Key + "\t" + Fmt.Size(x.Size))); if (r.Height - h > 1) Squarify(x.List, t => t.Size, new Rect(r.X, r.Y + h, r.Width, r.Height - h), (t, q) => t.R = q); });
        }
    }
    static Rect Shrink(Rect r, double d) { return new Rect(r.X + d / 2, r.Y + d / 2, Math.Max(0, r.Width - d), Math.Max(0, r.Height - d)); }
    static void Squarify<T>(List<T> l, Func<T, long> size, Rect r, Action<T, Rect> put)
    {
        double total = l.Sum(x => (double)size(x)); if (total <= 0) return; double scale = r.Width * r.Height / total; int i = 0;
        while (i < l.Count && r.Width > 0.5 && r.Height > 0.5)
        {
            double side = Math.Min(r.Width, r.Height), sum = 0, best = double.MaxValue; int n = 0; double max = Math.Max(size(l[i]) * scale, 1e-9);
            while (i + n < l.Count) { double a = Math.Max(size(l[i + n]) * scale, 1e-9), s2 = sum + a, w = Math.Max(side * side * max / (s2 * s2), s2 * s2 / (side * side * a)); if (n > 0 && w > best) break; best = w; sum = s2; n++; }
            double th = sum / side, off = 0; bool wide = r.Width >= r.Height;
            for (int k = 0; k < n; k++) { double len = size(l[i + k]) * scale / th; put(l[i + k], wide ? new Rect(r.X, r.Y + off, Math.Min(th, r.Width), len) : new Rect(r.X + off, r.Y, len, Math.Min(th, r.Height))); off += len; }
            r = wide ? new Rect(r.X + th, r.Y, Math.Max(0, r.Width - th), r.Height) : new Rect(r.X, r.Y + th, r.Width, Math.Max(0, r.Height - th)); i += n;
        }
    }
    static Color Mix(Color a, Color b, double t) { return Color.FromRgb((byte)(a.R * t + b.R * (1 - t)), (byte)(a.G * t + b.G * (1 - t)), (byte)(a.B * t + b.B * (1 - t))); }
    static Rect In(Tile t) { return Shrink(t.R, Math.Min(2, Math.Min(t.R.Width, t.R.Height) / 3)); }
    static double Rad(Rect r) { return Math.Min(3, Math.Min(r.Width, r.Height) / 4); }
    void Outline()
    {
        using (var g = mark.RenderOpen()) foreach (var t in new[] { hover, selected }.Where(t => t != null && !t.R.IsEmpty).Distinct())
            { var r = In(t); if (r.Width < 1.5 || r.Height < 1.5) continue; bool sel = t == selected; r.Inflate(sel ? -1 : -0.5, sel ? -1 : -0.5); if (r.IsEmpty) continue; g.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)), new Pen(new SolidColorBrush(sel ? Color.FromRgb(0xF2, 0xF4, 0xF7) : Color.FromArgb(0x90, 255, 255, 255)), sel ? 2 : 1), r, Rad(r), Rad(r)); }
    }
    void Paint()
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; var ink = new SolidColorBrush(Color.FromRgb(0xF2, 0xF4, 0xF7)); var soft = new SolidColorBrush(Color.FromRgb(0xC9, 0xCE, 0xD6)); ink.Freeze(); soft.Freeze(); var fill = new Dictionary<Color, Brush>();
        Func<string, double, Typeface, Brush, double, FormattedText> text = (s, z, f, b, w) => new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, f, z, b, dpi) { MaxTextWidth = Math.Max(1, w), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        using (var g = body.RenderOpen())
        {
            g.DrawRectangle(new SolidColorBrush(Surface), null, new Rect(RenderSize));
            foreach (var h in heads) { var p = h.Value.Split('\t'); var c = tiles.First(t => t.Group == p[0]).Color; g.DrawRoundedRectangle(new SolidColorBrush(c), null, new Rect(h.Key.X + 4, h.Key.Y + 7, 7, 7), 2, 2); var a = text(p[0], 12, Face, ink, h.Key.Width - 22); g.DrawText(a, new Point(h.Key.X + 17, h.Key.Y + 2)); if (h.Key.Width > a.Width + 90) g.DrawText(text(p[1], 12, Thin, soft, 80), new Point(h.Key.X + 25 + a.Width, h.Key.Y + 2)); }
            foreach (var t in tiles)
            {
                if (t.R.IsEmpty) continue; var r = In(t); if (r.Width < 0.6 || r.Height < 0.6) continue; Brush b; if (!fill.TryGetValue(t.Color, out b)) { b = new LinearGradientBrush(Mix(t.Color, Surface, 0.56), Mix(t.Color, Surface, 0.44), 90); b.Freeze(); fill[t.Color] = b; }
                g.DrawRoundedRectangle(b, null, r, Rad(r), Rad(r)); if (r.Width > 46 && r.Height > 22) { var a = text(t.Name, 12, Face, ink, r.Width - 14); g.DrawText(a, new Point(r.X + 7, r.Y + 5)); if (r.Height > 42 && r.Width > 54) g.DrawText(text(Fmt.Size(t.Size), 11.5, Thin, soft, r.Width - 14), new Point(r.X + 7, r.Y + 22)); }
            }
        }
        Outline();
    }
    Tile At(Point p) { return tiles.FirstOrDefault(t => !t.R.IsEmpty && t.R.Contains(p)); }
    // ---------- 悬浮信息：跟随鼠标 ----------
    readonly System.Windows.Threading.DispatcherTimer wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) }; Point at;
    void HideTip() { wait.Stop(); tip.IsOpen = false; }
    /// 放在鼠标右下方；会超出窗口时翻到另一侧
    void Follow()
    {
        var root = Window.GetWindow(this); if (root == null) return; var p = TranslatePoint(at, root); double w = tip.ActualWidth, h = tip.ActualHeight;
        tip.HorizontalOffset = p.X + 16 + w > root.ActualWidth - 8 ? at.X - 10 - w : at.X + 16; tip.VerticalOffset = p.Y + 20 + h > root.ActualHeight - 8 ? at.Y - 8 - h : at.Y + 20;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        at = e.GetPosition(this); var t = At(at); if (t != hover)
        {
            hover = t; Cursor = t == null ? Cursors.Arrow : Cursors.Hand; Outline();
            if (t == null) HideTip(); else { tip.Content = t.Name + "\n" + Fmt.Size(t.Size) + (string.IsNullOrEmpty(t.Detail) ? "" : "　" + t.Detail); if (tip.IsOpen) tip.UpdateLayout(); else { wait.Stop(); wait.Start(); } }
        }
        if (tip.IsOpen) Follow();
    }
    protected override void OnMouseLeave(MouseEventArgs e) { hover = null; HideTip(); Outline(); }
    protected override void OnMouseDown(MouseButtonEventArgs e) { var t = At(e.GetPosition(this)); if (t == null || e.ChangedButton != MouseButton.Left && e.ChangedButton != MouseButton.Right) return; if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2) { if (Opened != null) Opened(t); return; } selected = t; Outline(); if (Picked != null) Picked(t); }
    protected override void OnContextMenuOpening(ContextMenuEventArgs e) { HideTip(); if (selected == null) e.Handled = true; base.OnContextMenuOpening(e); }
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() { return new Peer(this); }
    class Peer : System.Windows.Automation.Peers.FrameworkElementAutomationPeer { public Peer(Treemap m) : base(m) { } protected override string GetNameCore() { return "空间占用树图，数据与下方表格相同"; } protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() { return System.Windows.Automation.Peers.AutomationControlType.Image; } }
}
public static class Fmt
{
    public static string Size(long b) { return b < 0 ? "—" : b >= 100L << 30 ? (b / 1073741824.0).ToString("0") + " GB" : b >= 1L << 30 ? (b / 1073741824.0).ToString("0.0") + " GB" : b >= 1 << 20 ? (b >> 20) + " MB" : b >= 1024 ? (b >> 10) + " KB" : b + " B"; }
}
