using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Hibiki.Audio;
using Hibiki.Core;

namespace Hibiki.UI;

/// <summary>Effets à côté des boutons de lecture : jauge de basses à gauche, ambiances à droite, et un panneau pour tout régler.</summary>
public sealed class FxBar
{
    /// <summary>En dessous de cette largeur de fenêtre, il ne reste que le bouton « Effets ».</summary>
    public const double Wide = 1300, Middle = 712; const double Side = 230;
    static readonly Brush Hot = Ui.Frozen("#FF8A5C");
    readonly Player _p; public Grid Left { get; } = new() { Width = Side }; public Grid Right { get; } = new() { Width = Side };
    readonly StackPanel _gauge = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 8, 0) }, _modes = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0, 0, 0) };
    readonly List<Action> _sync = new(); readonly Popup _pop; readonly Button _open, _small; DateTime _closed; bool _quiet; double _last = 1;
    public FrameworkElement Panel { get; } public bool IsOpen => _pop.IsOpen;

    public FxBar(Player p)
    {
        _p = p; var name = Chip("Basses", "Allume ou coupe les basses. La molette règle aussi la jauge.", () => { if (_p.Store.Settings.BassBoost > 0) { _last = _p.Store.Settings.BassBoost; _p.SetFx(bass: 0); } else _p.SetFx(bass: _last); }, () => _p.Store.Settings.BassBoost > 0);
        var bass = BassSlider(112); var val = Value(() => Percent(_p.Store.Settings.BassBoost), () => _p.Store.Settings.BassBoost > 1); _gauge.Children.Add(name); _gauge.Children.Add(bass); _gauge.Children.Add(val); Left.Children.Add(_gauge); Wheel(_gauge, bass);
        foreach (var x in Presets()) _modes.Children.Add(x); _open = Ui.IconButton("\uE9E9", "Régler les effets", Toggle, 28, 14); _modes.Children.Add(_open); Right.Children.Add(_modes);
        _small = Chip("Effets", "Basses, speed up, slowed, nightcore", Toggle, () => _p.Store.Settings is var s && (s.BassBoost > 0 || s.Speed != 1 || s.Reverb > 0)); _small.HorizontalAlignment = HorizontalAlignment.Left; _small.VerticalAlignment = VerticalAlignment.Center; _small.Margin = new(6, 0, 0, 0); Right.Children.Add(_small);
        Panel = Build(); _pop = new Popup { Child = Panel, StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Top, VerticalOffset = -10, PopupAnimation = Ui.Motion ? PopupAnimation.Fade : PopupAnimation.None }; _pop.Closed += (_, _) => _closed = DateTime.Now;
        p.FxChanged += Sync; Sync(); Fit(1320);
    }

    public void Fit(double width) { bool wide = width >= Wide; Left.Width = Right.Width = wide ? Side : 76; _gauge.Visibility = _modes.Visibility = wide ? Visibility.Visible : Visibility.Collapsed; _small.Visibility = wide ? Visibility.Collapsed : Visibility.Visible; _pop.IsOpen = false; }
    void Toggle() { if ((DateTime.Now - _closed).TotalMilliseconds < 250) return; _pop.PlacementTarget = _small.IsVisible ? _small : _open; _pop.IsOpen = !_pop.IsOpen; }
    void Sync() { _quiet = true; foreach (var a in _sync) a(); _quiet = false; }

    static string Percent(double v) => $"{v * 100:0} %";

    IEnumerable<Button> Presets() => Fx.Presets.Select(x => Chip(x.name, x.help, () => _p.TogglePreset(x.name), () => _p.FxName == x.name));

    Button Chip(string text, string help, Action click, Func<bool> lit)
    {
        var b = new Button { Style = Ui.Res<Style>("PillBtn"), Content = text, Height = 30, FontSize = 12, Padding = new(7, 0, 7, 0), Margin = new(0, 0, 4, 0), ToolTip = help }; AutomationProperties.SetName(b, text); AutomationProperties.SetHelpText(b, help); b.Click += (_, _) => click();
        _sync.Add(() => { bool on = lit(); AutomationProperties.SetItemStatus(b, on ? "Activé" : "Désactivé"); if (on) { b.SetResourceReference(Control.BackgroundProperty, "AccentGrad"); b.Foreground = Ui.Res<Brush>("OnAccent"); } else { b.ClearValue(Control.BackgroundProperty); b.ClearValue(Control.ForegroundProperty); } }); return b;
    }
    TextBlock Value(Func<string> text, Func<bool>? hot = null) { var t = Ui.Text("", 12, "Ink2"); t.Width = 44; t.TextAlignment = TextAlignment.Right; t.VerticalAlignment = VerticalAlignment.Center; _sync.Add(() => { t.Text = text(); t.Foreground = hot?.Invoke() == true ? Hot : Ui.Res<Brush>("Ink2"); }); return t; }
    Slider Slide(string name, double min, double max, double step, double width, Func<double> get, Action<double> set)
    {
        var s = new Slider { Minimum = min, Maximum = max, Width = width, SmallChange = step, LargeChange = step * 5, VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(s, name); s.ValueChanged += (_, e) => { if (!_quiet) set(Math.Round(e.NewValue / .01) * .01); }; _sync.Add(() => { if (Math.Abs(s.Value - get()) > .006) s.Value = get(); }); return s;
    }
    Slider BassSlider(double w) { var s = Slide("Basses", 0, Fx.MaxBass, .05, w, () => _p.Store.Settings.BassBoost, v => _p.SetFx(bass: v)); s.ToolTip = "Léger au début, ça sature après 100 %, et tout à droite c'est l'extrême"; return s; }
    static void Wheel(UIElement on, Slider s) => on.PreviewMouseWheel += (_, e) => { s.Value += Math.Sign(e.Delta) * .05; e.Handled = true; };

    Border Build()
    {
        var s = new StackPanel { Width = 330 }; s.Children.Add(Ui.Text("Effets", 18, "Ink", FontWeights.SemiBold)); var chips = new WrapPanel { Margin = new(0, 12, 0, 6) }; foreach (var b in Presets()) { b.Height = 34; b.FontSize = 13; b.Padding = new(14, 0, 14, 0); b.Margin = new(0, 0, 8, 6); chips.Children.Add(b); } s.Children.Add(chips);
        void Row(string t, Slider sl, TextBlock v) { var g = new Grid { Margin = new(0, 7, 0, 7) }; g.ColumnDefinitions.Add(new() { Width = new(86) }); g.ColumnDefinitions.Add(new()); g.ColumnDefinitions.Add(new() { Width = new(50) }); var n = Ui.Text(t, 13.5); n.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(n); sl.Width = double.NaN; Grid.SetColumn(sl, 1); g.Children.Add(sl); Grid.SetColumn(v, 2); g.Children.Add(v); g.Background = Brushes.Transparent; Wheel(g, sl); s.Children.Add(g); }
        var st = _p.Store.Settings; Row("Basses", BassSlider(0), Value(() => Percent(_p.Store.Settings.BassBoost), () => _p.Store.Settings.BassBoost > 1));
        Row("Vitesse", Slide("Vitesse", Fx.MinSpeed, Fx.MaxSpeed, .05, 0, () => _p.Store.Settings.Speed, v => _p.SetFx(speed: Math.Abs(v - 1) < .025 ? 1 : v)), Value(() => $"×{_p.Store.Settings.Speed:0.00}"));
        Row("Réverb", Slide("Réverbération", 0, 1, .05, 0, () => _p.Store.Settings.Reverb, v => _p.SetFx(reverb: v)), Value(() => Percent(_p.Store.Settings.Reverb)));
        var off = Ui.Pill("Tout remettre à zéro", () => _p.SetFx(0, 1, 0)); off.Height = 34; off.FontSize = 13; off.HorizontalAlignment = HorizontalAlignment.Left; off.Margin = new(0, 10, 0, 0); s.Children.Add(off);
        var box = new Border { Background = Ui.Frozen("#FF1A1228"), BorderBrush = Ui.Frozen("#2CFFFFFF"), BorderThickness = new(1), CornerRadius = new(20), Padding = new(20), Child = s }; TextElementFont(box); return box;
    }
    // Un panneau flottant n'hérite pas de la police de la fenêtre.
    static void TextElementFont(Border b) { System.Windows.Documents.TextElement.SetFontFamily(b, Ui.Res<FontFamily>("Font")); System.Windows.Documents.TextElement.SetForeground(b, Ui.Res<Brush>("Ink")); TextOptions.SetTextRenderingMode(b, TextRenderingMode.Grayscale); }
}
