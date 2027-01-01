using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Hibiki.Core;

namespace Hibiki.UI;

public static class Ico
{
    public const string Play = "\uF5B0", Pause = "\uF8AE", Next = "\uF8AD", Prev = "\uF8AC", Shuffle = "\uE8B1", Repeat = "\uE8EE", RepeatOne = "\uE8ED",
        Volume = "\uE767", Mute = "\uE74F", Heart = "\uEB51", HeartFill = "\uEB52", Search = "\uE721", Home = "\uE80F", Clock = "\uE81C", Add = "\uE710", More = "\uE712",
        List = "\uE8FD", Mic = "\uE720", Left = "\uE76B", Right = "\uE76C", Down = "\uE70D", Up = "\uE70E", Close = "\uE8BB", Min = "\uE921", Max = "\uE922", Restore = "\uE923",
        Compass = "\uE8F1", Download = "\uE896", Done = "\uE930", Moon = "\uE708", Mini = "\uE944", Explore = "\uE774", Link = "\uE71B", Picture = "\uE91B", Copy = "\uE8C8", Sort = "\uE8CB", Offline = "\uF384", Star = "\uE734",
        Settings = "\uE713", Delete = "\uE74D", Radio = "\uEC05", Edit = "\uE70F", Person = "\uE77B", Album = "\uE93C", Music = "\uE8D6", Cancel = "\uE711";
}

public sealed class SpringEase : EasingFunctionBase
{
    protected override double EaseInCore(double t) => t >= 1 ? 1 : 1 - Math.Exp(-6.6 * t) * (Math.Cos(9 * t) + .73 * Math.Sin(9 * t));
    protected override Freezable CreateInstanceCore() => new SpringEase();
}

/// <summary>Entrées en cascade : chaque élément créé juste après l'ouverture d'une page arrive un peu après le précédent.</summary>
public static class Stage
{
    static DateTime _until; static int _n;
    public static void Begin() { _until = DateTime.Now.AddMilliseconds(450); _n = 0; }
    public static void End() => _until = default;
    public static void Enter(FrameworkElement e, double step = 32, double dy = 18) { if (Ui.Motion && DateTime.Now < _until && _n < 26) Ui.Enter(e, dy, 520, _n++ * step); }
}

public static class Ui
{
    public static readonly DependencyProperty BadgeProperty = DependencyProperty.RegisterAttached("Badge", typeof(string), typeof(Ui), new PropertyMetadata(""));
    public static string GetBadge(DependencyObject o) => (string)o.GetValue(BadgeProperty); public static void SetBadge(DependencyObject o, string v) => o.SetValue(BadgeProperty, v);
    public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    public static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");
    public static readonly IEasingFunction Out = Freeze(new QuinticEase { EasingMode = EasingMode.EaseOut });
    /// <summary>Ressort de Hikari : dépasse d'environ 10 %, puis se pose.</summary>
    public static readonly IEasingFunction Spring = Freeze(new SpringEase { EasingMode = EasingMode.EaseIn });
    /// <summary>Coupé quand l'utilisateur ou Windows demande moins d'animations.</summary>
    public static bool Motion = true;

    static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }
    public static Brush Frozen(string hex) => Freeze(new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)));
    public static T Res<T>(string key) => (T)Application.Current.FindResource(key);

    public static DoubleAnimation Anim(double to, double ms, double? from = null, IEasingFunction? ease = null, double delay = 0) =>
        new() { To = to, From = from, Duration = TimeSpan.FromMilliseconds(Motion ? ms : 1), EasingFunction = ease ?? Out, BeginTime = TimeSpan.FromMilliseconds(Motion ? delay : 0) };

    public static void Fade(UIElement e, double to, double ms = 200, double? from = null, double delay = 0) => e.BeginAnimation(UIElement.OpacityProperty, Anim(to, ms, from, null, delay));

    /// <summary>Apparition : fondu et petite montée.</summary>
    public static void Enter(FrameworkElement e, double dy = 14, double ms = 360, double delay = 0)
    {
        if (!Motion) return;
        var t = new TranslateTransform(0, dy); e.RenderTransform = t;
        e.Opacity = 0;
        Fade(e, 1, ms * 0.7, 0, delay);
        t.BeginAnimation(TranslateTransform.YProperty, Anim(0, ms, dy, null, delay));
    }

    /// <summary>Petit rebond, pour le cœur et les confirmations.</summary>
    public static void Pop(FrameworkElement e, double from = 0.6)
    {
        if (!Motion) return;
        var s = new ScaleTransform(1, 1); e.RenderTransformOrigin = new(.5, .5); e.RenderTransform = s;
        s.BeginAnimation(ScaleTransform.ScaleXProperty, Anim(1, 420, from, Spring)); s.BeginAnimation(ScaleTransform.ScaleYProperty, Anim(1, 420, from, Spring));
    }

    public static TextBlock Text(string s, double size = 14, string brush = "Ink", FontWeight? weight = null) => new()
    { Text = s, FontSize = size, Foreground = Res<Brush>(brush), FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = size >= 20 ? Display : Res<FontFamily>("Font") };

    public static Button IconButton(string glyph, string tip, Action click, double size = 36, double font = 15)
    {
        var b = new Button { Style = Res<Style>("IconBtn"), Content = glyph, Width = size, Height = size, FontSize = font, ToolTip = tip };
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        b.Click += (_, e) => { e.Handled = true; click(); };
        return b;
    }

    public static Button Pill(string text, Action click, bool primary = false, string? glyph = null)
    {
        object content = text;
        if (glyph != null)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            p.Children.Add(new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 14, Margin = new(0, 1, 9, 0), VerticalAlignment = VerticalAlignment.Center });
            p.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            content = p;
        }
        var b = new Button { Style = Res<Style>(primary ? "PrimaryBtn" : "PillBtn"), Content = content };
        b.Click += (_, _) => click();
        return b;
    }

    public static T? Parent<T>(DependencyObject? o) where T : DependencyObject { while (o != null && o is not T) o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o); return (T?)o; }
    public static T? Child<T>(DependencyObject o) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is T t) return t; if (Child<T>(c) is { } d) return d; }
        return null;
    }
}

/// <summary>Défilement fluide : la molette fixe une cible, l'affichage la rejoint image par image.</summary>
public sealed class Smooth
{
    static readonly Dictionary<ScrollViewer, Smooth> All = new();
    readonly ScrollViewer _s; readonly bool _h; double _to, _at; bool _on; TimeSpan _last;
    Smooth(ScrollViewer s, bool h) { _s = s; _h = h; }

    public static void Attach(ScrollViewer s, bool horizontal = false)
    {
        if (All.ContainsKey(s)) return;
        var m = new Smooth(s, horizontal); All[s] = m;
        s.Unloaded += (_, _) => { m.Stop(); All.Remove(s); };
        if (!horizontal) s.PreviewMouseWheel += (_, e) => { if (s.ScrollableHeight <= 0) return; e.Handled = true; m.Go((m._on ? m._to : s.VerticalOffset) - e.Delta * 1.1); };
    }
    public static void To(ScrollViewer s, double offset) { bool h = All.TryGetValue(s, out var m) && m._h; if (m == null) { Attach(s); m = All[s]; } m.Go(offset); }
    public static double Target(ScrollViewer s) => All.TryGetValue(s, out var m) && m._on ? m._to : m?._h == true ? s.HorizontalOffset : s.VerticalOffset;

    void Go(double to)
    {
        _to = Math.Clamp(to, 0, _h ? _s.ScrollableWidth : _s.ScrollableHeight);
        if (!Ui.Motion) { Set(_to); return; }
        if (_on) return;
        _at = _h ? _s.HorizontalOffset : _s.VerticalOffset; _on = true; _last = default; CompositionTarget.Rendering += Tick;
    }
    void Set(double v) { if (_h) _s.ScrollToHorizontalOffset(v); else _s.ScrollToVerticalOffset(v); }
    void Stop() { if (_on) { _on = false; CompositionTarget.Rendering -= Tick; } }
    void Tick(object? o, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime; if (now == _last) return;
        double dt = _last == default ? 1 / 60.0 : Math.Min(0.05, (now - _last).TotalSeconds); _last = now;
        _at += (_to - _at) * (1 - Math.Exp(-dt * 14));
        if (Math.Abs(_to - _at) < 0.4) { Set(_to); Stop(); } else Set(_at);
    }
}
