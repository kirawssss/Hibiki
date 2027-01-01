using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Hibiki.Core;

namespace Hibiki.UI;

/// <summary>Écran de lecture : grande pochette qui part de la barre, paroles synchronisées, spectre.</summary>
public sealed class NowPlaying : Grid
{
    readonly MainWindow _w; readonly Border _art = new() { CornerRadius = new(26) }; readonly Grid _artBox = new() { RenderTransformOrigin = new(0, 0) };
    readonly ScaleTransform _beat = new(1, 1), _s = new(1, 1); readonly TranslateTransform _t = new();
    readonly TextBlock _title = new() { FontSize = 30, FontFamily = Ui.Display, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center }, _artist = Ui.Text("", 16, "Ink2");
    readonly SpectrumView _spec = new() { Height = 84, Opacity = .34, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Margin = new(24, 0, 24, -6) };
    readonly StackPanel _lines = new() { Margin = new(0, 0, 30, 0) }; readonly ScrollViewer _scroll; readonly TextBlock _msg = Ui.Text("", 18, "Ink2"); readonly Grid _right = new();
    LyricSheet? _sheet; int _active = -1; CancellationTokenSource? _cts; string? _shown; DateTime _handScroll; double _punch;
    public bool IsOpen { get; private set; }

    public NowPlaying(MainWindow w)
    {
        _w = w; Background = Ui.Frozen("#5907040F");
        _spec.SetResourceReference(SpectrumView.AccentProperty, "Accent"); SetColumnSpan(_spec, 2); Children.Add(_spec);
        ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) }); ColumnDefinitions.Add(new() { Width = new(1.1, GridUnitType.Star) });
        Images.SetPx(_art, 900); RenderOptions.SetBitmapScalingMode(_art, BitmapScalingMode.HighQuality); _art.RenderTransform = _beat; _art.RenderTransformOrigin = new(.5, .5); _artBox.Children.Add(_art);
        _artBox.RenderTransform = new TransformGroup { Children = { _s, _t } };
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(40, 46, 20, 96) };
        _title.Margin = new(0, 28, 0, 0); _artist.TextAlignment = TextAlignment.Center; _artist.Margin = new(0, 6, 0, 0); left.Children.Add(_artBox); left.Children.Add(_title); left.Children.Add(_artist); Children.Add(left);
        SizeChanged += (_, _) => { double z = Math.Clamp(Math.Min(ActualHeight - 262, ActualWidth * .38), 180, 560); _artBox.Width = _artBox.Height = z; _title.MaxWidth = _artist.MaxWidth = z + 60; Dispatcher.BeginInvoke(() => Center(false)); };
        _scroll = new ScrollViewer { Content = _lines, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false }; _scroll.Loaded += (_, _) => Smooth.Attach(_scroll); _scroll.PreviewMouseWheel += (_, _) => _handScroll = DateTime.Now;
        var mask = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) }; mask.GradientStops.Add(new(Colors.Transparent, 0)); mask.GradientStops.Add(new(Colors.Black, .16)); mask.GradientStops.Add(new(Colors.Black, .8)); mask.GradientStops.Add(new(Colors.Transparent, 1)); mask.Freeze(); _right.OpacityMask = mask;
        _right.Margin = new(20, 50, 30, 70); _msg.VerticalAlignment = VerticalAlignment.Center; _msg.TextWrapping = TextWrapping.Wrap; _right.Children.Add(_scroll); _right.Children.Add(_msg); SetColumn(_right, 1); Children.Add(_right);
        var close = Ui.IconButton(Ico.Down, "Réduire", Close, 42, 15); close.HorizontalAlignment = HorizontalAlignment.Left; close.VerticalAlignment = VerticalAlignment.Top; close.Margin = new(18, 10, 0, 0); System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(close, true); Children.Add(close);
        _w.Player.TrackChanged += () => { if (IsOpen) Show(); };
    }

    public void Open()
    {
        if (IsOpen || _w.Player.Current == null) return;
        IsOpen = true; _w.Full.Visibility = Visibility.Visible; Show(); UpdateLayout(); Fly(true); Ui.Fade(this, 1, 260, 0); Ui.Fade(_w.Shell, 0, 220); _w.Shell.IsHitTestVisible = false; Ui.Enter(_right, 24, 480, 90);
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false; _cts?.Cancel(); Fly(false); Ui.Fade(_w.Shell, 1, 260); _w.Shell.IsHitTestVisible = true; var a = Ui.Anim(0, 240); a.Completed += (_, _) => { if (!IsOpen) _w.Full.Visibility = Visibility.Collapsed; }; BeginAnimation(OpacityProperty, a);
    }

    /// <summary>La pochette voyage entre la barre du bas et sa grande place.</summary>
    void Fly(bool open)
    {
        if (_artBox.ActualWidth < 1) return;
        var g = (TransformGroup)_artBox.RenderTransform; _artBox.RenderTransform = null; var to = _artBox.TransformToAncestor(_w.Root).Transform(new()); _artBox.RenderTransform = g;
        var from = _w.Art.TransformToAncestor(_w.Root).Transform(new()); double k = _w.Art.ActualWidth / _artBox.ActualWidth, x = from.X - to.X, y = from.Y - to.Y, ms = open ? 480 : 320;
        void A(Animatable o, DependencyProperty p, double small, double big) => o.BeginAnimation(p, Ui.Anim(open ? big : small, ms, open ? small : null));
        A(_s, ScaleTransform.ScaleXProperty, k, 1); A(_s, ScaleTransform.ScaleYProperty, k, 1); A(_t, TranslateTransform.XProperty, x, 0); A(_t, TranslateTransform.YProperty, y, 0);
    }

    async void Show()
    {
        var t = _w.Player.Current; if (t == null) return;
        _title.Text = t.Title; _artist.Text = t.Artist; Images.SetSrc(_art, t.Thumb);
        if (_shown == t.Id) return;
        _shown = t.Id; _cts?.Cancel(); var cts = _cts = new(); _lines.Children.Clear(); _sheet = null; _active = -1; _msg.Text = "Recherche des paroles…"; _scroll.ScrollToTop();
        LyricSheet? s = null; string? err = null;
        try { s = await Lyrics.Get(t, cts.Token); } catch (OperationCanceledException) when (cts.IsCancellationRequested) { } catch (Exception e) { Log.Write("Paroles", e); err = "Les paroles n'ont pas pu être chargées."; }
        if (cts.IsCancellationRequested) { if (_shown == t.Id) _shown = null; return; }
        if (err != null) _shown = null;
        if (s == null) { _msg.Text = err ?? "Pas de paroles pour ce titre."; return; }
        _msg.Text = ""; _lines.Children.Add(new Border { Height = _right.ActualHeight * (s.Synced ? .4 : .18) });
        foreach (var l in s.Lines)
        {
            var b = new TextBlock { Text = l.Text, FontSize = s.Synced ? 27 : 19, FontFamily = Ui.Display, FontWeight = s.Synced ? FontWeights.Bold : FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Opacity = s.Synced ? .38 : .9, Padding = new(0, s.Synced ? 9 : 3, 0, s.Synced ? 9 : 3), RenderTransformOrigin = new(0, .5), RenderTransform = new ScaleTransform(s.Synced ? .96 : 1, s.Synced ? .96 : 1) };
            if (s.Synced) { b.Cursor = Cursors.Hand; b.Background = Brushes.Transparent; b.MouseLeftButtonUp += (_, _) => { _handScroll = default; _w.Player.Seek(l.Time); }; }
            _lines.Children.Add(b);
        }
        _lines.Children.Add(new Border { Height = _right.ActualHeight * .5 }); _sheet = s; Ui.Fade(_lines, 1, 300, 0);
    }

    public void Tick(double dt)
    {
        if (!IsOpen) return;
        if (Ui.Motion)
        {
            _spec.Step(_w.Player.WantPlay ? _w.Player.Engine : null, dt); _punch += (_spec.Bass - _punch) * (1 - Math.Exp(-dt * 12)); double z = 1 + _punch * .022;
            if (Math.Abs(_beat.ScaleX - z) > .0004) _beat.ScaleX = _beat.ScaleY = z;
        }
        if (_sheet is not { Synced: true } s) return;
        double p = _w.Player.Position + .15; int i = s.Lines.FindLastIndex(l => l.Time <= p); if (i == _active) return;
        Light(_active, false); _active = i; Light(i, true); Center(true);
    }

    void Light(int i, bool on)
    {
        if (i < 0 || i + 1 >= _lines.Children.Count) return;
        var b = (TextBlock)_lines.Children[i + 1]; Ui.Fade(b, on ? 1 : .38, 260); var s = (ScaleTransform)b.RenderTransform; s.BeginAnimation(ScaleTransform.ScaleXProperty, Ui.Anim(on ? 1 : .96, 320)); s.BeginAnimation(ScaleTransform.ScaleYProperty, Ui.Anim(on ? 1 : .96, 320));
    }

    void Center(bool smooth)
    {
        // Si l'utilisateur vient de faire défiler, on le laisse lire.
        if (_active < 0 || _active + 1 >= _lines.Children.Count || (DateTime.Now - _handScroll).TotalSeconds < 4) return;
        var b = (FrameworkElement)_lines.Children[_active + 1]; double y = b.TranslatePoint(new(0, b.ActualHeight / 2), _lines).Y - _scroll.ViewportHeight * .42; if (smooth) Smooth.To(_scroll, y); else _scroll.ScrollToVerticalOffset(y);
    }
}
