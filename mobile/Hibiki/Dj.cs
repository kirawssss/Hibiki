using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Hibiki.Audio;
using Hibiki.Core;

namespace Hibiki.UI;

/// <summary>Sous la lecture : le titre qui arrive, la façon d'y passer, et le bouton pour y aller tout de suite.</summary>
public sealed class DjBar : Border
{
    static Player P => Hub.Player; readonly TextBlock _next = Ui.Text("", 14, null, FontWeight.SemiBold), _how = Ui.Text("", 12.5, Ui.Ink2); readonly Press _go;
    public DjBar()
    {
        var t = Ui.Stack(1, _next, _how); t.VerticalAlignment = VerticalAlignment.Center; var text = new Press(t, Sheets.Dj, .985); Avalonia.Automation.AutomationProperties.SetName(text, "Réglages du mode DJ");
        _go = Ui.Pill("Enchaîner", () => { Device.It.Tick(); P.MixNow(); Sync(); }, true); _go.Height = 38; _go.CornerRadius = new(19); _go.VerticalAlignment = VerticalAlignment.Center; Avalonia.Automation.AutomationProperties.SetName(_go, "Enchaîner maintenant");
        Background = Ui.Soft; CornerRadius = new(18); Padding = new(14, 8, 8, 8); Child = Ui.Cols("*,Auto", text.M(0, 0, 10), _go);
    }
    public void Sync() { _next.Text = P.Coming is { } t ? "Ensuite : " + t.Title : "Rien après ce titre"; _how.Text = P.DjLine; _go.IsEnabled = !P.Mixing && P.Coming != null; _go.Opacity = _go.IsEnabled ? 1 : .45; }
}

/// <summary>Panneau du mode DJ : marche, passage prévu, où enchaîner et avec quels gestes.</summary>
public sealed class DjPanel : StackPanel
{
    static Player P => Hub.Player; static Settings S => Hub.S; Action? _sync; bool _quiet;
    public DjPanel()
    {
        Spacing = 10; var on = new ToggleSwitch { OnContent = null, OffContent = null, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center }; Avalonia.Automation.AutomationProperties.SetName(on, "Mode DJ"); on.IsCheckedChanged += (_, _) => { if (!_quiet) P.SetDj(on.IsChecked == true); }; _sync += () => on.IsChecked = S.Dj;
        Children.Add(Ui.Cols("*,Auto", Ui.Text("Hibiki choisit dans la file le titre qui s'enchaîne le mieux, et passe de l'un à l'autre comme un DJ.", 14, Ui.Ink2, wrap: true).M(0, 0, 14), on));
        var bar = new DjBar(); Children.Add(bar); var more = new StackPanel { Spacing = 8 }; Children.Add(more); _sync += () => { bar.IsVisible = more.IsVisible = S.Dj; bar.Sync(); };
        var thrift = Ui.Text("", 13, Ui.Ink3, wrap: true); more.Children.Add(thrift); _sync += () => { thrift.IsVisible = !P.MayCompare(); thrift.Text = (Device.It.Metered ? "En données mobiles" : "En économie d'énergie") + ", Hibiki choisit parmi les titres qu'il connaît déjà, sans en télécharger d'autres pour comparer."; };
        var help = Ui.Text("", 13, Ui.Ink3, wrap: true); Head("Où enchaîner"); Chips(new[] { ("Vers la fin", (Func<bool>)(() => S.DjWhere == 0), (Action)(() => P.SetDjWhere(0))), ("Partout", () => S.DjWhere == 1, () => P.SetDjWhere(1)), ("Courts extraits", () => S.DjWhere == 2, () => P.SetDjWhere(2)) }); more.Children.Add(help);
        _sync += () => help.Text = S.DjWhere switch { 0 => "Les titres passent presque en entier.", 1 => "Au moins la moitié du titre, puis au meilleur moment.", _ => "Environ une minute par titre." };
        Head("Gestes autorisés"); var moves = new List<(string, Func<bool>, Action)>(); foreach (var m in new[] { Moves.Mix, Moves.Filter, Moves.Cut, Moves.Echo, Moves.Roll, Moves.Brake }) { var k = m; moves.Add((Player.Name(k), () => (P.MovesOn & k) != 0, () => P.SetDjMove(k, (P.MovesOn & k) == 0))); } Chips(moves);
        void Head(string t) => more.Children.Add(Ui.Text(t, 15.5, null, FontWeight.SemiBold).M(0, 8, 0, 0));
        void Chips(IEnumerable<(string text, Func<bool> lit, Action tap)> all)
        {
            var w = new WrapPanel(); foreach (var (text, lit, tap) in all)
            {
                var t = Ui.Text(text, 14, null, FontWeight.SemiBold); var b = new Press(t, () => { Device.It.Tick(); tap(); Sync(); }) { CornerRadius = new(19), Padding = new(15, 10), Margin = new(0, 0, 8, 8) }; Avalonia.Automation.AutomationProperties.SetName(b, text);
                _sync += () => { bool l = lit(); b.Background = l ? Ui.AccentGrad : Ui.Soft; t.Foreground = l ? Ui.OnAccent : Ui.Ink; Avalonia.Automation.AutomationProperties.SetItemStatus(b, l ? "Activé" : "Désactivé"); }; w.Children.Add(b);
            }
            more.Children.Add(w);
        }
    }
    void Sync() { _quiet = true; _sync?.Invoke(); _quiet = false; }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); P.QueueChanged += Sync; P.StateChanged += Sync; Sync(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); P.QueueChanged -= Sync; P.StateChanged -= Sync; }
}
