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
        Spacing = full ? 6 : 2; Margin = new(0, 2, 0, 2); if (full) Chips(full); Slide("Basses", 0, Fx.MaxBass, () => S.BassBoost, v => P.SetFx(bass: v), v => $"{v * 100:0} %", v => v > 1);
        if (full) { Slide("Vitesse", Fx.MinSpeed, Fx.MaxSpeed, () => S.Speed, v => P.SetFx(speed: Math.Abs(v - 1) < .025 ? 1 : v), v => $"×{v:0.00}"); Slide("Réverb", 0, 1, () => S.Reverb, v => P.SetFx(reverb: v), v => $"{v * 100:0} %"); Children.Add(Ui.Pill("Tout remettre à zéro", () => P.SetFx(0, 1, 0)).M(0, 10)); } else Chips(full);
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
    void Slide(string name, double min, double max, Func<double> get, Action<double> set, Func<double, string> show, Func<double, bool>? hot = null)
    {
        var s = new Slider { Minimum = min, Maximum = max, VerticalAlignment = VerticalAlignment.Center }; Avalonia.Automation.AutomationProperties.SetName(s, name); var v = Ui.Text("", 13.5, Ui.Ink2); v.Width = 52; v.TextAlignment = TextAlignment.Right; var n = Ui.Text(name, 14.5); n.Width = 62; s.ValueChanged += (_, _) => { if (!_quiet) set(Math.Round(s.Value, 2)); };
        _sync += () => { if (Math.Abs(s.Value - get()) > .006) s.Value = get(); v.Text = show(get()); v.Foreground = hot?.Invoke(get()) == true ? Hot : Ui.Ink2; }; Children.Add(Ui.Cols("Auto,*,Auto", n, s.M(8, 0, 4, 0), v));
    }
    void Sync() { _quiet = true; _sync?.Invoke(); _quiet = false; }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); P.FxChanged += Sync; Sync(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); P.FxChanged -= Sync; }
}
