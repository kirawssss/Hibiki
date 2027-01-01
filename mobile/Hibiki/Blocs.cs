using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Hibiki.Core;
using Track = Hibiki.Core.Track;

namespace Hibiki.UI;

// Ce qu'une page peut contenir.
public sealed record Big(string Text, params (string glyph, string name, Action act)[] Actions);
public sealed record Head(string Text, string? More = null, Action? Act = null);
public sealed record Row(Track T, List<Track> List, int Index, Playlist? Own = null, bool Num = false, bool Free = false);
public sealed record Hero(CardKind Kind, string Title, string Sub, string? Thumb, string Glyph, List<Track> Tracks, Card? Card = null, Playlist? Own = null, string? OfflineKey = null);
public sealed record Note(string Title, string Sub, string? Button = null, Action? Act = null);
public sealed record Bones(bool List);
public sealed record Chips(List<string> Items, Action<string> Pick);
public sealed record Moods(List<(string name, string q, string a, string b)> Items);
public sealed record Any(Func<Control> Make);

/// <summary>Page défilante : seuls les éléments visibles existent vraiment.</summary>
public sealed class Page : DockPanel
{
    public string Key { get; } public Func<List<object>>? Rebuild; readonly ItemsControl _l = new() { ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel { CacheLength = .6 }) }; readonly ScrollViewer _s = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden }; readonly Border _head = new();
    public Page(string key, Control? header = null)
    {
        Key = key; _l.ItemTemplate = new FuncDataTemplate<object>((x, _) => x == null ? new Panel() : Blocs.Make(x), false); _s.Content = _l; if (header != null) { _head.Child = header; SetDock(_head, Dock.Top); Children.Add(_head); } Children.Add(_s);
    }
    /// <summary>L'en-tête reste en place ; sans en-tête, la liste passe sous la barre d'état.</summary>
    public void Pad(Thickness t) { bool h = _head.Child != null; _head.Padding = new(0, t.Top, 0, 0); _l.Margin = new(0, h ? 0 : t.Top, 0, t.Bottom); }
    public void Set(List<object> items, bool enter = true) { _l.ItemsSource = items; if (enter) Ui.Enter(_l, 14, 300); }
    public void ToTop() => _s.Offset = default;
}

public static class Blocs
{
    const double Side = 18;
    static Shell W => Shell.It;

    public static Control Make(object x) => x switch
    {
        Big b => MakeBig(b), Head h => MakeHead(h), Row r => new RowView(r), Hero h => MakeHero(h), Shelf s => MakeShelf(s), Note n => MakeNote(n), Bones b => MakeBones(b.List), Chips c => MakeChips(c), Moods m => MakeMoods(m), Any a => a.Make(), _ => new Panel()
    };

    static Control MakeBig(Big b)
    {
        var right = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var (g, n, a) in b.Actions) right.Children.Add(Ui.Icon(g, n, a)); return Ui.Cols("*,Auto", Ui.Text(b.Text, 30, null, FontWeight.Bold), right).M(Side, 10, 8, 10);
    }
    static Control MakeHead(Head h)
    {
        var g = Ui.Cols("*,Auto", Ui.Text(h.Text, 20, null, FontWeight.Bold)).M(Side, 24, 8, 8); if (h.More != null) g.Children.Add(new Press(Ui.Text(h.More, 14, Ui.Accent, FontWeight.SemiBold), h.Act) { Padding = new(10, 8) }.At(1)); return g;
    }

    static Control MakeShelf(Shelf s)
    {
        bool round = s.Cards.Count > 0 && s.Cards.All(c => c.Kind == CardKind.Artist); double size = round ? 118 : 146;
        var l = new ItemsControl { ItemsSource = s.Cards, ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel { Orientation = Orientation.Horizontal, CacheLength = .5 }), ItemTemplate = new FuncDataTemplate<Card>((c, _) => c == null ? new Panel() : MakeCard(c, size), false), Margin = new(Side - 6, 0, Side - 6, 0) };
        return Ui.Stack(0, MakeHead(new Head(s.Title)), new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = l, Height = size + (round ? 42 : 60) });
    }
    public static Press MakeCard(Card c, double size)
    {
        bool round = c.Kind == CardKind.Artist; var t = Ui.Text(c.Title, 14, null, FontWeight.SemiBold); var s = Ui.Text(c.Subtitle, 12.5, Ui.Ink3); if (round) t.TextAlignment = s.TextAlignment = TextAlignment.Center;
        var own = c.Own; var b = Ui.Stack(3, new Cover(c.Thumb ?? own?.Tracks.FirstOrDefault()?.Thumb, size, round ? size / 2 : 14, 300, c.Id == "liked" ? Ico.HeartFill : c.Id == "top" ? Ico.StarFill : Ico.Music).M(0, 0, 0, 5), t); if (!round) b.Children.Add(s); b.Width = size;
        return new Press(b, () => { if (c.Kind == CardKind.Song) W.PlayCard(c); else W.OpenCard(c); }) { Margin = new(6, 0), Hold = c.Track != null ? () => Sheets.Track(c.Track) : own != null ? () => Sheets.List(own) : null };
    }
    public static Control Grid2(List<Card> cards)
    {
        var g = new UniformGrid { Columns = 2, Margin = new(Side - 6, 0) }; g.SizeChanged += (_, e) => g.Columns = Math.Max(2, (int)(e.NewSize.Width / 170));
        foreach (var c in cards) { var v = MakeCard(c, 146); v.Margin = new(6, 0, 6, 18); ((StackPanel)v.Child!).Width = double.NaN; var cv = (Cover)((StackPanel)v.Child!).Children[0]; cv.Width = cv.Height = double.NaN; cv.SizeChanged += (_, e) => cv.Height = e.NewSize.Width; g.Children.Add(v); } return g;
    }

    static Control MakeHero(Hero h)
    {
        bool round = h.Kind == CardKind.Artist; var s = new StackPanel { Margin = new(Side, 4, Side, 10), Spacing = 6 }; s.Children.Add(new Cover(h.Thumb ?? h.Own?.Tracks.FirstOrDefault()?.Thumb, 212, round ? 106 : 22, 600, h.Glyph) { HorizontalAlignment = HorizontalAlignment.Center, BoxShadow = BoxShadows.Parse("0 18 46 0 #70000000") }.M(0, 0, 0, 14));
        var t = Ui.Text(h.Title, 25, null, FontWeight.Bold, true); t.TextAlignment = TextAlignment.Center; t.MaxLines = 3; s.Children.Add(t); var u = Ui.Text(h.Sub, 14, Ui.Ink2, wrap: true); u.TextAlignment = TextAlignment.Center; u.MaxLines = 3; if (h.Sub.Length > 0) s.Children.Add(u);
        var a = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 10, 0, 0) };
        if (h.Tracks.Count > 0)
        {
            a.Children.Add(Ui.Pill("Lecture", () => Hub.Player.Play(h.Tracks, 0, false), true, Ico.Play)); a.Children.Add(Ui.Icon(Ico.Shuffle, "Lecture aléatoire", () => Hub.Player.Play(h.Tracks, -1, true))); string? key = h.OfflineKey ?? h.Own?.Id ?? h.Card?.Id;
            if (key != null && !round) { bool on = Hub.Offline.IsSynced(key); var d = Ui.Icon(on ? Ico.Done : Ico.Download, on ? "Retirer des téléchargements" : "Télécharger", () => W.ToggleOffline(h, key)); if (on) { d.Background = Ui.AccentSoft; ((Glyph)d.Child!).Fill = Ui.Accent; } a.Children.Add(d); }
        }
        if (h.Card is { } k && h.Kind != CardKind.Local) { bool kept = W.IsSaved(k.Id); var b = Ui.Icon(kept ? Ico.HeartFill : Ico.Heart, kept ? "Retirer de la bibliothèque" : "Ajouter à la bibliothèque", () => { }); b.Tapped += (_, _) => { bool now = W.ToggleSaved(k, h); var g = (Glyph)b.Child!; g.Data = now ? Ico.HeartFill : Ico.Heart; g.Fill = now ? Ui.Accent : Ui.Ink; }; if (kept) ((Glyph)b.Child!).Fill = Ui.Accent; a.Children.Add(b); }
        if (h.Own is { } own) a.Children.Add(Ui.Icon(Ico.More, "Options de la playlist", () => Sheets.List(own))); s.Children.Add(a); return s;
    }

    static Control MakeNote(Note n)
    {
        var s = Ui.Stack(8, Ui.Text(n.Title, 18, null, FontWeight.Bold, true), Ui.Text(n.Sub, 14.5, Ui.Ink2, wrap: true)); if (n.Button != null) s.Children.Add(Ui.Pill(n.Button, () => n.Act?.Invoke(), true).M(0, 8)); return new Border { Child = s, Background = Ui.Soft, CornerRadius = new(20), Padding = new(20), Margin = new(Side, 14) };
    }
    static Control MakeBones(bool list)
    {
        var s = new StackPanel { Margin = new(Side, 12), Spacing = 12 }; Border B(double w, double h, double r = 10) => new() { Width = w, Height = h, CornerRadius = new(r), Background = Ui.Soft, HorizontalAlignment = HorizontalAlignment.Left };
        for (int i = 0; i < (list ? 8 : 3); i++) s.Children.Add(list ? Ui.Cols("60,*", B(48, 48), Ui.Stack(8, B(180 - i * 9, 13, 6), B(110, 11, 5)).M(0, 8)) : Ui.Stack(12, B(160, 18, 8).M(0, 12), Ui.Cols("158,158,158", B(146, 146, 14), B(146, 146, 14), B(146, 146, 14))));
        if (Ui.Motion) { var a = new Avalonia.Animation.Animation { Duration = TimeSpan.FromSeconds(1.1), IterationCount = Avalonia.Animation.IterationCount.Infinite, PlaybackDirection = Avalonia.Animation.PlaybackDirection.Alternate, Children = { F(0, 1), F(1, .45) } }; var stop = new System.Threading.CancellationTokenSource(); s.AttachedToVisualTree += (_, _) => _ = a.RunAsync(s, stop.Token); s.DetachedFromVisualTree += (_, _) => stop.Cancel(); } return s;
        static Avalonia.Animation.KeyFrame F(double c, double o) => new() { Cue = new(c), Setters = { new Avalonia.Styling.Setter(Visual.OpacityProperty, o) } };
    }
    static Control MakeChips(Chips c)
    {
        var w = new WrapPanel { Margin = new(Side - 4, 4) }; foreach (var x in c.Items) w.Children.Add(new Press(Ui.Text(x, 14, Ui.Ink2), () => c.Pick(x)) { Background = Ui.Soft, CornerRadius = new(18), Padding = new(14, 9), Margin = new(4) }); return w;
    }
    static Control MakeMoods(Moods m)
    {
        var g = new UniformGrid { Columns = 2, Margin = new(Side - 5, 0) }; foreach (var (n, q, a, b) in m.Items) g.Children.Add(new Press(new TextBlock { Text = n, FontSize = 16, FontWeight = FontWeight.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(14, 12) }, () => W.GoMood(n, q)) { Height = 78, CornerRadius = new(16), Margin = new(5), Background = new LinearGradientBrush { StartPoint = RelativePoint.TopLeft, EndPoint = RelativePoint.BottomRight, GradientStops = { new(Color.Parse(a), 0), new(Color.Parse(b), 1) } } }); return g;
    }
}

/// <summary>Un titre dans une liste. Toucher = lire, appui long ou ⋮ = options.</summary>
public sealed class RowView : Press
{
    readonly Row _r; readonly TextBlock _t; readonly Glyph _mark;
    public RowView(Row r) : base(null, () => Shell.It.PlayRow(r), .98)
    {
        _r = r; Padding = new(18, 7, 6, 7); CornerRadius = new(14); var t = r.T; Hold = () => Sheets.Track(t, r); Avalonia.Automation.AutomationProperties.SetName(this, $"{t.Title}, {t.Artist}");
        Control left = r.Num ? new TextBlock { Text = (r.Index + 1).ToString(), Width = 32, FontSize = 15, Foreground = Ui.Ink3, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center } : new Cover(t.Thumb, 48, 10);
        _t = Ui.Text(t.Title, 15.5, null, FontWeight.Medium); _mark = new Glyph(Ico.Done, 14, Ui.Accent) { Margin = new(0, 0, 5, 0) }; var sub = Ui.Cols("Auto,*", _mark, Ui.Text(t.Artist + (t.Seconds > 0 ? "  •  " + Core.Track.Time(t.Seconds) : ""), 13, Ui.Ink3)); var mid = Ui.Stack(3, _t, sub).M(14, 0, 4, 0); mid.VerticalAlignment = VerticalAlignment.Center;
        var right = new StackPanel { Orientation = Orientation.Horizontal }; if (t.Fresh) right.Children.Add(new Glyph(Ico.Star, 17, Ui.Accent)); right.Children.Add(Ui.Icon(Ico.More, "Options de " + t.Title, () => Sheets.Track(t, r), 20, 44, Ui.Ink3)); Child = Ui.Cols("Auto,*,Auto", left, mid, right); Paint();
    }
    void Paint() { bool on = Hub.Player.Current?.Id == _r.T.Id; _t.Foreground = on ? Ui.Accent : Ui.Ink; _mark.IsVisible = Hub.Offline.Of(_r.T.Id) == Saved.Yes; Opacity = Hub.Player.Usable(_r.T) ? 1 : .4; }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); Hub.Player.TrackChanged += Paint; Hub.Offline.Changed += Paint; Paint(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); Hub.Player.TrackChanged -= Paint; Hub.Offline.Changed -= Paint; }
}

/// <summary>Barre de lecture en forme d'onde, à faire glisser du doigt.</summary>
public sealed class WaveBar : Control
{
    byte[]? _wave; Geometry? _geo; double _w, _pos, _dur, _buf = 1, _drawn = -1; double? _drag; public event Action<double>? Seeked; public event Action<double?>? Hovering;
    public WaveBar() { Height = 48; }
    public void Cancel() { if (_drag == null) return; _drag = null; Hovering?.Invoke(null); InvalidateVisual(); }
    public void Update(double pos, double dur, double buf, byte[]? wave)
    {
        if (!ReferenceEquals(wave, _wave)) { _wave = wave; _geo = null; _drawn = -1; } _pos = pos; _dur = dur; double x = dur > 0 ? pos / dur * Bounds.Width : 0; if (_drag != null || (Math.Abs(x - _drawn) < .5 && Math.Abs(buf - _buf) < .01)) return; _buf = buf; InvalidateVisual();
    }
    Geometry Build()
    {
        double w = Bounds.Width, h = Bounds.Height - 8, step = 5, bw = 3; int n = Math.Max(1, (int)(w / step)); var g = new StreamGeometry(); using var c = g.Open();
        for (int i = 0; i < n; i++)
        {
            double v = 0; if (_wave is { Length: > 0 } wv) for (int k = i * wv.Length / n, e = Math.Max(k + 1, (i + 1) * wv.Length / n); k < e; k++) v = Math.Max(v, wv[k] / 255.0);
            double bh = Math.Max(4, 4 + (h - 8) * v), x = i * step, y = 4 + (h - bh) / 2, r = bw / 2; c.BeginFigure(new(x, y + r), true); c.ArcTo(new(x + bw, y + r), new(r, r), 0, false, SweepDirection.Clockwise); c.LineTo(new(x + bw, y + bh - r)); c.ArcTo(new(x, y + bh - r), new(r, r), 0, false, SweepDirection.Clockwise); c.EndFigure(true);
        }
        _w = w; return g;
    }
    static readonly IBrush Rest = Ui.B("#4CFFFFFF"), Far = Ui.B("#24FFFFFF");
    public override void Render(DrawingContext dc)
    {
        double w = Bounds.Width, h = Bounds.Height; if (w < 10) return; dc.FillRectangle(Brushes.Transparent, new(0, 0, w, h)); if (_geo == null || _w != w) _geo = Build(); double x = _drag ?? (_dur > 0 ? Math.Clamp(_pos / _dur, 0, 1) * w : 0), b = Math.Max(x, _buf * w); _drawn = x;
        void Part(double a, double z, IBrush br) { if (z > a) using (dc.PushClip(new Rect(a, 0, z - a, h))) dc.DrawGeometry(br, null, _geo); } Part(0, x, Ui.Accent); Part(x, b, Rest); Part(b, w, Far); if (_drag != null) dc.DrawRectangle(Ui.Ink, null, new RoundedRect(new Rect(Math.Clamp(x - 1.5, 0, w - 3), 0, 3, h), 1.5));
    }
    void Aim(PointerEventArgs e) { _drag = Math.Clamp(e.GetPosition(this).X, 0, Bounds.Width); Hovering?.Invoke(_drag / Bounds.Width * _dur); InvalidateVisual(); }
    protected override void OnPointerPressed(PointerPressedEventArgs e) { if (_dur <= 0) return; e.Pointer.Capture(this); e.PreventGestureRecognition(); Aim(e); e.Handled = true; }
    protected override void OnPointerMoved(PointerEventArgs e) { if (_drag != null) { Aim(e); e.Handled = true; } }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { if (_drag is not { } x) return; _drag = null; _pos = x / Bounds.Width * _dur; e.Pointer.Capture(null); Hovering?.Invoke(null); Seeked?.Invoke(_pos); InvalidateVisual(); e.Handled = true; }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => Cancel();
}

/// <summary>Fond : deux lueurs aux couleurs de la pochette, qui se fondent d'un titre à l'autre.</summary>
public sealed class Backdrop : Control
{
    Color _a = Images.Plain.a, _b = Images.Plain.b; Action? _stop; public double Force = .34;
    public void To(Color a, Color b) { var (a0, b0) = (_a, _b); _stop?.Invoke(); _stop = Ui.Tween(this, 900, k => { _a = Mix(a0, a, k); _b = Mix(b0, b, k); InvalidateVisual(); }); }
    public static Color Mix(Color x, Color y, double k) => Color.FromRgb((byte)(x.R + (y.R - x.R) * k), (byte)(x.G + (y.G - x.G) * k), (byte)(x.B + (y.B - x.B) * k));
    public override void Render(DrawingContext c)
    {
        var r = new Rect(Bounds.Size); c.FillRectangle(Ui.Dark, r);
        void Glow(Color k, double x, double y, double size, double o) => c.FillRectangle(new RadialGradientBrush { Center = new(x, y, RelativeUnit.Relative), GradientOrigin = new(x, y, RelativeUnit.Relative), RadiusX = new(size, RelativeUnit.Relative), RadiusY = new(size * .62, RelativeUnit.Relative), GradientStops = { new(Color.FromArgb((byte)(o * 255), k.R, k.G, k.B), 0), new(Color.FromArgb((byte)(o * 90), k.R, k.G, k.B), .5), new(Color.FromArgb(0, k.R, k.G, k.B), 1) } }, r);
        Glow(_a, .1, .02, 1.1, Force); Glow(_b, 1, .38, .9, Force * .55);
    }
}
