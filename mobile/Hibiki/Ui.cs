using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Hibiki.UI;

/// <summary>Icône vectorielle dessinée à la couleur voulue.</summary>
public sealed class Glyph : Control
{
    static readonly Dictionary<string, Geometry> Parsed = new();
    string _d; IBrush _fill; readonly double _size;
    public Glyph(string d, double size = 24, IBrush? fill = null) { _d = d; _size = size; _fill = fill ?? Ui.Ink; Width = Height = size; IsHitTestVisible = false; }
    public string Data { get => _d; set { if (_d == value) return; _d = value; InvalidateVisual(); } }
    public IBrush Fill { get => _fill; set { _fill = value; InvalidateVisual(); } }
    public override void Render(DrawingContext c)
    {
        if (!Parsed.TryGetValue(_d, out var g)) Parsed[_d] = g = Geometry.Parse(_d);
        using (c.PushTransform(Matrix.CreateScale(_size / 24, _size / 24))) c.DrawGeometry(_fill, null, g);
    }
}

/// <summary>Zone qu'on touche : se resserre sous le doigt, réagit au relâcher, et laisse passer le défilement.</summary>
public class Press : Border
{
    readonly ScaleTransform _s = new(1, 1); double _depth;
    public Action? Hold;
    public Press(Control? child, Action? tap, double depth = .95)
    {
        Child = child; _depth = depth; Background = Brushes.Transparent; RenderTransform = _s; RenderTransformOrigin = RelativePoint.Center; Focusable = true;
        Tapped += (_, e) => { e.Handled = true; if (IsEffectivelyEnabled) tap?.Invoke(); };
        Holding += (_, e) => { if (e.HoldingState == HoldingState.Started && Hold != null) { e.Handled = true; Device.It.Tick(); Hold(); To(1); } };
        PointerPressed += (_, _) => To(_depth); PointerReleased += (_, _) => To(1); PointerCaptureLost += (_, _) => To(1);
        KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; tap?.Invoke(); } };
    }
    Action? _stop;
    void To(double v) { _stop?.Invoke(); double from = _s.ScaleX; if (Math.Abs(from - v) < .001) return; _stop = Ui.Tween(this, v < from ? 90 : 260, k => _s.ScaleX = _s.ScaleY = from + (v - from) * k); }
}

public static class Ui
{
    public static readonly IBrush Ink = B("#F5F3FF"), Ink2 = B("#C4EDE9FE"), Ink3 = B("#94EDE9FE"), Line = B("#1CFFFFFF"), Soft = B("#14FFFFFF"), Solid = B("#1A1228"), Dark = B("#07040F"), OnAccent = B("#150B26");
    public static readonly SolidColorBrush Accent = new(Color.Parse("#A78BFA")), AccentSoft = new(Color.Parse("#A78BFA"), .2);
    public static readonly LinearGradientBrush AccentGrad = new() { StartPoint = RelativePoint.TopLeft, EndPoint = RelativePoint.BottomRight, GradientStops = { new(Color.Parse("#A78BFA"), 0), new(Color.Parse("#F08BF4"), 1) } };
    public static bool Motion => !Hub.Ready || Hub.S.Motion;
    public static IBrush B(string hex) => new SolidColorBrush(Color.Parse(hex)).ToImmutable();

    public static TextBlock Text(string s, double size = 15, IBrush? ink = null, FontWeight w = FontWeight.Normal, bool wrap = false) => new()
    { Text = s, FontSize = size, Foreground = ink ?? Ink, FontWeight = w, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>Bouton rond avec une icône ; la zone sensible fait au moins 44 points.</summary>
    public static Press Icon(string glyph, string name, Action tap, double size = 24, double box = 46, IBrush? fill = null)
    {
        var p = new Press(new Glyph(glyph, size, fill) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, tap, .86) { Width = box, Height = box, CornerRadius = new(box / 2) };
        Avalonia.Automation.AutomationProperties.SetName(p, name); return p;
    }

    public static Press Pill(string text, Action tap, bool strong = false, string? glyph = null)
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center }; var ink = strong ? OnAccent : Ink; if (glyph != null) s.Children.Add(new Glyph(glyph, 20, ink)); s.Children.Add(Text(text, 15, ink, FontWeight.SemiBold));
        var p = new Press(s, tap) { Background = strong ? AccentGrad : Soft, CornerRadius = new(22), Padding = new(18, 0), Height = 44, HorizontalAlignment = HorizontalAlignment.Left }; Avalonia.Automation.AutomationProperties.SetName(p, text); return p;
    }

    public static T At<T>(this T c, int col = 0, int row = 0) where T : Control { Grid.SetColumn(c, col); Grid.SetRow(c, row); return c; }
    public static T M<T>(this T c, double l, double t = 0, double r = 0, double b = 0) where T : Control { c.Margin = new(l, t, r, b); return c; }
    public static Grid Cols(string def, params Control[] kids) { var g = new Grid { ColumnDefinitions = new(def) }; for (int i = 0; i < kids.Length; i++) g.Children.Add(kids[i].At(i)); return g; }
    public static StackPanel Stack(double gap, params Control[] kids) { var s = new StackPanel { Spacing = gap }; s.Children.AddRange(kids); return s; }

    public static double Out(double t) => 1 - Math.Pow(1 - t, 4);

    /// <summary>Anime une valeur de 0 à 1 au rythme de l'écran. Renvoie de quoi l'arrêter.</summary>
    public static Action Tween(Visual on, double ms, Action<double> set, Action? done = null)
    {
        bool stop = false; var top = TopLevel.GetTopLevel(on); if (top == null || !Motion || !Device.Visible) { set(1); done?.Invoke(); return () => { }; }
        TimeSpan? t0 = null;
        void Frame(TimeSpan now) { if (stop) return; t0 ??= now; double k = Math.Min(1, (now - t0.Value).TotalMilliseconds / ms); set(Out(k)); if (k < 1) top.RequestAnimationFrame(Frame); else done?.Invoke(); }
        top.RequestAnimationFrame(Frame); return () => stop = true;
    }

    public static void Enter(Control c, double dy = 16, double ms = 320)
    {
        if (!Motion) return; var t = new TranslateTransform(0, dy); c.RenderTransform = t; c.Opacity = 0;
        Dispatcher.UIThread.Post(() => Tween(c, ms, k => { t.Y = dy * (1 - k); c.Opacity = k; }), DispatcherPriority.Loaded);
    }
}
