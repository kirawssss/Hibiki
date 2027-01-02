using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Hibiki.Audio;
using Hibiki.Core;

namespace Hibiki.UI;

/// <summary>Bouts toujours ronds : WPF déforme en ellipse un rayon plus grand que la moitié de la hauteur.</summary>
public sealed class RoundBorder : Border
{
    protected override Size ArrangeOverride(Size s) { double r = Math.Min(s.Width, s.Height) / 2; if (Math.Abs(CornerRadius.TopLeft - r) > .1) CornerRadius = new(r); return base.ArrangeOverride(s); }
}

/// <summary>Barre de lecture en forme d'onde.</summary>
public sealed class WaveBar : FrameworkElement
{
    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(nameof(Accent), typeof(Brush), typeof(WaveBar), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    static readonly DependencyProperty GrowProperty = DependencyProperty.Register("Grow", typeof(double), typeof(WaveBar), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, (o, _) => ((WaveBar)o)._geo = null));
    static readonly Brush Rest = Ui.Frozen("#38FFFFFF"), Buff = Ui.Frozen("#1CFFFFFF"), Head = Ui.Frozen("#F5F3FF");

    byte[]? _wave; Geometry? _geo; double _geoW, _geoH; double _pos, _dur, _buffered = 1, _drawn = -1; double? _drag, _hover;
    public event Action<double>? Seeked;
    public event Action<double?>? Hovering;
    public bool Dragging => _drag != null;
    /// <summary>Le titre a changé pendant le geste : la position visée n'a plus de sens.</summary>
    public void Cancel() { if (_drag == null) return; _drag = null; ReleaseMouseCapture(); InvalidateVisual(); }

    public WaveBar() { Cursor = Cursors.Hand; Focusable = false; }

    public void Update(double pos, double dur, double buffered, byte[]? wave)
    {
        if (!ReferenceEquals(wave, _wave))
        {
            bool had = _wave != null; _wave = wave; _geo = null; _drawn = -1;
            if (wave != null && Ui.Motion) BeginAnimation(GrowProperty, Ui.Anim(1, 600, 0)); else if (!had || wave == null) { BeginAnimation(GrowProperty, null); SetValue(GrowProperty, wave == null ? 0.0 : 1.0); }
        }
        _pos = pos; _dur = dur;
        double x = dur > 0 ? pos / dur * ActualWidth : 0;
        // On ne redessine que si quelque chose bouge d'au moins un tiers de pixel.
        if (Math.Abs(x - _drawn) < 0.34 && Math.Abs(buffered - _buffered) < 0.01) return;
        _buffered = buffered; InvalidateVisual();
    }

    Geometry Build()
    {
        double w = ActualWidth, h = ActualHeight, grow = (double)GetValue(GrowProperty), step = 4, bw = 2.4;
        int n = Math.Max(1, (int)(w / step));
        var g = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var c = g.Open())
            for (int i = 0; i < n; i++)
            {
                double v = 0;
                if (_wave is { Length: > 0 } wv) { int a = i * wv.Length / n, b = Math.Max(a + 1, (i + 1) * wv.Length / n); for (int k = a; k < b; k++) v = Math.Max(v, wv[k] / 255.0); }
                double bh = Math.Max(3, 3 + (h - 5) * v * grow), x = i * step, y = (h - bh) / 2, r = bw / 2;
                c.BeginFigure(new(x, y + r), true, true);
                c.ArcTo(new(x + bw, y + r), new(r, r), 0, false, SweepDirection.Clockwise, false, false);
                c.LineTo(new(x + bw, y + bh - r), false, false);
                c.ArcTo(new(x, y + bh - r), new(r, r), 0, false, SweepDirection.Clockwise, false, false);
            }
        g.Freeze(); _geoW = w; _geoH = h; return g;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; if (w < 4) return;
        dc.DrawRectangle(Brushes.Transparent, null, new(0, 0, w, h));
        if (_geo == null || _geoW != w || _geoH != h) _geo = Build();
        double x = _drag ?? (_dur > 0 ? Math.Clamp(_pos / _dur, 0, 1) * w : 0); _drawn = x;
        double bx = Math.Clamp(_buffered, 0, 1) * w;
        void Part(double a, double b, Brush br, double op = 1) { if (b <= a) return; dc.PushClip(new RectangleGeometry(new(a, 0, b - a, h))); if (op < 1) dc.PushOpacity(op); dc.DrawGeometry(br, null, _geo); if (op < 1) dc.Pop(); dc.Pop(); }
        Part(0, x, Accent); Part(x, Math.Max(x, bx), Rest); Part(Math.Max(x, bx), w, Buff);
        if (_hover is { } hx && _drag == null) { Part(Math.Min(x, hx), Math.Max(x, hx), Accent, 0.45); }
        if (_hover != null || _drag != null) dc.DrawRoundedRectangle(Head, null, new(Math.Clamp(x - 1.5, 0, w - 3), 0, 3, h), 1.5, 1.5);
    }

    double At(MouseEventArgs e) => Math.Clamp(e.GetPosition(this).X, 0, ActualWidth);
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { if (_dur <= 0) return; _drag = At(e); CaptureMouse(); InvalidateVisual(); e.Handled = true; }
    protected override void OnMouseMove(MouseEventArgs e) { _hover = At(e); if (_drag != null) _drag = _hover; Hovering?.Invoke(_dur > 0 ? _hover / ActualWidth * _dur : null); InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { _hover = null; Hovering?.Invoke(null); InvalidateVisual(); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_drag is not { } x) return;
        _drag = null; ReleaseMouseCapture(); _pos = x / ActualWidth * _dur; Seeked?.Invoke(_pos); InvalidateVisual(); e.Handled = true;
    }
    protected override void OnLostMouseCapture(MouseEventArgs e) { _drag = null; InvalidateVisual(); }
}

/// <summary>Spectre réactif du plein écran.</summary>
public sealed class SpectrumView : FrameworkElement
{
    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(nameof(Accent), typeof(Brush), typeof(SpectrumView), new FrameworkPropertyMetadata(Brushes.White));
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    readonly float[] _raw = new float[72], _v = new float[72]; bool _still;
    public float Bass { get; private set; }

    public void Step(Engine? e, double dt)
    {
        if (e != null) e.Spectrum(_raw); else Array.Clear(_raw);
        float max = 0, up = 1 - MathF.Exp((float)-dt * 28), down = 1 - MathF.Exp((float)-dt * 7);
        for (int i = 0; i < _v.Length; i++) { _v[i] += (_raw[i] - _v[i]) * (_raw[i] > _v[i] ? up : down); max = Math.Max(max, _v[i]); }
        Bass = (_v[1] + _v[3] + _v[5]) / 3;
        bool still = max < 0.004f; if (still && _still) return;
        _still = still; InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; int n = _v.Length; double step = w / n, bw = step * 0.62;
        var g = new StreamGeometry();
        using (var c = g.Open())
            for (int i = 0; i < n; i++)
            {
                double bh = h * _v[i]; if (bh < 1) continue; double x = i * step + (step - bw) / 2, r = Math.Min(bw / 2, bh);
                c.BeginFigure(new(x, h), true, true); c.LineTo(new(x, h - bh + r), false, false);
                c.ArcTo(new(x + bw, h - bh + r), new(bw / 2, r), 0, false, SweepDirection.Clockwise, false, false); c.LineTo(new(x + bw, h), false, false);
            }
        g.Freeze(); dc.DrawGeometry(Accent, null, g);
    }
}

/// <summary>Les trois petites barres qui dansent à côté du titre en lecture.</summary>
public sealed class EqBars : StackPanel
{
    readonly ScaleTransform[] _s = new ScaleTransform[3]; bool? _run;
    public EqBars()
    {
        Orientation = Orientation.Horizontal; Height = 14; Width = 15; HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Center;
        for (int i = 0; i < 3; i++)
        {
            var b = new Border { Width = 3, Height = 14, Margin = new(1, 0, 1, 0), CornerRadius = new(1.5), RenderTransformOrigin = new(.5, 1), RenderTransform = _s[i] = new ScaleTransform(1, .3) };
            b.SetResourceReference(Border.BackgroundProperty, "Accent"); Children.Add(b);
        }
    }
    public void Run(bool on)
    {
        on &= Ui.Motion; if (_run == on) return; _run = on;
        double[] ms = { 430, 330, 510 }, top = { .9, 1, .75 };
        for (int i = 0; i < 3; i++)
        {
            var a = on ? new DoubleAnimation(.25, top[i], TimeSpan.FromMilliseconds(ms[i])) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } } : Ui.Anim(.3, 250);
            if (on) Timeline.SetDesiredFrameRate(a, 30);
            _s[i].BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }
    }
}

/// <summary>Onde qui part du clic, dans tous les boutons.</summary>
public sealed class Ripple : FrameworkElement
{
    static readonly DependencyProperty TProperty = DependencyProperty.Register("T", typeof(double), typeof(Ripple), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
    Point _at;
    public Ripple() { IsHitTestVisible = false; Loaded += (_, _) => { if (TemplatedParent is UIElement p) { p.PreviewMouseLeftButtonDown -= Down; p.PreviewMouseLeftButtonDown += Down; } }; }
    void Down(object o, MouseButtonEventArgs e) { if (!Ui.Motion) return; _at = e.GetPosition(this); BeginAnimation(TProperty, Ui.Anim(1, 620, 0)); }
    protected override void OnRender(DrawingContext dc)
    {
        double t = (double)GetValue(TProperty); if (t >= 1) return; double w = ActualWidth, h = ActualHeight, r = Math.Min(w, h) / 2;
        dc.PushClip(new RectangleGeometry(new(0, 0, w, h), r, r)); dc.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(80 * (1 - t)), 255, 255, 255)), null, _at, t * w * 1.1 + 8, t * w * 1.1 + 8); dc.Pop();
    }
}

/// <summary>Anneau de progression des téléchargements.</summary>
public sealed class Ring : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(Ring), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(nameof(Accent), typeof(Brush), typeof(Ring), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); } public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    static readonly Brush Back = Ui.Frozen("#26FFFFFF");
    public Ring() { IsHitTestVisible = false; SetResourceReference(AccentProperty, "Accent"); }
    public void To(double v) => BeginAnimation(ValueProperty, Ui.Anim(v, 400));
    protected override void OnRender(DrawingContext dc)
    {
        double r = Math.Min(ActualWidth, ActualHeight) / 2 - 1.5, v = Math.Clamp(Value, 0, 1); var c = new Point(ActualWidth / 2, ActualHeight / 2); dc.DrawEllipse(null, new Pen(Back, 2.5), c, r, r); if (v <= 0) return;
        var p = new Pen(Accent, 2.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; if (v >= .999) { dc.DrawEllipse(null, p, c, r, r); return; }
        double a = v * Math.PI * 2; var g = new StreamGeometry(); using (var x = g.Open()) { x.BeginFigure(new(c.X, c.Y - r), false, false); x.ArcTo(new(c.X + Math.Sin(a) * r, c.Y - Math.Cos(a) * r), new(r, r), 0, v > .5, SweepDirection.Clockwise, true, false); } dc.DrawGeometry(null, p, g);
    }
}

/// <summary>Égaliseur : dix points à tirer vers le haut ou le bas.</summary>
public sealed class EqView : FrameworkElement
{
    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(nameof(Accent), typeof(Brush), typeof(EqView), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    static readonly string[] Names = { "32", "64", "125", "250", "500", "1k", "2k", "4k", "8k", "16k" }; static readonly Pen Grid = Pen("#16FFFFFF"), Zero = Pen("#34FFFFFF"); static Pen Pen(string c) { var p = new Pen(Ui.Frozen(c), 1); p.Freeze(); return p; }
    readonly double[] _shown = new double[10]; double[] _v = new double[10]; int _drag = -1, _hover = -1, _key; public event Action<double[]>? Edited;
    public EqView() { Height = 210; Focusable = true; Cursor = Cursors.Hand; FocusVisualStyle = null; SetResourceReference(AccentProperty, "Accent"); System.Windows.Automation.AutomationProperties.SetName(this, "Égaliseur"); Unloaded += (_, _) => Stop(); GotKeyboardFocus += (_, _) => InvalidateVisual(); LostKeyboardFocus += (_, _) => InvalidateVisual(); }
    public void Set(double[] v, bool glide = true) { _v = (double[])v.Clone(); if (!glide || !Ui.Motion) { _v.CopyTo(_shown, 0); InvalidateVisual(); return; } CompositionTarget.Rendering -= Tick; CompositionTarget.Rendering += Tick; }
    void Stop() => CompositionTarget.Rendering -= Tick;
    /// <summary>Relie l'égaliseur au lecteur : il suit les réglages faits ailleurs tant qu'il est à l'écran.</summary>
    public EqView Bind(Hibiki.Core.Player p)
    {
        void Look() { if (_drag < 0 && !_v.SequenceEqual(p.Store.Settings.Eq)) Set(p.Store.Settings.Eq); }
        Set(p.Store.Settings.Eq, false); Edited += p.SetEq; Loaded += (_, _) => { p.FxChanged -= Look; p.FxChanged += Look; Look(); }; Unloaded += (_, _) => p.FxChanged -= Look; return this;
    }
    public static readonly (string name, double[] gains)[] Presets = { ("Neutre", new double[10]), ("Basses", new double[] { 6, 5.5, 4.5, 2.5, 0, 0, 0, 0, 0, 0 }), ("Voix", new double[] { -3, -2, -1, 1, 3, 4, 3.5, 2, 0, -1 }), ("Aigus", new double[] { 0, 0, 0, 0, 0, 1, 2.5, 4, 5, 5.5 }), ("Rock", new double[] { 4, 3, 1.5, 0, -1, -.5, 1, 2.5, 3.5, 3.5 }), ("Électro", new double[] { 5, 4.5, 2, 0, -1.5, 0, 1, 2, 3.5, 4 }), ("Nuit", new double[] { -6, -4, -2, 0, 1, 1.5, 1, 0, -2, -4 }) };
    void Tick(object? o, EventArgs e) { double m = 0; for (int i = 0; i < 10; i++) { double d = _v[i] - _shown[i]; _shown[i] += d * .2; m = Math.Max(m, Math.Abs(d)); } if (m < .02) { _v.CopyTo(_shown, 0); Stop(); } InvalidateVisual(); }
    double X(int i) => 26 + i * (ActualWidth - 52) / 9; double Mid => (ActualHeight - 24) / 2; double Y(double g) => Mid - g / 12 * (Mid - 12);
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; dc.DrawRoundedRectangle(Ui.Frozen("#24000000"), null, new(0, 0, w, h), 16, 16); foreach (var g in new[] { -12, -6, 0, 6, 12 }) dc.DrawLine(g == 0 ? Zero : Grid, new(12, Y(g)), new(w - 12, Y(g)));
        var p = new Point[10]; for (int i = 0; i < 10; i++) p[i] = new(X(i), Y(_shown[i])); var line = new StreamGeometry(); var fill = new StreamGeometry();
        void Curve(StreamGeometryContext c) { for (int i = 0; i < 9; i++) { double d = (p[i + 1].X - p[i].X) * .45; c.BezierTo(new(p[i].X + d, p[i].Y), new(p[i + 1].X - d, p[i + 1].Y), p[i + 1], true, true); } }
        using (var c = line.Open()) { c.BeginFigure(p[0], false, false); Curve(c); } using (var c = fill.Open()) { c.BeginFigure(new(p[0].X, Y(0)), true, true); c.LineTo(p[0], false, false); Curve(c); c.LineTo(new(p[9].X, Y(0)), false, false); }
        dc.PushOpacity(.2); dc.DrawGeometry(Accent, null, fill); dc.Pop(); dc.DrawGeometry(null, new Pen(Accent, 2.5), line); double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; var face = new Typeface("Segoe UI");
        for (int i = 0; i < 10; i++)
        {
            bool on = i == _drag || i == _hover || (IsKeyboardFocused && i == _key); dc.DrawEllipse(on ? Accent : Brushes.White, null, p[i], on ? 7.5 : 5.5, on ? 7.5 : 5.5);
            void T(string s, double y, Brush b) { var t = new FormattedText(s, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, 11, b, dpi); dc.DrawText(t, new(p[i].X - t.Width / 2, y)); }
            T(Names[i], h - 20, Ui.Res<Brush>("Ink2")); if (on) T($"{_shown[i]:+0.#;-0.#;0} dB", p[i].Y > 30 ? p[i].Y - 25 : p[i].Y + 11, Ui.Res<Brush>("Ink"));
        }
    }
    int Near(double x) { int b = 0; for (int i = 1; i < 10; i++) if (Math.Abs(X(i) - x) < Math.Abs(X(b) - x)) b = i; return b; }
    void Put(int i, double g) { _v[i] = Math.Clamp(Math.Round(g * 2) / 2, -12, 12); _shown[i] = _v[i]; InvalidateVisual(); Edited?.Invoke((double[])_v.Clone()); }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Focus(); var q = e.GetPosition(this); _drag = _key = Near(q.X); if (e.ClickCount == 2) { Put(_drag, 0); _drag = -1; return; } CaptureMouse(); Put(_drag, (Mid - q.Y) / (Mid - 12) * 12); e.Handled = true; }
    protected override void OnMouseMove(MouseEventArgs e) { var q = e.GetPosition(this); int n = Near(q.X); if (_drag >= 0) Put(_drag, (Mid - q.Y) / (Mid - 12) * 12); else if (n != _hover) { _hover = n; InvalidateVisual(); } }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { _drag = -1; ReleaseMouseCapture(); } protected override void OnLostMouseCapture(MouseEventArgs e) => _drag = -1; protected override void OnMouseLeave(MouseEventArgs e) { _hover = -1; InvalidateVisual(); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.Key == Key.Left) _key = Math.Max(0, _key - 1); else if (e.Key == Key.Right) _key = Math.Min(9, _key + 1); else if (e.Key == Key.Up) Put(_key, _v[_key] + 1); else if (e.Key == Key.Down) Put(_key, _v[_key] - 1); else return; e.Handled = true; InvalidateVisual(); }
}

/// <summary>Réseau de points vivant, hérité de Hikari : il s'écarte du clic, rejoint la souris et respire avec les basses.</summary>
public sealed class GraphView : FrameworkElement
{
    sealed class Node { public double X, Y, Hx, Hy, Vx, Vy, R, Ph, Glow; public bool Hub; }
    readonly System.Collections.Generic.List<Node> _n = new(); readonly System.Collections.Generic.List<(int a, int b, double len)> _e = new(); double _w, _h, _t, _mx = -999, _my = -999, _tx = -999, _ty = -999; bool _in; readonly float[] _sp = new float[8]; double _bass;
    static readonly Pen[] Links = { P(12), P(23), P(38) }; static readonly Brush Dot = Ui.Frozen("#3CCDC4EB"), Hub = Ui.Frozen("#5ACDC4EB"); static Pen P(byte a) { var b = new SolidColorBrush(Color.FromArgb(a, 196, 184, 240)); b.Freeze(); var p = new Pen(b, 1); p.Freeze(); return p; }
    public GraphView() { IsHitTestVisible = false; SizeChanged += (_, e) => Fit(); }
    void Fit()
    {
        double w = ActualWidth, h = ActualHeight; if (w < 50 || h < 50) return;
        if (_n.Count > 0) { foreach (var n in _n) { n.X *= w / _w; n.Y *= h / _h; n.Hx *= w / _w; n.Hy *= h / _h; } _w = w; _h = h; return; }
        _w = w; _h = h; var r = new Random(11); int count = (int)Math.Clamp(w * h / 15000, 36, 84), hubs = Math.Max(5, count / 12);
        for (int i = 0; i < count; i++)
        {
            double x, y; if (i < hubs) { x = w * (.06 + .88 * r.NextDouble()); y = h * (.08 + .84 * r.NextDouble()); } else { var p = _n[r.Next(hubs)]; double a = r.NextDouble() * 6.283, d = 40 + r.NextDouble() * Math.Min(w, h) * .3; x = Math.Clamp(p.X + Math.Cos(a) * d, 8, w - 8); y = Math.Clamp(p.Y + Math.Sin(a) * d, 8, h - 8); }
            _n.Add(new Node { X = x, Y = y, Hx = x, Hy = y, R = i < hubs ? 3.2 + r.NextDouble() * 1.8 : 1.3 + r.NextDouble() * 1.3, Ph = r.NextDouble() * 6.283, Hub = i < hubs }); if (i == 0) continue;
            int near = 0, second = -1; double best = 1e9, next = 1e9; for (int j = 0; j < i; j++) { double d = Math.Sqrt(Math.Pow(_n[j].X - x, 2) + Math.Pow(_n[j].Y - y, 2)); if (d < best) { second = near; next = best; best = d; near = j; } else if (d < next) { next = d; second = j; } }
            _e.Add((i, near, best)); if (second >= 0 && next < 1e8 && r.NextDouble() < .35) _e.Add((i, second, next));
        }
        InvalidateVisual();
    }
    public void Mouse(Point p, bool inside) { if (!_in) { _mx = p.X; _my = p.Y; } _tx = p.X; _ty = p.Y; _in = inside; }
    public void Shock(Point p) { foreach (var n in _n) { double dx = n.X - p.X, dy = n.Y - p.Y, d = Math.Max(1, Math.Sqrt(dx * dx + dy * dy)); if (d > 240) continue; double f = (1 - d / 240) * 7; n.Vx += dx / d * f; n.Vy += dy / d * f; n.Glow = Math.Max(n.Glow, 1 - d / 240); } }
    public void Step(double dt, Engine? e)
    {
        double k = Math.Min(2.5, dt * 60); _t += dt; _mx += (_tx - _mx) * Math.Min(1, dt * 10); _my += (_ty - _my) * Math.Min(1, dt * 10); double b = 0; if (e != null) { e.Spectrum(_sp); b = Math.Max(0, (_sp[0] + _sp[1]) / 2 - .35); } _bass += (b - _bass) * Math.Min(1, dt * 9);
        foreach (var (i, j, len) in _e) { var a = _n[i]; var c = _n[j]; double dx = c.X - a.X, dy = c.Y - a.Y, d = Math.Max(1, Math.Sqrt(dx * dx + dy * dy)), f = (d - len) / d * .0026 * k; a.Vx += dx * f; a.Vy += dy * f; c.Vx -= dx * f; c.Vy -= dy * f; }
        double damp = Math.Pow(.94, k);
        foreach (var n in _n) { n.Vx += (n.Hx + Math.Cos(_t * .35 + n.Ph) * 11 - n.X) * .0011 * k; n.Vy += (n.Hy + Math.Sin(_t * .3 + n.Ph) * 11 - n.Y) * .0011 * k; n.Vx *= damp; n.Vy *= damp; n.X += n.Vx * k; n.Y += n.Vy * k; n.Glow *= Math.Pow(.96, k); }
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        if (_n.Count == 0) return; var g = new[] { new StreamGeometry(), new StreamGeometry(), new StreamGeometry() }; var c = new[] { g[0].Open(), g[1].Open(), g[2].Open() };
        void L(int q, double x1, double y1, double x2, double y2) { c[q].BeginFigure(new(x1, y1), false, false); c[q].LineTo(new(x2, y2), true, false); }
        foreach (var (i, j, _) in _e) { var a = _n[i]; var b = _n[j]; double heat = Math.Max(a.Glow, b.Glow) + _bass * (a.Hub || b.Hub ? 1.6 : .5); L(heat > .5 ? 2 : heat > .16 ? 1 : 0, a.X, a.Y, b.X, b.Y); }
        if (_in) foreach (var n in _n) { double dx = n.X - _mx, dy = n.Y - _my, d = Math.Sqrt(dx * dx + dy * dy); if (d < 150) { L(d < 60 ? 2 : d < 105 ? 1 : 0, _mx, _my, n.X, n.Y); n.Glow = Math.Max(n.Glow, .7 * (1 - d / 150)); } }
        for (int q = 0; q < 3; q++) { c[q].Close(); g[q].Freeze(); dc.DrawGeometry(null, Links[q], g[q]); } foreach (var n in _n) { double r = n.R * (1 + n.Glow * .7 + (n.Hub ? _bass * 1.3 : 0)); dc.DrawEllipse(n.Hub || n.Glow > .3 ? Hub : Dot, null, new(n.X, n.Y), r, r); }
    }
}
