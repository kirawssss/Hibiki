using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Input.Platform;
using Avalonia.Platform;
using Hibiki.Core;

namespace Hibiki.UI;

public sealed class Reglages : StackPanel
{
    static Settings S => Hub.S; static void Save() { Hub.Store.Save(); Hub.Player.Apply(); }
    public Reglages()
    {
        Margin = new(0, 0, 0, 10); Children.Add(Shell.Line(Ico.Brush, "Icône de l'appli", Icons.All.FirstOrDefault(i => i.key == Device.It.Icon).name ?? "", Shell.It.GoIcons));
        Head("Lecture"); Slide("Fondu entre les titres", 0, 12, S.Crossfade, v => v < .5 ? "Aucun" : $"{v:0} s", v => { S.Crossfade = Math.Round(v); Save(); }); Switch("Volume égal", "Tous les titres au même niveau sonore.", S.Normalize, v => { S.Normalize = v; Save(); }); Switch("Lecture continue", "Des titres qui te ressemblent à la fin de la file.", S.Autoplay, v => { S.Autoplay = v; Save(); }); Eq();
        Head("Recommandations"); Slide("Découvertes", 0, 1, S.Discovery, v => $"{10 + 40 * v:0} %", v => { S.Discovery = v; Hub.Store.Save(); }); Button("Oublier mes goûts", () => Sheets.Confirm("Oublier tes goûts ?", "Hibiki repartira de zéro pour ses propositions. Tes playlists et tes titres aimés ne changent pas.", "Oublier", () => { Hub.Taste.Forget(); Shell.It.Say("C'est oublié"); }));
        Head("Données et stockage"); Switch("Télécharger en Wi-Fi seulement", "L'écoute, elle, marche aussi en données mobiles.", S.WifiOnly, v => { S.WifiOnly = v; Hub.Store.Save(); Hub.Offline.Resume(); }); Switch("Mode hors ligne", "N'utilise que les titres téléchargés.", S.OfflineMode, v => Hub.Offline.SetMode(v)); Slide("Espace pour l'écoute rapide", .25, 5, S.CacheGb, v => $"{v:0.0} Go", v => { S.CacheGb = Math.Round(v * 4) / 4; Hub.Store.Save(); });
        Button($"Vider l'écoute rapide ({Hub.Cache.Size() / 1e6:0} Mo)", () => { Hub.Cache.Trim(0); Shell.It.Say("Espace libéré. Tes téléchargements sont gardés."); });
        Head("Apparence"); Switch("Couleurs de la pochette", "Le fond suit le titre en cours.", S.CoverColors, v => { S.CoverColors = v; Hub.Store.Save(); Shell.It.Recolor(); }); Switch("Animations", "", S.Motion, v => { S.Motion = v; Hub.Store.Save(); });
        Head("Un souci ?"); var result = Ui.Text("", 13, Ui.Ink2, wrap: true).M(20, 4); Press test = null!; bool busy = false; string report = "";
        test = Ui.Pill("Tester la lecture", async () => { if (busy) return; busy = true; report = ""; await Diagnostic.Run(s => Avalonia.Threading.Dispatcher.UIThread.Post(() => { report += s + "\n"; result.Text = report; })); busy = false; }); Children.Add(test.M(18, 8)); Children.Add(result);
        Button("Copier le diagnostic", async () => { try { await TopLevel.GetTopLevel(this)!.Clipboard!.SetTextAsync(Diagnostic.Text(report)); Shell.It.Say("Diagnostic copié"); } catch (Exception e) { Log.Write("Copie", e); Shell.It.Say("La copie n'a pas marché. Fais une capture d'écran."); } });
        Children.Add(Ui.Text($"Hibiki {Updater.Current}", 13, Ui.Ink3).M(20, 26, 20, 4));
    }
    void Head(string t) => Children.Add(Blocs.Make(new Head(t)));
    void Button(string t, Action a) => Children.Add(Ui.Pill(t, a).M(18, 8));
    void Switch(string t, string sub, bool on, Action<bool> set)
    {
        var s = new ToggleSwitch { IsChecked = on, OnContent = null, OffContent = null, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center }; Avalonia.Automation.AutomationProperties.SetName(s, t); s.IsCheckedChanged += (_, _) => set(s.IsChecked == true); var x = Ui.Stack(2, Ui.Text(t, 16, wrap: true)); if (sub.Length > 0) x.Children.Add(Ui.Text(sub, 13, Ui.Ink3, wrap: true)); x.VerticalAlignment = VerticalAlignment.Center; var g = Ui.Cols("*,Auto", x, s).M(18, 8, 14, 8); Children.Add(g);
    }
    void Slide(string t, double min, double max, double v, Func<double, string> show, Action<double> set)
    {
        var n = Ui.Text(show(v), 14, Ui.Ink2); var s = new Slider { Minimum = min, Maximum = max, Value = v }; Avalonia.Automation.AutomationProperties.SetName(s, t); s.ValueChanged += (_, _) => { n.Text = show(s.Value); set(s.Value); }; Children.Add(Ui.Stack(0, Ui.Cols("*,Auto", Ui.Text(t, 16), n), s).M(18, 8, 18, 4));
    }
    static readonly (string, double[])[] Presets = { ("Neutre", new double[10]), ("Graves", new double[] { 6, 5, 4, 2, 0, 0, 0, 0, 0, 0 }), ("Voix", new double[] { -3, -2, 0, 2, 4, 4, 3, 1, 0, -1 }), ("Aigus", new double[] { 0, 0, 0, 0, 0, 1, 2, 4, 5, 6 }), ("Fête", new double[] { 5, 4, 2, 0, -1, 0, 2, 3, 4, 4 }) };
    void Eq()
    {
        var w = new WrapPanel { Margin = new(14, 4) }; var bars = new Grid { ColumnDefinitions = new("*,*,*,*,*,*,*,*,*,*"), Height = 190, Margin = new(12, 4), ClipToBounds = false }; var sl = new List<Slider>(); bool quiet = false; Children.Add(Ui.Text("Égaliseur", 16).M(18, 12, 18, 2));
        for (int i = 0; i < 10; i++) { int b = i; var s = new Slider { Orientation = Orientation.Vertical, Minimum = -12, Maximum = 12, Value = S.Eq[i], HorizontalAlignment = HorizontalAlignment.Center, Margin = new(-10, 0), Height = 150 }; double hz = Audio.Engine.Bands[i]; Avalonia.Automation.AutomationProperties.SetName(s, $"{hz} hertz"); s.ValueChanged += (_, _) => { if (quiet) return; S.Eq[b] = s.Value; Save(); }; sl.Add(s); var l = new TextBlock { Text = hz >= 1000 ? $"{hz / 1000:0}k" : $"{hz:0}", FontSize = 11, Foreground = Ui.Ink3, HorizontalAlignment = HorizontalAlignment.Center }; bars.Children.Add(Ui.Stack(2, s, l).At(i)); }
        foreach (var (n, g) in Presets) w.Children.Add(new Press(Ui.Text(n, 14), () => { quiet = true; for (int i = 0; i < 10; i++) { S.Eq[i] = g[i]; sl[i].Value = g[i]; } quiet = false; Save(); }) { Background = Ui.Soft, CornerRadius = new(18), Padding = new(14, 9), Margin = new(4) }); Children.Add(w); Children.Add(bars);
    }
}

/// <summary>Choix de l'icône affichée sur l'écran d'accueil du téléphone.</summary>
public sealed class ChoixIcone : StackPanel
{
    public ChoixIcone()
    {
        Spacing = 14; Margin = new(18, 4, 18, 20); Children.Add(Ui.Text("L'icône change sur l'écran d'accueil du téléphone. Android peut revenir à l'accueil à ce moment-là : la musique continue, rouvre simplement Hibiki. Un raccourci déjà posé peut être à remettre.", 14.5, Ui.Ink2, wrap: true)); var g = new Avalonia.Controls.Primitives.UniformGrid { Columns = 3 }; g.SizeChanged += (_, e) => g.Columns = Math.Max(3, (int)(e.NewSize.Width / 130)); Children.Add(g); var all = new List<(string key, Border ring, TextBlock name)>(); bool busy = false;
        void Mark(string on) { foreach (var (k, r, n) in all) { r.BorderBrush = k == on ? Ui.Accent : Brushes.Transparent; n.Foreground = k == on ? Ui.Ink : Ui.Ink2; n.FontWeight = k == on ? FontWeight.Bold : FontWeight.Normal; } }
        foreach (var (key, name) in Icons.All)
        {
            var img = new Border { Width = 82, Height = 82, CornerRadius = new(19), ClipToBounds = true, BorderBrush = Ui.Line, BorderThickness = new(1), Background = new ImageBrush(new Bitmap(AssetLoader.Open(new Uri($"avares://Hibiki.Commun/Assets/{key}.png")))) { Stretch = Stretch.UniformToFill } }; var ring = new Border { Child = img, Padding = new(4), BorderThickness = new(2.5), CornerRadius = new(25), HorizontalAlignment = HorizontalAlignment.Center }; var n = Ui.Text(name, 14, Ui.Ink2); n.HorizontalAlignment = HorizontalAlignment.Center; all.Add((key, ring, n));
            var p = new Press(Ui.Stack(6, ring, n), async () => { if (busy || Device.It.Icon == key) return; busy = true; try { if (await Device.It.SetIcon(key)) { Mark(key); Shell.It.Say($"Icône « {name} » choisie"); } else Shell.It.Say("Ce téléphone n'a pas accepté le changement d'icône"); } catch (Exception e) { Log.Write("Icône", e); Shell.It.Say("L'icône n'a pas pu être changée"); } busy = false; }) { Margin = new(0, 8) }; Avalonia.Automation.AutomationProperties.SetName(p, "Icône " + name); g.Children.Add(p);
        }
        Mark(Device.It.Icon);
    }
}
