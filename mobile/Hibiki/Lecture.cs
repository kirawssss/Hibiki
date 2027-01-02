using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Hibiki.Core;
using Track = Hibiki.Core.Track;

namespace Hibiki.UI;

/// <summary>Suit un glissement du doigt sur un axe, puis annonce s'il était assez long ou assez rapide.</summary>
public sealed class Swipe
{
    Point _from; DateTime _at; bool _on, _taken; readonly bool _horizontal;
    public Swipe(Control c, bool horizontal, Action<double> move, Action<double, bool> end, Func<bool>? may = null)
    {
        _horizontal = horizontal;
        c.AddHandler(InputElement.PointerPressedEvent, (_, e) => { _on = may?.Invoke() ?? true; _taken = false; _from = e.GetPosition(Shell.It); _at = DateTime.Now; }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        c.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (!_on || e.Handled) return; var d = e.GetPosition(Shell.It) - _from; double main = _horizontal ? d.X : d.Y, other = _horizontal ? d.Y : d.X;
            if (!_taken) { if (Math.Abs(other) > 12 && Math.Abs(other) > Math.Abs(main)) { _on = false; return; } if (Math.Abs(main) < 10) return; _taken = true; e.Pointer.Capture(c); e.PreventGestureRecognition(); } move(main); e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, true);
        void Stop(Point p, bool cancel) { if (!_on) return; _on = false; if (!_taken) return; var d = p - _from; double main = _horizontal ? d.X : d.Y, speed = main / Math.Max(1, (DateTime.Now - _at).TotalMilliseconds); end(main, !cancel && (Math.Abs(main) > 110 || Math.Abs(speed) > .45)); }
        c.AddHandler(InputElement.PointerReleasedEvent, (_, e) => { bool t = _taken; Stop(e.GetPosition(Shell.It), false); if (t) { e.Pointer.Capture(null); e.Handled = true; } }, Avalonia.Interactivity.RoutingStrategies.Bubble, true);
        c.PointerCaptureLost += (_, _) => Stop(_from, true);
    }
}

/// <summary>Barre du bas : titre en cours. Toucher ou glisser vers le haut ouvre la lecture, glisser sur le côté change de titre.</summary>
public sealed class MiniPlayer : Panel
{
    static Player P => Hub.Player; readonly Cover _c = new(null, 44, 9, 160); readonly TextBlock _t = Ui.Text("", 15, null, FontWeight.SemiBold), _a = Ui.Text("", 13, Ui.Ink2); readonly Press _play; readonly Border _bar = new() { Height = 2.5, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new(1.5), Background = Ui.Accent, RenderTransformOrigin = new(0, 0, RelativeUnit.Relative) }; readonly ScaleTransform _s = new(0, 1); readonly TranslateTransform _x = new();
    public MiniPlayer()
    {
        IsVisible = false; Margin = new(10, 22, 10, 4); _bar.RenderTransform = _s; _bar.Margin = new(12, 0); _play = Ui.Icon(Ico.Play, "Lecture", P.Toggle, 24, 48); var txt = Ui.Stack(2, _t, _a).M(12, 0, 4, 0); txt.VerticalAlignment = VerticalAlignment.Center; txt.RenderTransform = _x;
        var body = new Press(Ui.Cols("Auto,*,Auto,Auto", _c, txt, _play, Ui.Icon(Ico.Next, "Titre suivant", P.Next, 22, 46)), () => Shell.It.Full.Open(), .985) { Background = Ui.B("#FA1D142D"), BorderBrush = Ui.Line, BorderThickness = new(1), CornerRadius = new(16), Padding = new(8, 6), Height = 60 }; body.Hold = () => { if (P.Current is { } t) Sheets.Track(t); }; Children.Add(body); Children.Add(_bar);
        new Swipe(body, true, d => { _x.X = d * .6; txt.Opacity = 1 - Math.Min(.7, Math.Abs(d) / 260); }, (d, ok) => { double from = _x.X; if (ok) { Device.It.Tick(); if (d < 0) P.Next(); else P.Previous(); } Ui.Tween(this, 220, k => { _x.X = (ok ? -from * .5 : from) * (1 - k); txt.Opacity = k; }); }); new Swipe(body, false, _ => { }, (d, ok) => { if (ok && d < 0) Shell.It.Full.Open(); });
    }
    public void Show(Track? t) { IsVisible = t != null; if (t == null) return; _c.Url = t.Thumb; _t.Text = t.Title; _a.Text = t.Artist; }
    public void State() { ((Glyph)_play.Child!).Data = P.WantPlay ? Ico.Pause : Ico.Play; _play.Opacity = P.Loading ? .55 : 1; Avalonia.Automation.AutomationProperties.SetName(_play, P.WantPlay ? "Pause" : "Lecture"); }
    public void Progress(double p, double d) => _s.ScaleX = d > 0 ? Math.Clamp(p / d, 0, 1) : 0;
}

/// <summary>Lecture en grand : pochette, paroles ou file d'attente.</summary>
public sealed class FullPlayer : Panel
{
    static Player P => Hub.Player; public Backdrop Back { get; } = new() { Force = .62 }; public bool IsOpen { get; private set; }
    readonly TranslateTransform _y = new(), _cx = new(); readonly Cover _cover = new(null, 300, 26, 600); readonly Panel _mid = new() { ClipToBounds = true }; readonly TextBlock _t = Ui.Text("", 23, null, FontWeight.Bold), _pos = Ui.Text("0:00", 12.5, Ui.Ink2), _dur = Ui.Text("0:00", 12.5, Ui.Ink2), _from = Ui.Text("", 13, Ui.Ink2, FontWeight.SemiBold); readonly Press _artist, _like, _play, _shuffle, _repeat, _lyrBtn, _queueBtn, _moon; readonly TextBlock _artistText = Ui.Text("", 16, Ui.Ink2); readonly WaveBar _wave = new(); readonly TextBlock _fxText = Ui.Text("Effets", 14.5, Ui.Ink2, FontWeight.SemiBold); readonly Press _fx, _dj; readonly TextBlock _djText = Ui.Text("DJ", 14.5, Ui.Ink2, FontWeight.Bold); readonly DjBar _djBar = new(); readonly FxPanel _tall; readonly Grid _root = new() { RowDefinitions = new("Auto,*,Auto") }; bool _seeking, _wide, _roomy = true; string _view = "cover"; readonly Glyph _playGlyph = new(Ico.Play, 32, Ui.OnAccent);

    public FullPlayer()
    {
        RenderTransform = _y; Background = Ui.Dark; Children.Add(Back); Children.Add(_root);
        var head = Ui.Cols("Auto,*,Auto", Ui.Icon(Ico.Down, "Réduire", Close), _from, Ui.Icon(Ico.More, "Options du titre", () => { if (P.Current is { } t) Sheets.Track(t); })).M(8, 4, 8, 0); _from.TextAlignment = TextAlignment.Center; _root.Children.Add(head);
        _cover.Width = _cover.Height = double.NaN; _cover.BoxShadow = BoxShadows.Parse("0 22 60 0 #80000000"); _cover.RenderTransform = _cx; _cover.HorizontalAlignment = HorizontalAlignment.Center; _cover.VerticalAlignment = VerticalAlignment.Center; _mid.SizeChanged += (_, e) => { double s = Math.Max(80, Math.Min(e.NewSize.Width - 52, Math.Min(460, e.NewSize.Height - 36))); _cover.Width = _cover.Height = s; }; _mid.Children.Add(_cover); _root.Children.Add(_mid.At(0, 1));
        _artist = new Press(_artistText, () => { if (P.Current is { ArtistId: not null } t) Shell.It.OpenArtist(t); }) { HorizontalAlignment = HorizontalAlignment.Left, Padding = new(0, 4, 12, 4) }; _like = Ui.Icon(Ico.Heart, "J'aime", () => { if (P.Current is not { } t) return; Device.It.Tick(); bool on = Hub.Store.ToggleLike(t); Shell.It.Say(on ? "Ajouté aux titres aimés" : "Retiré des titres aimés"); }, 27, 50);
        _wave.Seeked += P.Seek; _wave.Hovering += s => { _seeking = s != null; if (s != null) _pos.Text = Track.Time(s.Value); };
        _shuffle = Ui.Icon(Ico.Shuffle, "Lecture aléatoire", P.ToggleShuffle); _repeat = Ui.Icon(Ico.Repeat, "Répéter", P.CycleRepeat); _play = new Press(_playGlyph, P.Toggle, .9) { Width = 74, Height = 74, CornerRadius = new(37), Background = Ui.AccentGrad }; _playGlyph.HorizontalAlignment = HorizontalAlignment.Center; _playGlyph.VerticalAlignment = VerticalAlignment.Center;
        var ctl = new Grid { ColumnDefinitions = new("Auto,*,Auto,*,Auto,*,Auto,*,Auto"), Margin = new(0, 8, 0, 6) }; int i = 0; foreach (var b in new[] { _shuffle, Ui.Icon(Ico.Prev, "Précédent", P.Previous, 32, 58), _play, Ui.Icon(Ico.Next, "Suivant", P.Next, 32, 58), _repeat }) { b.VerticalAlignment = VerticalAlignment.Center; ctl.Children.Add(b.At(i)); i += 2; }
        _lyrBtn = Ui.Icon(Ico.Lyrics, "Paroles", () => View("lyrics")); _queueBtn = Ui.Icon(Ico.List, "File d'attente", () => View("queue")); _moon = Ui.Icon(Ico.Moon, "Minuterie", Sheets.Sleep); _fx = new Press(_fxText, Sheets.Effects) { Padding = new(14, 0), Height = 46 }; Avalonia.Automation.AutomationProperties.SetName(_fx, "Effets"); _tall = new FxPanel(false); var foot = new Grid { ColumnDefinitions = new("Auto,*,Auto,*,Auto,*,Auto,*,Auto") }; _dj = new Press(_djText, Sheets.Dj) { Padding = new(12, 0), Height = 46 }; Avalonia.Automation.AutomationProperties.SetName(_dj, "Mode DJ"); foot.Children.Add(_lyrBtn.At(0)); foot.Children.Add(_moon.At(2)); foot.Children.Add(_fx.At(4)); foot.Children.Add(_dj.At(6)); foot.Children.Add(_queueBtn.At(8));
        var title = Ui.Cols("*,Auto", Ui.Stack(0, _t, _artist), _like); var low = Ui.Stack(2, title, _wave.M(0, 8, 0, 0), Ui.Cols("*,Auto", _pos, _dur), ctl, _djBar.M(0, 0, 0, 6), _tall, foot).M(26, 0, 26, 10); low.MaxWidth = 560; _root.Children.Add(low.At(0, 2)); low.VerticalAlignment = VerticalAlignment.Center;
        SizeChanged += (_, e) =>
        {
            _tall.IsVisible = e.NewSize.Height >= 760; _roomy = e.NewSize.Height >= 660; Dj(); // Téléphone couché : pochette à gauche, commandes à droite.
            bool wide = e.NewSize.Width > e.NewSize.Height * 1.15; if (wide == _wide) return; _wide = wide; _root.RowDefinitions = new(wide ? "Auto,*" : "Auto,*,Auto"); _root.ColumnDefinitions = new(wide ? "*,*" : "*"); Grid.SetColumnSpan(head, wide ? 2 : 1); low.At(wide ? 1 : 0, wide ? 1 : 2);
        };
        new Swipe(head, false, d => _y.Y = Math.Max(0, d), EndDown); new Swipe(_cover, false, d => _y.Y = Math.Max(0, d), EndDown); new Swipe(_cover, true, d => { _cx.X = d; _cover.Opacity = 1 - Math.Min(.6, Math.Abs(d) / 500); }, (d, ok) =>
        {
            if (ok) { Device.It.Tick(); if (d < 0) P.Next(); else P.Previous(); } double from = ok ? -Math.Sign(d) * 120 : _cx.X; Ui.Tween(this, 300, k => { _cx.X = from * (1 - k); _cover.Opacity = k; });
        });
    }
    void EndDown(double d, bool ok) { if (ok && d > 0) { Close(); return; } double from = _y.Y; Ui.Tween(this, 240, k => _y.Y = from * (1 - k)); }
    public void Inset(Thickness t) => _root.Margin = new(t.Left, t.Top, t.Right, t.Bottom + 4);

    Action? _move;
    public void Open() { if (IsOpen || P.Current == null) return; IsOpen = IsVisible = true; double h = Shell.It.Bounds.Height; _y.Y = h; Show(P.Current); State(); Progress(P.Position, P.Duration); _move?.Invoke(); _move = Ui.Tween(this, 380, k => _y.Y = h * (1 - k)); }
    public void Close() { if (!IsOpen) return; IsOpen = false; double from = _y.Y, h = Math.Max(1, Shell.It.Bounds.Height); _move?.Invoke(); _move = Ui.Tween(this, 280, k => _y.Y = from + (h - from) * k, () => { IsVisible = false; View("cover"); }); }

    void Dj() { bool on = Hub.S.Dj; _djBar.IsVisible = on && _roomy; _djText.Foreground = on ? Ui.Accent : Ui.Ink2; if (on) _djBar.Sync(); }

    string? _shown;
    public void Show(Track? t)
    {
        if (t == null) { Close(); return; } _cover.Url = t.Thumb; _t.Text = t.Title; _artistText.Text = t.Artist; _from.Text = t.Auto ? "Proposé pour toi" : t.Album ?? ""; bool on = Hub.Store.IsLiked(t.Id); var g = (Glyph)_like.Child!; g.Data = on ? Ico.HeartFill : Ico.Heart; g.Fill = on ? Ui.Accent : Ui.Ink; Avalonia.Automation.AutomationProperties.SetName(_like, on ? "Ne plus aimer" : "J'aime");
        if (_shown == t.Id) return; _shown = t.Id; _wave.Cancel(); if (_view == "lyrics") Lyric(); else if (_view == "queue") FillQueue();
    }
    public void State()
    {
        Dj(); _playGlyph.Data = P.WantPlay ? Ico.Pause : Ico.Play; _play.Opacity = P.Loading ? .7 : 1; Avalonia.Automation.AutomationProperties.SetName(_play, P.WantPlay ? "Pause" : "Lecture"); void Lit(Press b, bool on) => ((Glyph)b.Child!).Fill = on ? Ui.Accent : Ui.Ink2;
        Lit(_shuffle, Hub.S.Shuffle); Lit(_repeat, Hub.S.Repeat > 0); ((Glyph)_repeat.Child!).Data = Hub.S.Repeat == 2 ? Ico.RepeatOne : Ico.Repeat; Avalonia.Automation.AutomationProperties.SetName(_repeat, new[] { "Répéter : non", "Répéter : toute la file", "Répéter : ce titre" }[Hub.S.Repeat]); Lit(_lyrBtn, _view == "lyrics"); Lit(_queueBtn, _view == "queue"); _fxText.Foreground = Hub.S.BassBoost > 0 || Hub.S.Speed != 1 || Hub.S.Reverb > 0 ? Ui.Accent : Ui.Ink2; Lit(_moon, P.SleepAt != null || P.StopAfterTrack);
    }
    public void Progress(double p, double d)
    {
        if (!_seeking) _pos.Text = Track.Time(p); _dur.Text = Track.Time(d); var data = P.Loading ? null : Hub.Engine.Current; _wave.Update(p, d, data?.Buffered ?? (P.Loading ? 0 : 1), data?.Analysis?.Wave); if (_view == "lyrics") Follow(p);
    }

    void View(string v)
    {
        if (_view == v) v = "cover"; if (_view == v) return; _view = v; _ct?.Cancel(); while (_mid.Children.Count > 1) _mid.Children.RemoveAt(1); _cover.IsVisible = v == "cover"; _lines = null; if (v == "cover") Ui.Enter(_cover, 0, 220); else if (v == "queue") FillQueue(true); else Lyric(); if (v == "cover") _cover.RenderTransform = _cx; State();
    }
    void Put(Control c, bool enter = true) { while (_mid.Children.Count > 1) _mid.Children.RemoveAt(1); _mid.Children.Add(c); if (enter) Ui.Enter(c, 12, 240); }

    // ---- paroles ----

    CancellationTokenSource? _ct; List<(double at, TextBlock t)>? _lines; int _line = -1; ScrollViewer? _scroll; DateTime _touched; Action? _roll;
    async void Lyric()
    {
        _ct?.Cancel(); var ct = (_ct = new()).Token; _lines = null; _line = -1; if (P.Current is not { } t) return; void Say(string s) { var x = Ui.Text(s, 16, Ui.Ink2, wrap: true); x.TextAlignment = TextAlignment.Center; x.Margin = new(40, 0); Put(x); } Say("Recherche des paroles…"); LyricSheet? l;
        try { l = await Lyrics.Get(t, ct); } catch (Exception e) { if (ct.IsCancellationRequested) return; Log.Write("Paroles", e); Say("Les paroles n'ont pas pu être chargées."); return; } if (ct.IsCancellationRequested) return; if (l == null) { Say("Pas de paroles pour ce titre."); return; }
        var s = new StackPanel { Spacing = 14, Margin = new(28, 60, 28, 160) }; var lines = new List<(double, TextBlock)>(); foreach (var x in l.Lines) { var b = Ui.Text(x.Text, l.Synced ? 23 : 17, l.Synced ? Ui.Ink3 : Ui.Ink, l.Synced ? FontWeight.Bold : FontWeight.Normal, true); double at = x.Time; if (l.Synced) { b.Background = Brushes.Transparent; b.Tapped += (_, _) => { _touched = default; P.Seek(at); }; } s.Children.Add(b); lines.Add((at, b)); }
        _scroll = new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden }; _scroll.AddHandler(PointerPressedEvent, (_, _) => { _touched = DateTime.Now; _roll?.Invoke(); }, Avalonia.Interactivity.RoutingStrategies.Tunnel); Put(_scroll); if (l.Synced) _lines = lines;
    }
    void Follow(double p)
    {
        if (_lines == null || _scroll == null) return; int i = _lines.FindLastIndex(x => x.at <= p + .25); if (i == _line) return; if (_line >= 0 && _line < _lines.Count) _lines[_line].t.Foreground = Ui.Ink3; _line = i; if (i < 0) return; var b = _lines[i].t; b.Foreground = Ui.Ink; if ((DateTime.Now - _touched).TotalSeconds < 4) return;
        double from = _scroll.Offset.Y, to = Math.Max(0, b.Bounds.Y + 60 - _scroll.Bounds.Height * .32); _roll?.Invoke(); _roll = Ui.Tween(this, 420, k => _scroll.Offset = new(0, from + (to - from) * k));
    }

    // ---- file d'attente ----

    const double RowH = 62; ScrollViewer? _qs;
    static bool _moving, _late;
    /// <summary>La file a changé. Pendant qu'on y déplace un titre au doigt, on attend la fin du geste pour la redessiner.</summary>
    public void FillQueue() { Dj(); if (_moving) { _late = true; return; } FillQueue(false); }
    void FillQueue(bool enter)
    {
        if (_view != "queue") return; var q = P.Queue; int from = P.Index + 1; var s = new StackPanel(); s.Children.Add(Ui.Text(q.Count > from ? "À suivre" : "Rien après ce titre", 18, null, FontWeight.Bold).M(26, 6, 0, 8)); double at = enter ? 0 : _qs?.Offset.Y ?? 0;
        for (int i = from; i < Math.Min(q.Count, from + 60); i++)
        {
            int n = i; var t = q[i]; var tx = Ui.Stack(2, Ui.Text(t.Title, 15, null, FontWeight.Medium), Ui.Text(t.Artist + (t.Auto ? "  •  proposé" : "") + (P.Fit(t) is { } fit ? $"  •  {fit} %" : ""), 13, Ui.Ink3)).M(12, 0, 4, 0); tx.VerticalAlignment = VerticalAlignment.Center; var grip = new Border { Width = 46, Height = 46, Background = Brushes.Transparent, Child = new Glyph(Ico.Move, 20, Ui.Ink3) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            var row = new Press(Ui.Cols("Auto,*,Auto,Auto", new Cover(t.Thumb, 44, 9), tx, Ui.Icon(Ico.Close, "Retirer " + t.Title, () => P.Remove(n), 17, 42, Ui.Ink3), grip), () => P.JumpTo(n), .985) { Height = RowH, Padding = new(26, 0, 14, 0), Opacity = Hub.Player.Usable(t) ? 1 : .4 }; Grip(grip, row, n, from, Math.Min(q.Count, from + 60) - 1); s.Children.Add(row);
        }
        _qs = new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden }; Put(_qs, enter); if (at > 0) Avalonia.Threading.Dispatcher.UIThread.Post(() => _qs.Offset = new(0, at), Avalonia.Threading.DispatcherPriority.Loaded);
    }
    static void Grip(Border g, Press row, int i, int min, int max)
    {
        Point? from = null; var t = new TranslateTransform();
        g.PointerPressed += (_, e) => { _moving = true; from = e.GetPosition(Shell.It); e.Pointer.Capture(g); e.PreventGestureRecognition(); e.Handled = true; row.RenderTransform = t; row.ZIndex = 1; row.Background = Ui.Solid; Device.It.Tick(); }; g.PointerMoved += (_, e) => { if (from is { } f) { t.Y = Math.Clamp(e.GetPosition(Shell.It).Y - f.Y, (min - i) * RowH, (max - i) * RowH); e.Handled = true; } };
        void End() { if (from == null) return; from = null; _moving = false; int to = i + (int)Math.Round(t.Y / RowH); t.Y = 0; row.ZIndex = 0; row.Background = Brushes.Transparent; bool late = _late; _late = false; if (to != i) P.Move(i, to); else if (late) Shell.It.Full.FillQueue(); } g.PointerReleased += (_, e) => { e.Handled = true; End(); }; g.PointerCaptureLost += (_, _) => { t.Y = from == null ? t.Y : 0; End(); };
    }
}
