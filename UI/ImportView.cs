using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Hibiki.Core;

namespace Hibiki.UI;

/// <summary>Page « Importer de Spotify » : par lien, ou par fichier pour tout récupérer d'un coup.</summary>
public sealed class ImportPage : StackPanel
{
    static MainWindow W => MainWindow.It;
    public ImportPage()
    {
        Margin = new(4, 0, 4, 30); MaxWidth = 760; HorizontalAlignment = HorizontalAlignment.Left; TextBlock Note(string t, double top = 4) { var x = Ui.Text(t, 14, "Ink2"); x.TextWrapping = TextWrapping.Wrap; x.Margin = new(0, top, 0, 0); x.LineHeight = 21; return x; }
        StackPanel Card(string title, string note) { var s = new StackPanel(); s.Children.Add(Ui.Text(title, 17, "Ink", FontWeights.SemiBold)); s.Children.Add(Note(note, 6)); Children.Add(new Border { CornerRadius = new(20), Background = Ui.Res<Brush>("Glass"), BorderBrush = Ui.Res<Brush>("Line"), BorderThickness = new(1), Padding = new(22), Margin = new(0, 0, 0, 14), Child = s }); return s; }
        var a = Card("Avec des liens", "Dans Spotify, ouvre une playlist publique, puis « Partager » et « Copier le lien ». Tu peux coller plusieurs liens, un par ligne. Spotify ne montre que les 100 premiers titres de chaque playlist.");
        var t = new TextBox { Style = Ui.Res<Style>("Input"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = 6000, VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalAlignment = VerticalAlignment.Stretch }; AutomationProperties.SetName(t, "Liens des playlists"); a.Children.Add(new Border { Height = 92, CornerRadius = new(12), Background = Ui.Res<Brush>("Hover"), BorderBrush = Ui.Frozen("#30FFFFFF"), BorderThickness = new(1), Padding = new(12, 8, 8, 8), Margin = new(0, 14, 0, 12), Child = t });
        var go = Ui.Pill("Importer", async () => { var l = t.Text.Split(new[] { '\n', '\r', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList(); if (l.Count == 0) { W.Say("Colle d'abord un lien de playlist"); return; } await W.ImportLinks(l); }, true); go.HorizontalAlignment = HorizontalAlignment.Left; a.Children.Add(go);
        var b = Card("Avec un fichier : tout, sans limite", "Pour les playlists privées, les titres aimés et les playlists de plus de 100 titres. Hibiki lit :");
        b.Children.Add(Note("•  les fichiers CSV ou ZIP d'un outil d'export de playlists ;", 8)); b.Children.Add(Note("•  tes données Spotify : sur le site de Spotify, « Compte », « Confidentialité du compte », « Télécharger tes données ». Spotify les envoie par e-mail, souvent après quelques jours.")); var f = Ui.Pill("Choisir un fichier", W.PickImport, true); f.HorizontalAlignment = HorizontalAlignment.Left; f.Margin = new(0, 14, 0, 0); b.Children.Add(f);
        Children.Add(Note("Hibiki cherche ensuite chaque titre un par un, environ 40 par minute. Tu peux écouter de la musique pendant ce temps, et un import coupé se reprend depuis sa playlist."));
    }
}
