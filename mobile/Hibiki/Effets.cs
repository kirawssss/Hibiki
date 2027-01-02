using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Hibiki.Audio;
using Hibiki.Core;

namespace Hibiki.UI;

/// <summary>Jauge de basses et ambiances ; la version complète ajoute la vitesse et la réverbération.</summary>
public sealed class FxPanel : StackPanel
{
    static Player P => Hub.Player; static Settings S => Hub.S; static readonly IBrush Hot = Ui.B("#FF8A5C"); Action? _sync; bool _quiet;
    public FxPanel(bool full)
    {
        Spacing = full ? 6 : 2; Margin = new(0, 2, 0, 2); if (full) { Chips(full); Mine(); } Slide("Basses", 0, Fx.MaxBass, () => S.BassBoost, v => P.SetFx(bass: v), v => $"{v * 100:0} %", v => v > 1);
        if (full) { Styles(); Slide("Vitesse", Fx.MinSpeed, Fx.MaxSpeed, () => S.Speed, v => P.SetFx(speed: Math.Abs(v - 1) < .025 ? 1 : v), v => $"×{v:0.00}"); Slide("Réverb", 0, 1, () => S.Reverb, v => P.SetFx(reverb: v), v => $"{v * 100:0} %"); Children.Add(new EqBars()); Foot(); } else Chips(full);
    }
    void Chips(bool full)
    {
        var g = new Grid { ColumnDefinitions = new("*,*,*") }; int i = 0;
        foreach (var x in Fx.Presets)
        {
            var t = Ui.Text(x.name, 13.5, null, FontWeight.SemiBold); t.HorizontalAlignment = HorizontalAlignment.Center; var b = new Press(t, () => { Device.It.Tick(); P.TogglePreset(x.name); }) { Height = full ? 44 : 38, CornerRadius = new(19), Margin = new(i == 0 ? 0 : 4, 0, i == 2 ? 0 : 4, 0) }; Avalonia.Automation.AutomationProperties.SetName(b, x.name);
            _sync += () => { bool on = P.FxName == x.name; b.Background = on ? Ui.AccentGrad : Ui.Soft; t.Foreground = on ? Ui.OnAccent : Ui.Ink; }; g.Children.Add(b.At(i++));
        }
        Children.Add(g);
    }
    Press Small(string text, Action tap, Func<bool> lit, bool live = true)
    {
        var t = Ui.Text(text, 13.5, null, FontWeight.SemiBold); var b = new Press(t, () => { Device.It.Tick(); tap(); }) { CornerRadius = new(17), Padding = new(13, 8), Margin = new(0, 0, 7, 7) }; Avalonia.Automation.AutomationProperties.SetName(b, text); void Look() { bool on = lit(); b.Background = on ? Ui.AccentGrad : Ui.Soft; t.Foreground = on ? Ui.OnAccent : Ui.Ink; } if (live) _sync += Look; else _mine += Look; return b;
    }
    void Styles() { var w = new WrapPanel { Margin = new(0, 2, 0, 0) }; foreach (int k in Fx.Order) { w.Children.Add(Small(Fx.Styles[k].name, () => P.SetStyle(k), () => S.BassStyle == k && S.BassBoost > 0)); } Children.Add(w); }
    Action? _mine;
    void Mine()
    {
        var w = new WrapPanel { Margin = new(0, 4, 0, 0) }; System.Collections.Generic.List<FxPreset> shown = new(); Children.Add(w);
        _sync += () => { if (!shown.SequenceEqual(S.FxPresets)) { shown = S.FxPresets.ToList(); w.Children.Clear(); _mine = null; foreach (var x in shown) w.Children.Add(Small(x.Name, () => P.TogglePreset(x), () => P.Wearing(x), false)); } _mine?.Invoke(); w.IsVisible = shown.Count > 0; };
    }
    void Foot()
    {
        var hold = new Border { Background = Ui.Soft, CornerRadius = new(19), Padding = new(16, 11), Margin = new(0, 0, 8, 8), Child = Ui.Text("Maintenir : son d'origine", 14, null, FontWeight.SemiBold) }; bool on = false; void Set(bool v) { if (on == v) return; on = v; hold.Opacity = v ? .6 : 1; P.Bypass(v); }
        hold.PointerPressed += (_, e) => { e.Pointer.Capture(hold); Set(true); }; hold.PointerReleased += (_, _) => Set(false); hold.PointerCaptureLost += (_, _) => Set(false); hold.DetachedFromVisualTree += (_, _) => Set(false);
        var keep = Ui.Pill("Enregistrer cet effet", () => Sheets.Ask("Enregistrer cet effet", "Nom de l'effet", "Mon effet " + (S.FxPresets.Count + 1), "Enregistrer", n => { n = Store.Cut(n, 40); void Go() { P.SavePreset(n); Sheets.Effects(); } if (S.FxPresets.Any(x => x.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase))) Sheets.Confirm("Remplacer cet effet ?", $"« {n} » existe déjà.", "Remplacer", Go); else Go(); }), true);
        var drop = Ui.Pill("Supprimer cet effet", () => { if (S.FxPresets.Find(P.Wearing) is { } x) P.DeletePreset(x); }); var off = Ui.Pill("Tout remettre à zéro", P.ResetFx); foreach (var b in new[] { keep, drop, off }) b.Margin = new(0, 0, 8, 8);
        var w = new WrapPanel { Margin = new(0, 10, 0, 0) }; w.Children.AddRange(new Control[] { keep, drop, hold, off }); Children.Add(w);
        // Toujours en place : le panneau ne bouge pas sous le doigt.
        _sync += () => { bool any = S.BassBoost > 0 || S.Speed != 1 || S.Reverb > 0 || S.Eq.Any(g => g != 0), worn = S.FxPresets.Any(P.Wearing); keep.IsVisible = !(any && worn); drop.IsVisible = any && worn; foreach (var b in new Control[] { keep, off, hold }) { b.IsEnabled = any; b.Opacity = any ? 1 : .4; } };
    }
    void Slide(string name, double min, double max, Func<double> get, Action<double> set, Func<double, string> show, Func<double, bool>? hot = null)
    {
        var s = new Slider { Minimum = min, Maximum = max, VerticalAlignment = VerticalAlignment.Center }; Avalonia.Automation.AutomationProperties.SetName(s, name); var v = Ui.Text("", 13.5, Ui.Ink2); v.Width = 52; v.TextAlignment = TextAlignment.Right; var n = Ui.Text(name, 14.5); n.Width = 62; s.ValueChanged += (_, _) => { if (!_quiet) set(Math.Round(s.Value, 2)); };
        _sync += () => { if (Math.Abs(s.Value - get()) > .006) s.Value = get(); v.Text = show(get()); v.Foreground = hot?.Invoke(get()) == true ? Hot : Ui.Ink2; }; Children.Add(Ui.Cols("Auto,*,Auto", n, s.M(8, 0, 4, 0), v));
    }
    void Sync() { _quiet = true; _sync?.Invoke(); _quiet = false; }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); P.FxChanged += Sync; Sync(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); P.FxChanged -= Sync; }
}

/// <summary>Égaliseur à dix curseurs, le même dans les réglages et dans les effets.</summary>
public sealed class EqBars : StackPanel
{
    static readonly (string, double[])[] Presets = { ("Neutre", new double[10]), ("Graves", new double[] { 6, 5, 4, 2, 0, 0, 0, 0, 0, 0 }), ("Voix", new double[] { -3, -2, 0, 2, 4, 4, 3, 1, 0, -1 }), ("Aigus", new double[] { 0, 0, 0, 0, 0, 1, 2, 4, 5, 6 }), ("Fête", new double[] { 5, 4, 2, 0, -1, 0, 2, 3, 4, 4 }) };
    readonly Slider[] _s = new Slider[10]; bool _quiet; static Player P => Hub.Player;
    public EqBars()
    {
        var w = new WrapPanel(); foreach (var (n, g) in Presets) w.Children.Add(new Press(Ui.Text(n, 14), () => P.SetEq(g)) { Background = Ui.Soft, CornerRadius = new(18), Padding = new(14, 9), Margin = new(0, 4, 8, 4) }); Children.Add(w); var bars = new Grid { ColumnDefinitions = new("*,*,*,*,*,*,*,*,*,*"), Height = 190, Margin = new(0, 4), ClipToBounds = false };
        for (int i = 0; i < 10; i++) { int b = i; var s = _s[i] = new Slider { Orientation = Orientation.Vertical, Minimum = -12, Maximum = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(-10, 0), Height = 150 }; double hz = Engine.Bands[i]; Avalonia.Automation.AutomationProperties.SetName(s, $"{hz} hertz"); s.ValueChanged += (_, _) => { if (_quiet) return; var v = (double[])Hub.S.Eq.Clone(); v[b] = Math.Round(s.Value, 1); P.SetEq(v); }; var l = new TextBlock { Text = hz >= 1000 ? $"{hz / 1000:0}k" : $"{hz:0}", FontSize = 11, Foreground = Ui.Ink3, HorizontalAlignment = HorizontalAlignment.Center }; bars.Children.Add(Ui.Stack(2, s, l).At(i)); }
        Children.Add(bars);
    }
    void Sync() { _quiet = true; for (int i = 0; i < 10; i++) if (Math.Abs(_s[i].Value - Hub.S.Eq[i]) > .06) _s[i].Value = Hub.S.Eq[i]; _quiet = false; }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); P.FxChanged += Sync; Sync(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); P.FxChanged -= Sync; }
}
