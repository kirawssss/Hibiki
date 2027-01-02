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
        _small = Chip("Effets", "Basses, speed up, slowed, nightcore", Toggle, () => _p.Store.Settings is var s && (s.BassBoost > 0 || s.Speed != 1 || s.Reverb > 0 || s.Eq.Any(g => g != 0))); _small.HorizontalAlignment = HorizontalAlignment.Left; _small.VerticalAlignment = VerticalAlignment.Center; _small.Margin = new(6, 0, 0, 0); Right.Children.Add(_small);
        Panel = Build(); _pop = new Popup { Child = Panel, StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Top, VerticalOffset = -10, PopupAnimation = Ui.Motion ? PopupAnimation.Fade : PopupAnimation.None }; _pop.Closed += (_, _) => _closed = DateTime.Now;
        p.FxChanged += Sync; Sync(); Fit(1320);
    }

    public void Fit(double width) { bool wide = width >= Wide; Left.Width = Right.Width = wide ? Side : 76; _gauge.Visibility = _modes.Visibility = wide ? Visibility.Visible : Visibility.Collapsed; _small.Visibility = wide ? Visibility.Collapsed : Visibility.Visible; _pop.IsOpen = false; }
    void Toggle() { if ((DateTime.Now - _closed).TotalMilliseconds < 250) return; _pop.PlacementTarget = _small.IsVisible ? _small : _open; _pop.IsOpen = !_pop.IsOpen; }
    void Sync() { _quiet = true; foreach (var a in _sync.ToArray()) a(); _quiet = false; }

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

    Button Big(Button b) { b.Height = 32; b.FontSize = 13; b.Padding = new(13, 0, 13, 0); b.Margin = new(0, 0, 7, 7); return b; }
    Border Build()
    {
        var st = _p.Store.Settings; var s = new StackPanel { Width = 400 }; var head = new Grid { Margin = new(0, 0, 0, 12) }; head.Children.Add(Ui.Text("Effets", 18, "Ink", FontWeights.SemiBold)); head.Children.Add(Hold()); s.Children.Add(head);
        var chips = new WrapPanel(); foreach (var b in Presets()) chips.Children.Add(Big(b)); var mine = new WrapPanel(); s.Children.Add(chips); s.Children.Add(mine);
        // Les effets enregistrés : la liste n'est refaite que si elle a changé.
        List<FxPreset> shown = new(); var lit = new List<Action>();
        _sync.Add(() =>
        {
            if (!shown.SequenceEqual(st.FxPresets)) { shown = st.FxPresets.ToList(); mine.Children.Clear(); int from = _sync.Count; foreach (var x in shown) mine.Children.Add(Big(Chip(x.Name.Length > 28 ? x.Name[..27] + "…" : x.Name, Tell(x), () => _p.TogglePreset(x), () => _p.Wearing(x)))); lit = _sync.GetRange(from, _sync.Count - from); _sync.RemoveRange(from, _sync.Count - from); }
            foreach (var a in lit) a(); mine.Visibility = shown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        });
        void Row(string t, Slider sl, TextBlock v, double rest) { var g = new Grid { Margin = new(0, 6, 0, 6) }; g.ColumnDefinitions.Add(new() { Width = new(74) }); g.ColumnDefinitions.Add(new()); g.ColumnDefinitions.Add(new() { Width = new(50) }); var n = Ui.Text(t, 13.5); n.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(n); sl.Width = double.NaN; sl.MouseDoubleClick += (_, e) => { sl.Value = rest; e.Handled = true; }; Grid.SetColumn(sl, 1); g.Children.Add(sl); Grid.SetColumn(v, 2); g.Children.Add(v); g.Background = Brushes.Transparent; Wheel(g, sl); s.Children.Add(g); }
        Row("Basses", BassSlider(0), Value(() => Percent(st.BassBoost), () => st.BassBoost > 1), 0);
        var styles = new WrapPanel { Margin = new(0, 2, 0, 2) }; foreach (int k in Fx.Order) { var b = Big(Chip(Fx.Styles[k].name, Fx.Styles[k].help, () => _p.SetStyle(k), () => st.BassStyle == k && st.BassBoost > 0)); b.Height = 28; b.FontSize = 12; b.Padding = new(11, 0, 11, 0); b.Margin = new(0, 0, 6, 4); styles.Children.Add(b); } s.Children.Add(styles);
        Row("Vitesse", Slide("Vitesse", Fx.MinSpeed, Fx.MaxSpeed, .05, 0, () => st.Speed, v => _p.SetFx(speed: Math.Abs(v - 1) < .025 ? 1 : v)), Value(() => $"×{st.Speed:0.00}"), 1);
        Row("Réverb", Slide("Réverbération", 0, 1, .05, 0, () => st.Reverb, v => _p.SetFx(reverb: v)), Value(() => Percent(st.Reverb)), 0);
        s.Children.Add(new EqView { Height = 150, Margin = new(0, 8, 0, 8) }.Bind(_p)); var eqs = new WrapPanel(); foreach (var (n, g) in EqView.Presets) { var b = Big(Chip(n, "Égaliseur : " + n.ToLowerInvariant(), () => _p.SetEq(g), () => st.Eq.SequenceEqual(g))); b.Height = 28; b.FontSize = 12; b.Padding = new(10, 0, 10, 0); b.Margin = new(0, 0, 5, 5); eqs.Children.Add(b); } s.Children.Add(eqs);
        var foot = new WrapPanel { Margin = new(0, 8, 0, 0) }; var off = Big(Ui.Pill("Tout remettre à zéro", () => _p.ResetFx())); var keep = Big(Ui.Pill("Enregistrer cet effet", () => _ = Keep(), true)); var drop = Big(Ui.Pill("", () => { if (st.FxPresets.Find(_p.Wearing) is { } x) { _p.DeletePreset(x); MainWindow.It.Say($"« {x.Name} » supprimé", "Annuler", () => { st.FxPresets.Add(x); _p.SetFx(); }); } })); foot.Children.Add(keep); foot.Children.Add(drop); foot.Children.Add(off); s.Children.Add(foot);
        _sync.Add(() => { bool any = st.BassBoost > 0 || st.Speed != 1 || st.Reverb > 0 || st.Eq.Any(g => g != 0); var worn = st.FxPresets.Find(_p.Wearing); off.IsEnabled = any; off.Opacity = any ? 1 : .45; keep.IsEnabled = any; keep.Opacity = any ? 1 : .45; keep.Visibility = any && worn != null ? Visibility.Collapsed : Visibility.Visible; drop.Visibility = any && worn != null ? Visibility.Visible : Visibility.Collapsed; if (worn != null) drop.Content = "Supprimer cet effet"; });
        var box = new Border { Background = Ui.Frozen("#FF1A1228"), BorderBrush = Ui.Frozen("#2CFFFFFF"), BorderThickness = new(1), CornerRadius = new(20), Padding = new(20, 18, 20, 12), Child = s }; TextElementFont(box); return box;
    }
    static string Tell(FxPreset x) => string.Join(", ", new[] { x.Bass > 0 ? $"basses {Percent(x.Bass)} ({Fx.Styles[Math.Clamp(x.Style, 0, Fx.Styles.Count - 1)].name})" : "", x.Speed != 1 ? $"vitesse ×{x.Speed:0.00}" : "", x.Reverb > 0 ? $"réverb {Percent(x.Reverb)}" : "", x.Eq != null ? "égaliseur" : "" }.Where(t => t.Length > 0));
    async System.Threading.Tasks.Task Keep()
    {
        _pop.IsOpen = false; if (await MainWindow.It.Ask("Enregistrer cet effet", "Nom de l'effet", "Mon effet " + (_p.Store.Settings.FxPresets.Count + 1)) is not { } n) return; n = Store.Cut(n, 40);
        if (_p.Store.Settings.FxPresets.Any(x => x.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase)) && !await MainWindow.It.Confirm("Remplacer cet effet ?", $"« {n} » existe déjà.", "Remplacer")) return; _p.SavePreset(n); MainWindow.It.Say($"« {n} » est enregistré dans les effets");
    }
    /// <summary>Tant qu'il est tenu, on entend le son sans aucun effet.</summary>
    Button Hold()
    {
        var b = Ui.Pill("Son d'origine", () => { }); b.Height = 30; b.FontSize = 12.5; b.Padding = new(12, 0, 12, 0); b.HorizontalAlignment = HorizontalAlignment.Right; b.ToolTip = "Garde le bouton appuyé pour comparer"; bool on = false; void Set(bool v) { if (on == v) return; on = v; _p.Bypass(v); }
        b.PreviewMouseLeftButtonDown += (_, _) => Set(true); b.PreviewMouseLeftButtonUp += (_, _) => Set(false); b.LostMouseCapture += (_, _) => Set(false); b.PreviewKeyDown += (_, e) => { if (e.Key is Key.Space or Key.Enter) Set(true); }; b.PreviewKeyUp += (_, _) => Set(false); b.LostKeyboardFocus += (_, _) => Set(false); b.Unloaded += (_, _) => Set(false); return b;
    }
    // Un panneau flottant n'hérite pas de la police de la fenêtre.
    static void TextElementFont(Border b) { System.Windows.Documents.TextElement.SetFontFamily(b, Ui.Res<FontFamily>("Font")); System.Windows.Documents.TextElement.SetForeground(b, Ui.Res<Brush>("Ink")); TextOptions.SetTextRenderingMode(b, TextRenderingMode.Grayscale); }
}
