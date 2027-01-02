using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Hibiki.Audio;
using Hibiki.Core;
using Touch = Hibiki.Audio.Touch;
using Zone = Hibiki.Audio.Section;

namespace Hibiki.UI;

/// <summary>Les deux ondes alignées, les mesures et les courbes. Tirer une onde déplace ce titre, mesure par mesure.</summary>
public sealed class MixPicture : FrameworkElement
{
    public const double Row = 128, Gap = 14, Band = 24;
    static readonly Brush Low = Ui.Frozen("#6A4FD0"), Mid = Ui.Frozen("#C884F5"), High = Ui.Frozen("#FFF4FF"), Box = Ui.Frozen("#14FFFFFF"), Loop = Ui.Frozen("#30FFB454"), LoopInk = Ui.Frozen("#FFC678");
    static readonly Pen Grid = Line("#1EFFFFFF", 1), Side = Line("#70FFFFFF", 1), Seam = Line("#90FFB454", 1);
    public static readonly Brush VolInk = Ui.Frozen("#FFFFFF"), BassInk = Ui.Frozen("#5FC7FF"), AirInk = Ui.Frozen("#FFD866");
    static Pen Line(string c, double w) { var p = new Pen(Ui.Frozen(c), w); p.Freeze(); return p; }
    static Pen Curve(Brush b) { var p = new Pen(b, 2) { LineJoin = PenLineJoin.Round }; p.Freeze(); return p; }
    static readonly Pen Vol = Curve(VolInk), Bass = Curve(BassInk), Air = Curve(AirInk);

    /// <summary>Largeur affichée, en secondes avant et après le passage.</summary>
    public double Before { get; private set; } = 6; public double Length { get; private set; } public double Total => Before * 2 + Length;
    byte[] _a = Array.Empty<byte>(), _b = Array.Empty<byte>(); Blend? _m; double _bar = 2, _shiftA, _shiftB; int _drag; Point _from;
    /// <summary>Un titre a été tiré de tant de secondes : vers la droite, il commence plus tôt.</summary>
    public event Action<bool, double>? Dragged;
    public MixPicture() { Height = Row * 2 + Gap + Band * 2; Cursor = Cursors.SizeWE; Focusable = false; ClipToBounds = true; }

    /// <summary>Lit les deux titres autour du passage, hors du fil de l'interface.</summary>
    public static (byte[] a, byte[] b, double before) Read(TrackData a, TrackData b, Bridge g)
    {
        const double R = TrackData.Rate; var m = g.Mix!; double len = g.Length / R, side = Math.Clamp(len * .22, 4, 8); long s = (long)(side * R), w = s * 2 + g.Length; int cols = 560; double speed = m.Hard ? 1 : m.Speed; long enter = m.To - (m.Hard ? g.Length : 0);
        var x = Dj.Relief(a, m.From - s, m.From - s + w, cols); if (m.Loop > 0)
        {
            // La boucle se voit : le début de A se répète.
            var flat = (byte[])x.Clone(); double one = m.Loop * m.Bass * cols / w, zero = s * (double)cols / w, end = zero + g.Length * (double)cols / w; for (int i = (int)Math.Ceiling(zero + one); i < end && i < cols; i++) { int from = (int)(zero + (i - zero) % one); for (int k = 0; k < 3; k++) x[i * 3 + k] = flat[from * 3 + k]; }
        }
        return (x, Dj.Relief(b, (long)(enter - s * speed), (long)(enter + (g.Length + s) * speed), cols), side);
    }
    List<(double from, double to, Zone s)> _partsA = new(), _partsB = new();
    /// <summary>Nom d'une partie du titre, en français.</summary>
    public static string Name(Part p) => p switch { Part.Intro => "Intro", Part.Verse => "Couplet", Part.Chorus => "Refrain", Part.Break => "Creux", Part.Drop => "Drop", _ => "Fin" };
    static readonly Dictionary<Part, (Brush fill, Brush ink)> Tints = new() { [Part.Intro] = Tint("#8FB7FF"), [Part.Verse] = Tint("#B9B3D6"), [Part.Chorus] = Tint("#FF8AD1"), [Part.Break] = Tint("#6FE3D2"), [Part.Drop] = Tint("#FFB454"), [Part.Outro] = Tint("#8FB7FF") };
    static (Brush, Brush) Tint(string c) => (Ui.Frozen("#3A" + c[1..]), Ui.Frozen(c));
    /// <summary>Les parties de chaque titre qui se voient ici, en secondes depuis le début du passage.</summary>
    internal (string a, string b) Parts => (string.Join(" ", _partsA.Select(x => Name(x.s.Kind))), string.Join(" ", _partsB.Select(x => Name(x.s.Kind))));
    public void Set((byte[] a, byte[] b, double before) r, Bridge g, DjInfo a, DjInfo b)
    {
        const double R = TrackData.Rate; var m = g.Mix!; double speed = m.Hard ? 1 : m.Speed, enter = m.To - (m.Hard ? g.Length : 0), side = r.before, end = g.Length / R + side;
        List<(double, double, Zone)> See(DjInfo d, Func<long, double> at) => d.Sections.Where(s => s.Sure >= .4f && at(s.To) > -side && at(s.From) < end).Select(s => (Math.Max(-side, at(s.From)), Math.Min(end, at(s.To)), s)).ToList();
        _partsA = See(a, f => (f - m.From) / R); _partsB = See(b, f => (f - enter) / R / speed); (_a, _b, Before) = r; _m = g.Mix; Length = g.Length / (double)TrackData.Rate; _bar = g.Mix!.Bass * 4 / TrackData.Rate; _shiftA = _shiftB = 0; InvalidateVisual(); }
    public double X(double t) => (t + Before) / Total * ActualWidth;

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth; if (w < 20) return; dc.DrawRectangle(Brushes.Transparent, null, new(0, 0, w, Height)); if (_m is not { } m) return;
        Strip(dc, _partsA, 0, _shiftA); Strip(dc, _partsB, Height - Band + 6, _shiftB); dc.PushTransform(new TranslateTransform(0, Band)); double Height2 = Row * 2 + Gap;
        double l = X(0), r = Math.Max(X(Length), l + 1); dc.DrawRoundedRectangle(Box, null, new(l, 0, r - l, Height2), 6, 6);
        if (!m.Hard) for (double t = _bar; t < Length - .05; t += _bar) dc.DrawLine(Grid, new(Math.Round(X(t)) + .5, 0), new(Math.Round(X(t)) + .5, Height2));
        Wave(dc, _a, 0, _shiftA, 0, m.Hard && m.Style == Moves.Cut ? l : r); Wave(dc, _b, Row + Gap, _shiftB, m.Hard ? r : l, w);
        if (m.Loop > 0)
        {
            double one = m.Loop * m.Bass / TrackData.Rate; dc.DrawRoundedRectangle(Loop, null, new(l, 0, X(one) - l, Row), 6, 6); for (double t = one; t < Length - .05; t += one) dc.DrawLine(Seam, new(X(t), 0), new(X(t), Row));
            dc.DrawText(new FormattedText("Boucle", System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(Ui.Res<FontFamily>("Font"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 12, LoopInk, VisualTreeHelper.GetDpi(this).PixelsPerDip), new(l + 8, 5));
        }
        dc.DrawLine(Side, new(l, 0), new(l, Height2)); dc.DrawLine(Side, new(r, 0), new(r, Height2));
        void Draw(Pen p, double top, Func<Levels, double> f)
        {
            var g = new StreamGeometry(); using (var c = g.Open()) { const int N = 160; for (int i = 0; i <= N; i++) { double u = i / (double)N, v = f(m.At(Math.Min(u, .99999))); var at = new Point(l + (r - l) * u, top + 6 + (Row - 12) * (1 - v)); if (i == 0) c.BeginFigure(at, false, false); else c.LineTo(at, true, true); } }
            g.Freeze(); dc.DrawGeometry(null, p, g);
        }
        if (r - l < 12) { dc.Pop(); return; } if (m.Style is Moves.Filter or Moves.Roll) Draw(Air, 0, v => v.AirA); Draw(Bass, 0, v => v.BassA); Draw(Vol, 0, v => v.VolA);
        if (!m.Hard) { Draw(Bass, Row + Gap, v => v.BassB); Draw(Vol, Row + Gap, v => v.VolB); }
        dc.Pop();
    }

    /// <summary>Couplets, refrains, drops… Une partie dont Hibiki n'est pas sûr reste pâle.</summary>
    void Strip(DrawingContext dc, List<(double from, double to, Zone s)> parts, double top, double shift)
    {
        foreach (var (from, to, s) in parts)
        {
            double x = X(from) + shift + 1, w = X(to) + shift - 1 - x; if (w < 3) continue; var (fill, ink) = Tints[s.Kind]; dc.PushOpacity(s.Sure >= .7f ? 1 : .5); dc.DrawRoundedRectangle(fill, null, new(x, top, w, Band - 6), 5, 5);
            var t = new FormattedText(Name(s.Kind), System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(Ui.Res<FontFamily>("Font"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 11.5, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            if (t.Width + 10 <= w) dc.DrawText(t, new(x + 7, top + (Band - 6 - t.Height) / 2)); dc.Pop();
        }
    }

    void Wave(DrawingContext dc, byte[] v, double top, double shift, double on, double off)
    {
        if (v.Length == 0) return; double w = ActualWidth, mid = top + Row / 2; int n = v.Length / 3; double max = 40; foreach (var x in v) max = Math.Max(max, x); var g = new Geometry[3];
        for (int k = 0; k < 3; k++)
        {
            var s = new StreamGeometry(); using (var c = s.Open())
            {
                // Chaque bande s'ajoute à la suivante : graves dehors, aigus au centre.
                double H(int i) { double z = 0; for (int b = k; b < 3; b++) z = Math.Max(z, v[i * 3 + b] * (b == 2 ? 1.5 : b == 1 ? 1.1 : 1)); return Math.Max(.8, Math.Min(1, z / max) * (Row / 2 - 10) * (k == 2 ? .6 : 1)); }
                c.BeginFigure(new(0, mid - H(0)), true, true); for (int i = 1; i < n; i++) c.LineTo(new(i * w / (n - 1), mid - H(i)), false, false); for (int i = n - 1; i >= 0; i--) c.LineTo(new(i * w / (n - 1), mid + H(i)), false, false);
            }
            s.Freeze(); g[k] = s;
        }
        void Part(double a, double b, double op) { if (b - a < .5) return; dc.PushClip(new RectangleGeometry(new(a, top, b - a, Row))); dc.PushOpacity(op); dc.PushTransform(new TranslateTransform(shift, 0)); dc.DrawGeometry(Low, null, g[0]); dc.DrawGeometry(Mid, null, g[1]); dc.DrawGeometry(High, null, g[2]); dc.Pop(); dc.Pop(); dc.Pop(); }
        Part(0, on, .2); Part(on, off, .72); Part(off, w, .2);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { if (_m == null) return; _from = e.GetPosition(this); _drag = _from.Y < Height / 2 ? 1 : 2; CaptureMouse(); e.Handled = true; }
    protected override void OnMouseMove(MouseEventArgs e) { if (_drag == 0) return; double d = e.GetPosition(this).X - _from.X; if (_drag == 1) _shiftA = d; else _shiftB = d; InvalidateVisual(); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (_drag == 0) return; int k = _drag; double d = e.GetPosition(this).X - _from.X; _drag = 0; ReleaseMouseCapture(); e.Handled = true; if (Math.Abs(d) < 4) { _shiftA = _shiftB = 0; InvalidateVisual(); } else Dragged?.Invoke(k == 1, d / ActualWidth * Total); }
    protected override void OnLostMouseCapture(MouseEventArgs e) { if (_drag == 0) return; _drag = 0; _shiftA = _shiftB = 0; InvalidateVisual(); }
}

/// <summary>Page « Enchaînement » : montre le prochain passage et permet de le retoucher.</summary>
public sealed class MixView : StackPanel
{
    static MainWindow W => MainWindow.It; static Player P => W.Player;
    readonly MixPicture _pic = new(); readonly Border _line = new() { Width = 3, CornerRadius = new(1.5), HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false, Visibility = Visibility.Collapsed }; readonly TranslateTransform _at = new();
    readonly ContentControl _headA = new() { Focusable = false }, _headB = new() { Focusable = false }, _tools = new() { Focusable = false }; readonly TextBlock _what = Ui.Text("", 14, "Ink"), _warn = Ui.Text("", 13, "Ink2"), _empty = Ui.Text("", 14, "Ink2"); readonly StackPanel _body = new();
    readonly DispatcherTimer _tick = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    readonly Button _make; Scene? _s; (DjInfo a, DjInfo b)? _i; Touch? _t; bool _dirty, _busy; int _ver; /* en cours de préparation */ Bridge? _coming;
    internal Scene? Now => _s; internal Touch? Draft => _t; internal bool Dirty => _dirty; internal bool Busy => _busy; internal MixPicture Picture => _pic;

    public MixView()
    {
        Margin = new(4, 0, 4, 30); _empty.TextWrapping = _warn.TextWrapping = _what.TextWrapping = TextWrapping.Wrap; _make = Ui.Pill("Créer un enchaînement", Make); _make.HorizontalAlignment = HorizontalAlignment.Left; _make.Margin = new(0, 14, 0, 0); _make.Visibility = Visibility.Collapsed; Children.Add(_empty); Children.Add(_make); Children.Add(_body);
        var stage = new Grid { Margin = new(0, 10, 0, 10) }; stage.Children.Add(_pic); _line.Background = Ui.Frozen("#8CFFC1"); _line.RenderTransform = _at; stage.Children.Add(_line);
        var frame = new Border { CornerRadius = new(14), Background = Ui.Frozen("#40000000"), Child = stage }; AutomationProperties.SetName(_pic, "Ondes des deux titres"); _pic.ToolTip = "Tire une onde vers la gauche ou la droite pour déplacer ce titre, mesure par mesure";
        _headA.Margin = new(0, 0, 0, 10); _headB.Margin = new(0, 10, 0, 0); _what.Margin = new(0, 14, 0, 0); _warn.Margin = new(0, 4, 0, 0); _tools.Margin = new(0, 14, 0, 0); foreach (UIElement e in new UIElement[] { _headA, frame, _headB, Legend(), _what, _warn, _tools }) _body.Children.Add(e);
        _pic.Dragged += (a, sec) => Move(a, -sec * TrackData.Rate); _tick.Tick += (_, _) => Tick(); void Changed() => Look();
        Loaded += (_, _) => { P.QueueChanged -= Changed; P.QueueChanged += Changed; P.TrackChanged -= Changed; P.TrackChanged += Changed; P.TrialChanged -= Tools; P.TrialChanged += Tools; _tick.Start(); Look(); };
        Unloaded += (_, _) => { P.QueueChanged -= Changed; P.TrackChanged -= Changed; P.TrialChanged -= Tools; _tick.Stop(); P.StopTrial(); };
    }

    static FrameworkElement Legend()
    {
        var w = new WrapPanel { Margin = new(0, 12, 0, 0) }; foreach (var (t, b) in new[] { ("Volume", MixPicture.VolInk), ("Basses", MixPicture.BassInk), ("Filtre", MixPicture.AirInk) })
        { var s = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 0, 18, 0) }; s.Children.Add(new Border { Width = 16, Height = 3, CornerRadius = new(1.5), Background = b, Margin = new(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center }); s.Children.Add(Ui.Text(t, 12.5, "Ink2")); w.Children.Add(s); } w.Children.Add(Ui.Text("Nom de partie pâle : Hibiki n'en est pas sûr", 12.5, "Ink2")); return w;
    }

    static FrameworkElement Head(Track t, DjInfo i, Tone? other)
    {
        var g = new Grid(); g.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new()); g.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); var art = Covers.Image(t.Thumb, 46, 9, 120); g.Children.Add(art);
        var s = new StackPanel { Margin = new(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center }; s.Children.Add(Ui.Text(t.Title, 15, "Ink", FontWeights.SemiBold)); s.Children.Add(Ui.Text(t.Artist, 13, "Ink2")); Grid.SetColumn(s, 1); g.Children.Add(s);
        var r = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; if (i.Bpm > 0) { var b = Ui.Text($"{i.Bpm:0} bpm", 13, "Ink2"); b.VerticalAlignment = VerticalAlignment.Center; r.Children.Add(b); }
        if (i.Key.Code != "")
        {
            // Une couleur par tonalité : deux teintes proches vont bien ensemble.
            var c = Hue((i.Key.Number - 1) * 30, i.Key.Minor ? .55 : .75); var k = new Border { CornerRadius = new(7), Background = new SolidColorBrush(c), Padding = new(8, 2, 8, 3), Margin = new(10, 0, 0, 0), Child = new TextBlock { Text = i.Key.Code, FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Ui.Frozen("#17101F") }, ToolTip = i.Key.Name + (other != null && i.Key.With(other) > .1 ? ", proche de l'autre titre" : "") }; AutomationProperties.SetName(k, "Tonalité " + i.Key.Name); r.Children.Add(k);
        }
        Grid.SetColumn(r, 2); g.Children.Add(r); return g;
    }
    static Color Hue(double h, double s) { double F(double n) { double k = (n + h / 30) % 12, l = .74, a = s * Math.Min(l, 1 - l); return l - a * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1)); } return Color.FromRgb((byte)(F(0) * 255), (byte)(F(8) * 255), (byte)(F(4) * 255)); }

    /// <summary>Suit l'enchaînement du lecteur, sauf pendant une retouche.</summary>
    void Look()
    {
        var s = P.Shown; if (_dirty && _s != null && P.Current?.Id == _s.A.Id) return; if (_dirty) { _dirty = false; _ver++; _coming = null; _busy = false; P.StopTrial(); }
        if (s == null) { if (_s != null && P.Current?.Id == _s.A.Id && P.Store.Settings.Dj && !P.Settled) return; _s = null; _body.Visibility = Visibility.Collapsed; _empty.Visibility = Visibility.Visible; _empty.Text = !P.Store.Settings.Dj ? "Allume le mode DJ dans la file pour voir comment les titres s'enchaînent." : P.Current == null ? "Lance un titre : son enchaînement avec le suivant apparaîtra ici." : P.Settled ? "Hibiki prévoit un simple fondu vers le titre suivant." : "Hibiki prépare l'enchaînement avec le titre suivant…"; _make.Visibility = P.Store.Settings.Dj && P.Settled && P.Current != null && P.Index + 1 < P.Queue.Count ? Visibility.Visible : Visibility.Collapsed; return; }
        if (_s != null && ReferenceEquals(s.G, _s.G) || ReferenceEquals(s.G, _coming)) return; var m = s.G.Mix; if (m == null) return; _t = P.Kept(s.A, s.B) ?? new(m.From, m.To, m.Beats, m.Style, m.Extra); _ = Show(s);
    }

    async Task Show(Scene s)
    {
        int v = ++_ver; _coming = s.G; try
        {
            if (await P.Infos(s.A, s.B) is not { } i) return; var a = await P.Cache.Open(s.A); var b = await P.Cache.Open(s.B); if (!a.Complete || !b.Complete || v != _ver) return; var r = await Task.Run(() => MixPicture.Read(a, b, s.G)); if (v != _ver) return;
            bool first = _s == null; _s = s; _i = i; _busy = false; _pic.Set(r, s.G, i.a, i.b); _headA.Content = Head(s.A, i.a, null); _headB.Content = Head(s.B, i.b, i.a.Key); _empty.Visibility = _make.Visibility = Visibility.Collapsed; _body.Visibility = Visibility.Visible; if (first) Ui.Fade(_body, 1, 240, 0); var m = s.G.Mix!;
            static string At(long f) => $"{f / TrackData.Rate / 60}:{f / TrackData.Rate % 60:00}"; var extra = new List<string>(); if (m.Loop > 0) extra.Add("boucle"); if ((m.Extra & Extra.Echo) != 0) extra.Add("écho");
            _what.Text = $"{Player.Name(m.Style)}{(extra.Count > 0 ? " avec " + string.Join(" et ", extra) : "")}{(m.Hard ? "" : $", {m.Seconds:0} secondes")}. Le premier titre s'arrête à {At(m.From + (m.Hard ? 0 : (long)m.Frames))}, le suivant commence à {At(m.To)}.{Why(s.G, i.a, i.b)}";
            _warn.Text = s.G.Tight ? "" : "Les batteries ne tombent pas bien ensemble ici. Essaie une autre durée, ou déplace un des deux titres."; _warn.Visibility = s.G.Tight ? Visibility.Collapsed : Visibility.Visible; Tools();
        }
        catch (Exception e) { Log.Write("Vue de l'enchaînement", e); }
        finally { if (v == _ver) _coming = null; }
    }

    /// <summary>Dit ce que le passage respecte dans la construction des titres, seulement quand Hibiki en est sûr.</summary>
    static string Why(Bridge g, DjInfo a, DjInfo b)
    {
        const double R = TrackData.Rate; var m = g.Mix!; var o = new List<string>(); var end = a.Sections.Where(x => x.Sure >= .7f && x.Kind is (Part.Chorus or Part.Drop) && m.From >= x.To - .12 * R && m.From < x.To + 4 * R).FirstOrDefault(); if (end != null) o.Add(end.Kind == Part.Drop ? "il part à la fin du drop" : "il part à la fin du refrain");
        double full = m.To + (m.Hard ? 0 : m.Frames * m.Speed); var next = b.Sections.FirstOrDefault(x => x.Sure >= .7f && x.Kind is (Part.Chorus or Part.Drop) && Math.Abs(x.From - full) < 1.5 * R); if (next != null) o.Add(next.Kind == Part.Drop ? "l'autre arrive sur son drop" : "l'autre arrive sur son refrain"); if (o.Count == 0) return ""; var t = string.Join(", ", o); return " " + char.ToUpper(t[0]) + t[1..] + ".";
    }

    // ---- retouche ----

    async void Make()
    {
        _make.IsEnabled = false; try { if (await P.Draft() is { } s && _s == null) { var m = s.G.Mix!; _t = new(m.From, m.To, m.Beats, m.Style, m.Extra); _dirty = true; await Show(s); } else W.Say("Ces deux titres ne peuvent pas être préparés pour l'instant"); } catch (Exception e) { Log.Write("Nouvel enchaînement", e); } finally { _make.IsEnabled = true; }
    }

    void Move(bool a, double frames)
    {
        if (_t is not { } t || _i is not { } i || _s?.G.Mix is not { } m) return; double bar = a ? Dj.BarAt(i.a, m.From) : Dj.BarAt(i.b, m.To), n = Math.Round(frames / bar); if (n == 0) n = Math.Sign(frames); Edit(t with { From = m.From + (a ? (long)(n * bar) : 0), To = m.To + (a ? 0 : (long)(n * bar)) });
    }
    internal async void Edit(Touch t)
    {
        if (_s is not { } s) return; P.StopTrial(); if (t.From < 0) t = t with { From = 0 }; if (t.To < 0) t = t with { To = 0 }; int v = ++_ver; _coming = null; _t = t; _dirty = _busy = true; Tools();
        Bridge? g = null; try { g = await P.Build(s.A, s.B, t); } catch (Exception e) { Log.Write("Retouche", e); } if (v != _ver) return;
        if (g?.Mix == null) { _busy = false; W.Say("Cet enchaînement n'est pas possible entre ces deux titres"); var m = s.G.Mix!; _t = new(m.From, m.To, m.Beats, m.Style, m.Extra); Tools(); return; }
        _t = t with { From = g.Mix.From, To = g.Mix.To }; await Show(s with { G = g });
    }

    void Tools()
    {
        if (_s is not { } s || _t is not { } t || _i is not { } i) return; bool can = Dj.CanMix(i.a, i.b, t), hard = t.Style is not (Moves.Mix or Moves.Filter), kept = P.Kept(s.A, s.B) != null, mine = P.Current?.Id == s.A.Id; var all = new StackPanel(); if (!mine) { _tools.Content = null; return; }
        Button B(string text, string help, bool on, Action click, bool enabled = true) { var b = new Button { Content = text, ToolTip = help, Style = Ui.Res<Style>(on ? "PrimaryBtn" : "PillBtn"), Margin = new(0, 0, 8, 8), IsEnabled = enabled }; AutomationProperties.SetHelpText(b, help); AutomationProperties.SetItemStatus(b, on ? "Activé" : "Désactivé"); ToolTipService.SetShowOnDisabled(b, true); b.Click += (_, _) => click(); return b; }
        void Row(string name, params Button[] l) { var g = new Grid { Margin = new(0, 0, 0, 6) }; g.ColumnDefinitions.Add(new() { Width = new(112) }); g.ColumnDefinitions.Add(new()); var k = Ui.Text(name, 13.5, "Ink2"); k.Margin = new(0, 10, 0, 0); g.Children.Add(k); var w = new WrapPanel(); foreach (var b in l) w.Children.Add(b); Grid.SetColumn(w, 1); g.Children.Add(w); all.Children.Add(g); }
        const string Far = "Les tempos de ces deux titres sont trop différents pour jouer ensemble";
        Row("Geste", new[] { Moves.Mix, Moves.Filter, Moves.Cut, Moves.Echo, Moves.Roll, Moves.Brake }.Select(m => { bool soft = m is Moves.Mix or Moves.Filter, ok = !soft || can; return B(Player.Name(m), ok ? Player.Help(m) : Far, t.Style == m, () => Edit(t with { Style = m, Beats = soft && t.Beats < 8 ? 32 : t.Beats, Extra = soft ? t.Extra : Extra.None }), ok); }).ToArray());
        if (!hard)
        {
            Row("Durée", new[] { 8, 16, 32, 64 }.Select(n => B($"{n / 4} mesures", $"Environ {n * (_s.G.Mix?.Bass ?? 24000) / TrackData.Rate:0} secondes", t.Beats == n, () => Edit(t with { Beats = n }))).ToArray());
            Row("En plus", B("Boucle longue", "Le premier titre tourne en boucle pendant que l'autre monte", (t.Extra & Extra.Loop) != 0, () => Edit(t with { Extra = t.Extra ^ Extra.Loop }), t.Beats > 8 || (t.Extra & Extra.Loop) != 0), B("Écho à la fin", "Le premier titre s'arrête net et rebondit", (t.Extra & Extra.Echo) != 0, () => Edit(t with { Extra = t.Extra ^ Extra.Echo })));
        }
        Button Step(bool a, int n) => B(n < 0 ? "Plus tôt" : "Plus tard", (a ? "Le premier titre s'arrête " : "Le suivant commence ") + "une mesure " + (n < 0 ? "plus tôt" : "plus tard"), false, () => Move(a, n)); Row("Arrêt", Step(true, -1), Step(true, 1)); Row("Départ", Step(false, -1), Step(false, 1));
        var end = new WrapPanel { Margin = new(0, 0, 0, 10) }; bool trial = P.Trial != null; end.Children.Add(B(trial ? "Arrêter l'écoute" : "Écouter", "Joue le passage, à partir de 6 secondes avant", !trial && !_dirty, async () => { if (P.Trial != null) P.StopTrial(); else if (_s is { } x && !await P.Try(x)) W.Say("L'écoute n'a pas pu démarrer"); }, !_busy || trial));
        if (_dirty) { end.Children.Add(B("Garder", "Hibiki refera cet enchaînement chaque fois que ces deux titres se suivent", true, Save, !_busy)); end.Children.Add(B("Annuler", "Oublie cette retouche", false, () => Reset(false))); } else if (kept) end.Children.Add(B("Revenir au choix de Hibiki", "Efface ta version pour ces deux titres", false, () => Reset(true))); all.Children.Insert(0, end);
        if (_busy) { var w = Ui.Text("Préparation…", 13, "Ink2"); w.Margin = new(6, 11, 0, 0); end.Children.Add(w); } _tools.Content = all;
    }
    internal void Save() { if (_s is not { } s || _t is not { } t) return; P.StopTrial(); _dirty = false; P.Keep(s.A, s.B, t); W.Say("Enchaînement gardé pour ces deux titres"); Tools(); }
    internal void Reset(bool forget) { if (_s is not { } s) return; P.StopTrial(); _dirty = _busy = false; _ver++; _coming = null; if (forget) P.Forget(s.A, s.B); _s = null; Look(); }

    void Tick()
    {
        if (_s is not { } s) { if (P.Shown != null) Look(); return; } double? t = P.Trial is { } e ? Player.Clock(e, s.G) : Player.Clock(P.Engine, s.G); if (P.Trial == null && !_dirty && P.Shown is { } n && !ReferenceEquals(n.G, s.G)) Look();
        bool on = t is { } x && x >= -_pic.Before && x <= _pic.Length + _pic.Before && _pic.ActualWidth > 0; _line.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (on) _at.X = _pic.X(t!.Value) - 1.5;
    }
}
