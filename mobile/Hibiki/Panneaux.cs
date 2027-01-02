using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Hibiki.Core;
using Track = Hibiki.Core.Track;

namespace Hibiki.UI;

/// <summary>Panneaux qui montent du bas : options d'un titre, d'une playlist, minuterie, saisie.</summary>
public sealed class Sheets : Panel
{
    static Shell W => Shell.It; static Player P => Hub.Player;
    readonly Border _veil = new() { Background = Ui.B("#A6000000"), Opacity = 0 }, _card = new() { Background = Ui.Solid, CornerRadius = new(26, 26, 0, 0), VerticalAlignment = VerticalAlignment.Bottom, MaxWidth = 620 }; readonly TranslateTransform _y = new(); Thickness _safe; double _kb; readonly ScrollViewer _body = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden }; Action? _stop; public bool IsOpen { get; private set; }
    public Sheets()
    {
        IsVisible = false; _card.RenderTransform = _y; var grip = new Border { Height = 26, Background = Brushes.Transparent, Child = new Border { Width = 38, Height = 4, CornerRadius = new(2), Background = Ui.Ink3, VerticalAlignment = VerticalAlignment.Center } }; var d = new DockPanel(); DockPanel.SetDock(grip, Dock.Top); d.Children.Add(grip); d.Children.Add(_body); _card.Child = d; Children.Add(_veil); Children.Add(_card);
        _veil.Tapped += (_, _) => Close(); new Swipe(grip, false, v => { _y.Y = Math.Max(0, v); _veil.Opacity = 1 - Math.Min(1, _y.Y / 500); }, (v, ok) => { if (ok && v > 0) Close(); else { double f = _y.Y; Ui.Tween(this, 220, k => _y.Y = f * (1 - k)); _veil.Opacity = 1; } });
    }
    public void Inset(Thickness t) { _safe = t; Fit(); } public void Keyboard(double h) { _kb = h; Fit(); }
    void Fit() { _card.Margin = new(0, _safe.Top + 30, 0, 0); _card.Padding = new(0, 0, 0, Math.Max(_kb, _safe.Bottom) + 10); }
    void Show(Control c) { bool was = IsOpen; W.HideToast(); _body.Content = c; _body.Offset = default; IsOpen = IsVisible = true; Fit(); _stop?.Invoke(); if (was) { _y.Y = 0; _veil.Opacity = 1; Ui.Enter(c, 10, 200); return; } _y.Y = 700; _stop = Ui.Tween(this, 300, k => { _y.Y = 700 * (1 - k); _veil.Opacity = k; }); }
    public void Close() { if (!IsOpen) return; IsOpen = false; double f = _y.Y, h = Math.Max(300, _card.Bounds.Height), v = _veil.Opacity; _stop?.Invoke(); _stop = Ui.Tween(this, 220, k => { _y.Y = f + (h - f) * k; _veil.Opacity = v * (1 - k); }, () => { IsVisible = false; _body.Content = null; }); }

    static Press Item(string g, string t, Action a, IBrush? ink = null, bool keep = false) { var p = new Press(Ui.Cols("Auto,*", new Glyph(g, 24, ink ?? Ui.Ink2), Ui.Text(t, 16, ink).M(18)), () => { if (!keep) W.Sheet.Close(); a(); }, .985) { Padding = new(24, 13), MinHeight = 50 }; Avalonia.Automation.AutomationProperties.SetName(p, t); return p; }
    static Control Title(string t, string sub, Control? left = null) { var s = Ui.Stack(2, Ui.Text(t, 17, null, FontWeight.Bold), Ui.Text(sub, 14, Ui.Ink2)); s.VerticalAlignment = VerticalAlignment.Center; if (sub.Length == 0) s.Children.RemoveAt(1); return left == null ? s.M(24, 4, 24, 12) : Ui.Cols("Auto,*", left, s.M(14)).M(24, 2, 24, 12); }

    public static void Track(Track t, Row? row = null)
    {
        var s = new StackPanel(); void Add(string g, string n, Action a, IBrush? ink = null, bool keep = false) => s.Children.Add(Item(g, n, a, ink, keep)); s.Children.Add(Title(t.Title, t.Artist, new Cover(t.Thumb, 54, 12))); bool liked = Hub.Store.IsLiked(t.Id), now = P.Current?.Id == t.Id;
        Add(liked ? Ico.HeartFill : Ico.Heart, liked ? "Retirer des titres aimés" : "J'aime", () => W.Say(Hub.Store.ToggleLike(t) ? "Ajouté aux titres aimés" : "Retiré des titres aimés"), liked ? Ui.Accent : null); if (!now) { Add(Ico.Next, "Lire ensuite", () => P.PlayNext(t.Mine())); Add(Ico.List, "Ajouter à la file", () => P.Enqueue(t.Mine())); }
        Add(Ico.Add, "Ajouter à une playlist", () => PickList(t), keep: true); var st = Hub.Offline.Of(t.Id); Add(st == Saved.Yes ? Ico.Done : Ico.Download, Hub.Offline.IsSingle(t.Id) ? "Supprimer le téléchargement" : st == Saved.Yes ? "Déjà téléchargé" : "Télécharger", () => { bool on = !Hub.Offline.IsSingle(t.Id) && st != Saved.Yes; Hub.Offline.Toggle(t); if (on) W.Say(Hub.S.WifiOnly && Device.It.Metered ? "Le téléchargement commencera en Wi-Fi" : "Téléchargement lancé"); });
        Add(Ico.Star, "Lancer une radio", () => P.PlayRadio(t.Mine())); if (t.ArtistId != null) Add(Ico.Person, "Voir l'artiste", () => W.OpenArtist(t)); if (t.AlbumId != null) Add(Ico.Album, "Voir l'album", () => W.OpenAlbum(t));
        if (row?.Own is { } own) { if (row.Index > 0) Add(Ico.Up, "Placer en haut de la playlist", () => W.MoveIn(own, row.Index, 0)); Add(Ico.Delete, "Retirer de la playlist", () => W.RemoveFrom(own, row.Index, t)); } bool ban = Hub.Taste.IsBanned(t); Add(Ico.Ban, ban ? "Recommander à nouveau" : "Ne plus recommander", () => { Hub.Taste.Ban(t, !ban); W.Say(ban ? "Ce titre peut revenir dans les propositions" : "Ce titre ne sera plus proposé"); }); bool mute = Hub.Taste.IsMuted(t); if (t.Artist.Length > 0) Add(Ico.Person, mute ? "Reproposer cet artiste" : "Pas cet artiste pendant 30 jours", () => { Hub.Taste.Mute(t, mute ? 0 : 30); W.Say(mute ? "Cet artiste peut revenir dans les propositions" : "Cet artiste ne sera plus proposé pendant 30 jours", mute ? null : "Annuler", mute ? null : () => Hub.Taste.Mute(t, 0)); }); W.Sheet.Show(s);
    }
    static void PickList(Track t)
    {
        var s = new StackPanel(); s.Children.Add(Title("Ajouter à une playlist", "")); s.Children.Add(Item(Ico.Add, "Nouvelle playlist", () => Ask("Nouvelle playlist", "Nom de la playlist", "", "Créer", n => { var l = new Playlist { Name = n }; Hub.Store.M.Playlists.Insert(0, l); W.AddTo(l, t); }), Ui.Accent, true)); foreach (var l in Hub.Store.M.Playlists) s.Children.Add(Item(Ico.Music, l.Name, () => W.AddTo(l, t))); W.Sheet.Show(s);
    }
    public static void List(Playlist l)
    {
        var s = new StackPanel(); s.Children.Add(Title(l.Name, $"{l.Tracks.Count} titres", new Cover(l.Tracks.FirstOrDefault()?.Thumb, 54, 12))); bool on = Hub.Offline.IsSynced(l.Id);
        if (l.Tracks.Count > 0) { s.Children.Add(Item(Ico.Play, "Lecture", () => P.Play(l.Tracks, 0, false))); s.Children.Add(Item(Ico.Shuffle, "Lecture aléatoire", () => P.Play(l.Tracks, -1, true))); s.Children.Add(Item(on ? Ico.Done : Ico.Download, on ? "Supprimer le téléchargement" : "Télécharger", () => { Hub.Offline.ToggleList(l.Id); W.Say(on ? "Téléchargement supprimé" : "Téléchargement lancé"); })); }
        s.Children.Add(Item(Ico.Edit, "Renommer", () => Ask("Renommer la playlist", "Nom", l.Name, "Enregistrer", n => { l.Name = n; Hub.Store.Save(true); }), keep: true)); s.Children.Add(Item(Ico.Delete, "Supprimer", () => W.DeleteList(l))); W.Sheet.Show(s);
    }
    public static void NewList()
    {
        var s = new StackPanel(); s.Children.Add(Title("Ajouter une playlist", "")); s.Children.Add(Item(Ico.Add, "Nouvelle playlist", () => Ask("Nouvelle playlist", "Nom de la playlist", "", "Créer", n => { var l = new Playlist { Name = n }; Hub.Store.M.Playlists.Insert(0, l); Hub.Store.Save(true); W.GoList(l); }), keep: true)); s.Children.Add(Item(Ico.Link, "Importer de Spotify ou YouTube", () => Ask("Importer une playlist", "Un ou plusieurs liens de playlists publiques", "", "Importer", u => _ = W.Import(u), 6000), keep: true)); s.Children.Add(Item(Ico.Download, "Importer un fichier (Spotify ou Hibiki)", W.PickImport)); W.Sheet.Show(s);
    }
    public static void Dj() => W.Sheet.Show(Ui.Stack(0, Title("Mode DJ", ""), new DjPanel().M(24, 0, 24, 10)));
    public static void Effects() => W.Sheet.Show(Ui.Stack(0, Title("Effets", ""), new FxPanel(true).M(24, 0, 24, 10)));
    public static void Sleep()
    {
        var s = new StackPanel(); s.Children.Add(Title("Arrêter la musique", P.StopAfterTrack ? "Arrêt à la fin du titre" : P.SleepAt is { } z ? $"Arrêt à {z:HH:mm}" : "")); void Add(string t, double v) => s.Children.Add(Item(Ico.Moon, t, () => { P.SetSleep(v); W.Say(v == 0 ? "Minuterie annulée" : v < 0 ? "La musique s'arrêtera à la fin du titre" : $"La musique s'arrêtera à {DateTime.Now.AddMinutes(v):HH:mm}"); }));
        Add("Dans 15 minutes", 15); Add("Dans 30 minutes", 30); Add("Dans 45 minutes", 45); Add("Dans 1 heure", 60); Add("À la fin du titre", -1); if (P.SleepAt != null || P.StopAfterTrack) Add("Annuler la minuterie", 0); W.Sheet.Show(s);
    }
    public static void Ask(string title, string hint, string text, string ok, Action<string> done, int max = 300)
    {
        var box = Shell.Input(hint, text, max); if (max > 1000) { box.AcceptsReturn = true; box.TextWrapping = TextWrapping.Wrap; box.MaxHeight = 150; } void Go() { var v = box.Text?.Trim() ?? ""; if (v.Length == 0) return; W.Sheet.Close(); done(v); } box.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Return) { e.Handled = true; Go(); } }; var b = Ui.Pill(ok, Go, true); b.HorizontalAlignment = HorizontalAlignment.Stretch; W.Sheet.Show(Ui.Stack(14, Ui.Text(title, 19, null, FontWeight.Bold), box, b).M(24, 4, 24, 10)); Avalonia.Threading.Dispatcher.UIThread.Post(() => { box.Focus(); box.SelectAll(); }, Avalonia.Threading.DispatcherPriority.Background);
    }
    public void Body(string title, string text, Control more, string ok, Action done) => Show(Ui.Stack(12, Ui.Text(title, 19, null, FontWeight.Bold, true), Ui.Text(text, 15, Ui.Ink2, wrap: true), more, Ui.Cols("Auto,Auto", Ui.Pill(ok, () => { Close(); done(); }, true), Ui.Pill("Annuler", Close).M(10)).M(0, 8)).M(24, 4, 24, 10));
    public static void Confirm(string title, string text, string ok, Action done) { var x = Ui.Pill("Annuler", W.Sheet.Close); W.Sheet.Show(Ui.Stack(12, Ui.Text(title, 19, null, FontWeight.Bold, true), Ui.Text(text, 15, Ui.Ink2, wrap: true), Ui.Cols("Auto,Auto", Ui.Pill(ok, () => { W.Sheet.Close(); done(); }, true), x.M(10)).M(0, 8)).M(24, 4, 24, 10)); }
}
