using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Hibiki.Core;

namespace Hibiki.UI;

/// <summary>Le bandeau de mise à jour : nouveautés, « Installer » et « Plus tard ».</summary>
public partial class MainWindow
{
    public async Task LookForUpdate(bool failed)
    {
        const string asset = "Hibiki.exe";
        try
        {
            await Task.Delay(Updater.Test != null ? 1500 : 5000); await Task.Run(Installer.Good);
            if (failed) { Say("La nouvelle version n'a pas démarré. L'ancienne a été remise en place."); if (Version.TryParse(await Read(), out var bad)) Installer.Refused = bad; return; }
            if (Offline.Active) return; var r = await Task.Run(() => Updater.Look(asset)); if (r == null || r.Version == Installer.Refused) return;
            var file = await Task.Run(() => Updater.Download(r, Installer.Folder, asset)); Offer(r, file);
        }
        catch (Exception e) { Log.Write("Recherche de mise à jour", e); }
    }
    static string Tried => Path.Combine(Store.Dir, "maj-essayee.txt");
    static async Task<string> Read() { try { return await File.ReadAllTextAsync(Tried); } catch (IOException) { return ""; } }

    void Offer(Release r, string file)
    {
        var title = new TextBlock { Text = $"Hibiki {r.Version} est prêt", FontSize = 16, FontWeight = FontWeights.SemiBold }; var notes = new ScrollViewer { MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(0, 8, 0, 14), Focusable = false, Content = new TextBlock { Text = r.Notes, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Res<Brush>("Ink2"), FontSize = 13, LineHeight = 19 } };
        Button B(string t, string style) { var b = new Button { Content = t, Style = Ui.Res<Style>(style), Height = 36, FontSize = 13, Padding = new(18, 0, 18, 0), Margin = new(0, 0, 8, 0) }; AutomationProperties.SetName(b, t); return b; }
        var go = B("Installer", "PrimaryBtn"); var later = B("Plus tard", "PillBtn"); var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { go, later } };
        var card = new Border { Width = 360, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, 18, 126), Padding = new(20, 16, 14, 16), CornerRadius = new(20), Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x12, 0x28)), BorderBrush = Ui.Res<Brush>("Line"), BorderThickness = new(1), Opacity = 0, Child = new StackPanel { Children = { title, notes, row } } };
        int at = Root.Children.IndexOf(Toast); Root.Children.Insert(at, card); Ui.Fade(card, 1, 260); later.Click += (_, _) => Root.Children.Remove(card);
        go.Click += async (_, _) =>
        {
            go.IsEnabled = later.IsEnabled = false; go.Content = "Installation…";
            try { await File.WriteAllTextAsync(Tried, r.Version.ToString()); await Installer.Install(file, r); Close(); }
            catch (Exception e) { Log.Write("Installation de la mise à jour", e); Root.Children.Remove(card); Say("La mise à jour n'a pas pu s'installer. Hibiki reste comme avant."); }
        };
    }
}
