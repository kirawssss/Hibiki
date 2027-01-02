using Hibiki.Audio;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Hibiki.Core;
using Track = Hibiki.Core.Track;

namespace Hibiki.UI;

// Éléments de page : la liste virtualisée crée la vue qui correspond à chacun.
public sealed record Hero(CardKind Kind, string Title, string Subtitle, string? Thumb, string? Glyph, List<Track> Tracks, Card? Card = null, Playlist? Own = null, string? OfflineKey = null);
public sealed record Section(string Text, Action? Action = null, string? Label = null);
public sealed record Greeting(string Text);
public sealed record Quick(List<Card> Cards);
public sealed record Chips(List<string> Texts, Action<string> Click);
public sealed record Note(string Title, string Text, string? Button = null, Action? Click = null);
public sealed record Top(Card Card);
public sealed record Bones(bool Rows);
public sealed record SettingsBlock;
public sealed record TrackItem(Track T, List<Track> List, int Index, bool Numbered = false, Playlist? Own = null, int OwnIndex = -1, bool Movable = false);
public sealed record Feature;
public sealed record Moods(List<(string Name, string Query, string A, string B)> List);
public sealed record CardGrid(List<Card> Cards);
public sealed record Strip;
public sealed record ImportBar(Playlist List);
/// <summary>Élément gardé vivant d'un affichage à l'autre (champ de filtre, par exemple).</summary>
public sealed record Tools(FrameworkElement View);

static class Drag { public static Track? T; public static Playlist? Own; public static int Index; }

/// <summary>Couvertures des playlists : image choisie, mosaïque des pochettes, ou dégradé.</summary>
public static class Covers
{
    public static FrameworkElement Glyph(string g, double size, double radius)
    {
        var b = new Border { Width = size, Height = size, CornerRadius = new(radius), Background = Grad("#8B5CF6", "#E879F9") };
        b.Child = new TextBlock { Text = g, FontFamily = Ui.Icons, FontSize = size * .36, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; return b;
    }
    public static Brush Grad(string a, string b) { var g = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(a), (Color)ColorConverter.ConvertFromString(b), 45); g.Freeze(); return g; }
    public static FrameworkElement Image(string? url, double size, double radius, int px) { var b = new Border { Width = size, Height = size, CornerRadius = new(radius) }; Images.SetPx(b, px); Images.SetSrc(b, url); RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.HighQuality); return b; }
    public static FrameworkElement Of(Playlist p, double size, double radius, int px)
    {
        if (p.Cover != null && System.IO.Path.Combine(Store.Dir, "couvertures", p.Cover) is var f && System.IO.File.Exists(f)) return Image(f, size, radius, px);
        var t = p.Tracks.Select(x => x.Thumb).Where(x => x != null).Distinct().Take(4).ToList();
        if (t.Count == 0) return Glyph(Ico.Music, size, radius); if (t.Count < 4) return Image(t[0], size, radius, px);
        var g = new UniformGrid { Rows = 2, Columns = 2, Width = size, Height = size, Clip = new RectangleGeometry(new(0, 0, size, size), radius, radius) }; foreach (var u in t) g.Children.Add(Image(u, size / 2, 0, Math.Max(120, px / 2))); return g;
    }
    public static FrameworkElement Of(Card c, double size, double radius, int px) => c.Own != null ? Of(c.Own, size, radius, px) : c.Id == "liked" ? Glyph(Ico.HeartFill, size, radius) : c.Id == "top" ? Glyph(Ico.Star, size, radius) : Image(c.Thumb, size, c.Kind == CardKind.Artist ? size / 2 : radius, px);
}
public sealed record QueueItem(Track T, int Index, bool Now, int? Fit = null, string? Tag = null);
public sealed record MixBlock;
public sealed record ImportBlock;
public sealed record DjSwitch;

/// <summary>Page défilante virtualisée.</summary>
public sealed class PageView : Grid
{
    readonly ItemsControl _items = new(); public ScrollViewer? Scroll { get; private set; }
    public string Key { get; } public Func<List<object>>? Rebuild { get; set; }

    public PageView(string key, Thickness? pad = null)
    {
        Key = key;
        var panel = new FrameworkElementFactory(typeof(VirtualizingStackPanel));
        _items.ItemsPanel = new ItemsPanelTemplate(panel);
        var sv = new FrameworkElementFactory(typeof(ScrollViewer));
        sv.SetValue(ScrollViewer.CanContentScrollProperty, true); sv.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        sv.SetValue(Control.PaddingProperty, pad ?? new Thickness(14, 0, 14, 0)); sv.SetValue(Control.FocusableProperty, false);
        sv.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        _items.Template = new ControlTemplate(typeof(ItemsControl)) { VisualTree = sv }; _items.Focusable = false;
        VirtualizingPanel.SetIsVirtualizing(_items, true); VirtualizingPanel.SetVirtualizationMode(_items, VirtualizationMode.Recycling); VirtualizingPanel.SetScrollUnit(_items, ScrollUnit.Pixel);
        VirtualizingPanel.SetCacheLength(_items, new(0.6)); VirtualizingPanel.SetCacheLengthUnit(_items, VirtualizationCacheLengthUnit.Page);
        _items.ItemTemplateSelector = new Selector();
        Children.Add(_items);
        Loaded += (_, _) => { Scroll = Ui.Child<ScrollViewer>(_items); if (Scroll != null) Smooth.Attach(Scroll); };
        // Pendant un glisser-déposer, approcher d'un bord fait défiler la liste.
        PreviewDragOver += (_, e) => { double y = e.GetPosition(this).Y; if (Scroll != null && y < 50) Scroll.ScrollToVerticalOffset(Scroll.VerticalOffset - 14); else if (Scroll != null && y > ActualHeight - 50) Scroll.ScrollToVerticalOffset(Scroll.VerticalOffset + 14); };
    }

    public void Set(List<object> items, bool enter = true)
    {
        if (enter) Stage.Begin(); else Stage.End();
        double at = Scroll?.VerticalOffset ?? 0;
        _items.ItemsSource = items;
        if (!enter && at > 0) Scroll?.ScrollToVerticalOffset(at);
    }

    sealed class Selector : DataTemplateSelector
    {
        static readonly DataTemplate Row = Make(typeof(TrackRow)), Block = Make(typeof(BlockView)), Queue = Make(typeof(QueueRow));
        static DataTemplate Make(Type t) => new() { VisualTree = new FrameworkElementFactory(t) };
        public override DataTemplate SelectTemplate(object item, DependencyObject c) => item switch { TrackItem => Row, QueueItem => Queue, _ => Block };
    }
}

public static class Menus
{
    static MainWindow W => MainWindow.It;
    public static MenuItem Item(string text, string glyph, Action a) { var m = new MenuItem { Header = text, Icon = glyph }; m.Click += (_, _) => a(); return m; }

    public static void Open(FrameworkElement at, Track t, Playlist? own = null, int index = -1)
    {
        var p = W.Player; var m = new ContextMenu { PlacementTarget = at, Placement = PlacementMode.MousePoint };
        m.Items.Add(Item("Lire ensuite", Ico.Next, () => p.PlayNext(t)));
        m.Items.Add(Item("Ajouter à la file", Ico.List, () => p.Enqueue(t)));
        m.Items.Add(Item("Lancer une radio", Ico.Radio, () => p.PlayRadio(t)));
        m.Items.Add(Item(p.Store.IsLiked(t.Id) ? "Retirer des titres aimés" : "Ajouter aux titres aimés", Ico.Heart, () => p.Store.ToggleLike(t)));
        var add = new MenuItem { Header = "Ajouter à une playlist", Icon = Ico.Add };
        add.Items.Add(Item("Nouvelle playlist", Ico.Add, async () => { if (await W.Ask("Nouvelle playlist", "Nom de la playlist", "") is { } n) { p.Store.M.Playlists.Insert(0, new Playlist { Name = n, Tracks = { t } }); p.Store.Save(true); W.Say($"Ajouté à « {n} »"); } }));
        foreach (var l in p.Store.M.Playlists) add.Items.Add(Item(l.Name, Ico.Music, () => W.AddTo(l, new[] { t })));
        m.Items.Add(add);
        if (t.ArtistId != null) m.Items.Add(Item("Voir l'artiste", Ico.Person, () => W.OpenCard(new Card { Kind = CardKind.Artist, Id = t.ArtistId, Title = t.Artist })));
        if (t.AlbumId != null) m.Items.Add(Item("Voir l'album", Ico.Album, () => W.OpenCard(new Card { Kind = CardKind.Album, Id = t.AlbumId, Title = t.Album ?? "", Thumb = t.Thumb })));
        bool ban = W.Taste.IsBanned(t); m.Items.Add(Item(ban ? "Recommander à nouveau" : "Ne plus recommander", Ico.Cancel, () => { W.Taste.Ban(t, !ban); W.Say(ban ? $"« {t.Title} » pourra revenir" : $"« {t.Title} » ne sera plus proposé", ban ? null : "Annuler", ban ? null : () => W.Taste.Ban(t, false)); }));
        bool mute = W.Taste.IsMuted(t); if (t.Artist.Length > 0) m.Items.Add(Item(mute ? "Reproposer cet artiste" : "Pas cet artiste pendant 30 jours", Ico.Person, () => { W.Taste.Mute(t, mute ? 0 : 30); W.Say(mute ? "Cet artiste peut revenir dans les propositions" : "Cet artiste ne sera plus proposé pendant 30 jours", mute ? null : "Annuler", mute ? null : () => W.Taste.Mute(t, 0)); }));
        bool single = W.Offline.IsSingle(t.Id);
        if (single || W.Offline.Of(t.Id) != Saved.Yes) m.Items.Add(Item(single ? "Supprimer le téléchargement" : "Télécharger", Ico.Download, () => W.Offline.Toggle(t)));
        if (own != null) m.Items.Add(Item("Retirer de cette playlist", Ico.Delete, () => W.RemoveFrom(own, t, index)));
        m.IsOpen = true;
    }

    public static void Open(FrameworkElement at, Playlist l)
    {
        var p = W.Player; var m = new ContextMenu { PlacementTarget = at, Placement = PlacementMode.MousePoint };
        m.Items.Add(Item("Lire", Ico.Play, () => p.Play(l.Tracks, 0, false))); m.Items.Add(Item("Lecture aléatoire", Ico.Shuffle, () => p.Play(l.Tracks, -1, true)));
        m.Items.Add(Item(W.Offline.IsSynced(l.Id) ? "Supprimer le téléchargement" : "Télécharger", Ico.Download, () => W.Offline.ToggleList(l.Id)));
        m.Items.Add(Item("Modifier", Ico.Edit, () => W.EditList(l))); m.Items.Add(Item("Dupliquer", Ico.Copy, () => { p.Store.M.Playlists.Insert(0, new Playlist { Name = l.Name + " (copie)", Note = l.Note, Cover = l.Cover, Tracks = l.Tracks.ToList() }); p.Store.Save(true); }));
        m.Items.Add(Item("Supprimer", Ico.Delete, () => W.DeleteList(l))); m.IsOpen = true;
    }
}

/// <summary>Une ligne de morceau, recyclée pendant le défilement.</summary>
public sealed class TrackRow : Grid
{
    static MainWindow W => MainWindow.It;
    readonly Border _hover = new() { CornerRadius = new(14), Background = Ui.Res<Brush>("Hover"), Opacity = 0 }, _art = new() { Width = 44, Height = 44, CornerRadius = new(9) }, _shade = new() { Width = 44, Height = 44, CornerRadius = new(9), Background = Ui.Frozen("#99000000"), Opacity = 0 };
    readonly TextBlock _got = new() { Text = Ico.Download, FontFamily = Ui.Icons, FontSize = 11, Margin = new(0, 3, 6, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, ToolTip = "Téléchargé" }, _num = Ui.Text("", 14, "Ink2"), _title = Ui.Text("", 14, "Ink", FontWeights.SemiBold), _time = Ui.Text("", 13, "Ink2"), _glyph = new() { Text = Ico.Play, FontFamily = Ui.Icons, FontSize = 16, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0 };
    readonly Button _artist = new() { Style = Ui.Res<Style>("LinkBtn"), FontSize = 13 }, _album = new() { Style = Ui.Res<Style>("LinkBtn"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center }, _like, _more;
    readonly Grid _artBox = new() { Width = 44, Height = 44, Cursor = Cursors.Hand, Background = Brushes.Transparent }; readonly EqBars _eq = new() { Visibility = Visibility.Collapsed };
    readonly System.Windows.Threading.DispatcherTimer _dwell = new() { Interval = TimeSpan.FromMilliseconds(110) };
    readonly Border _line = new() { Height = 2, VerticalAlignment = VerticalAlignment.Top, CornerRadius = new(1), Opacity = 0, IsHitTestVisible = false }; Point _down;
    TrackItem? _it;

    public TrackRow()
    {
        Height = 60; Background = Brushes.Transparent;
        foreach (var w in new[] { new GridLength(66), new GridLength(1.7, GridUnitType.Star), new GridLength(1, GridUnitType.Star), new GridLength(42), new GridLength(52), new GridLength(46) }) ColumnDefinitions.Add(new() { Width = w });
        Images.SetPx(_art, 120); RenderOptions.SetBitmapScalingMode(_art, BitmapScalingMode.HighQuality);
        _num.HorizontalAlignment = HorizontalAlignment.Center; _num.VerticalAlignment = VerticalAlignment.Center;
        foreach (var e in new UIElement[] { _art, _num, _shade, _glyph, _eq }) _artBox.Children.Add(e);
        var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(4, 0, 16, 1) }; _artist.Margin = new(0, 2, 0, 0); txt.Children.Add(_title); var under = new DockPanel { LastChildFill = true }; _got.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); under.Children.Add(_got); under.Children.Add(_artist); txt.Children.Add(under);
        _album.Margin = new(0, 0, 12, 0); _time.VerticalAlignment = VerticalAlignment.Center; _time.HorizontalAlignment = HorizontalAlignment.Right; System.Windows.Documents.Typography.SetNumeralAlignment(_time, FontNumeralAlignment.Tabular);
        _like = Ui.IconButton(Ico.Heart, "Aimer", () => { if (_it == null) return; W.Player.Store.ToggleLike(_it.T); Ui.Pop(_like!); });
        _more = Ui.IconButton(Ico.More, "Plus d'actions", () => { if (_it != null) Menus.Open(_more!, _it.T, _it.Own, _it.OwnIndex); });
        SetColumnSpan(_hover, 6); Children.Add(_hover); SetColumnSpan(_line, 6); _line.SetResourceReference(Border.BackgroundProperty, "Accent"); Children.Add(_line);
        void Put(UIElement e, int c) { SetColumn(e, c); Children.Add(e); }
        Put(_artBox, 0); Put(txt, 1); Put(_album, 2); Put(_like, 3); Put(_time, 4); Put(_more, 5);
        _artBox.MouseLeftButtonDown += (_, e) => { e.Handled = true; Go(); };
        MouseLeftButtonDown += (_, e) => { _down = e.GetPosition(this); if (e.ClickCount == 2) Go(); };
        // Glisser un titre : vers une playlist de la barre latérale, ou pour changer l'ordre.
        MouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || _it == null || Drag.T != null || e.OriginalSource is Button || (e.GetPosition(this) - _down).Length < 7 || Mouse.Captured != null) return;
            Drag.T = _it.T; Drag.Own = _it.Movable ? _it.Own : null; Drag.Index = _it.OwnIndex; Opacity = .45; try { DragDrop.DoDragDrop(this, "titre", DragDropEffects.Move | DragDropEffects.Copy); } finally { Drag.T = null; Drag.Own = null; Opacity = 1; }
        };
        AllowDrop = true; bool Here() => Drag.T != null && _it is { Movable: true } && ReferenceEquals(Drag.Own, _it.Own);
        DragOver += (_, e) => { e.Effects = Here() ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; }; DragEnter += (_, _) => _line.Opacity = Here() ? 1 : 0; DragLeave += (_, _) => _line.Opacity = 0;
        Drop += (_, _) => { _line.Opacity = 0; if (!Here()) return; var own = _it!.Own!; int from = Drag.Index, to = _it.OwnIndex; if (from == to) return; Dispatcher.BeginInvoke(() => W.MoveIn(own, from, to > from ? to - 1 : to)); };
        MouseRightButtonUp += (_, e) => { e.Handled = true; if (_it != null) Menus.Open(this, _it.T, _it.Own, _it.OwnIndex); };
        _artist.Click += (_, _) => { if (_it?.T.ArtistId is { } id) W.OpenCard(new Card { Kind = CardKind.Artist, Id = id, Title = _it.T.Artist }); };
        _album.Click += (_, _) => { if (_it?.T.AlbumId is { } id) W.OpenCard(new Card { Kind = CardKind.Album, Id = id, Title = _it.T.Album ?? "", Thumb = _it.T.Thumb }); };
        _dwell.Tick += (_, _) => { _dwell.Stop(); if (_it != null) W.Player.Cache.Hint(_it.T); };
        MouseEnter += (_, _) => { _dwell.Start(); Ui.Fade(_hover, 1, 90); State(); }; MouseLeave += (_, _) => { _dwell.Stop(); Ui.Fade(_hover, 0, 160); State(); };
        DataContextChanged += (_, _) => Bind(); SizeChanged += (_, _) => Cols();
        Loaded += (_, _) => { W.Player.TrackChanged += State; W.Player.StateChanged += State; W.Player.Store.Changed += State; W.Offline.Changed += State; W.Offline.ModeChanged += State; State(); };
        Unloaded += (_, _) => { W.Player.TrackChanged -= State; W.Player.StateChanged -= State; W.Player.Store.Changed -= State; W.Offline.Changed -= State; W.Offline.ModeChanged -= State; };
    }

    void Cols() => ColumnDefinitions[2].Width = ActualWidth < 620 || _it?.Numbered == true ? new GridLength(0) : new GridLength(1, GridUnitType.Star);

    void Go()
    {
        if (_it == null) return; var p = W.Player;
        if (p.Current?.Id == _it.T.Id) p.Toggle(); else p.Play(_it.List, _it.Index);
    }

    void Bind()
    {
        _it = DataContext as TrackItem; if (_it == null) return; var t = _it.T;
        _title.Text = t.Title; _artist.Content = t.Artist; _artist.IsEnabled = t.ArtistId != null; _album.Content = t.Album ?? ""; _album.IsEnabled = t.AlbumId != null; _time.Text = t.Seconds > 0 ? Track.Time(t.Seconds) : "";
        _num.Text = _it.Numbered ? (_it.Index + 1).ToString() : ""; _art.Visibility = _it.Numbered ? Visibility.Collapsed : Visibility.Visible; _shade.Visibility = _art.Visibility;
        Images.SetSrc(_art, _it.Numbered ? null : t.Thumb); Cols(); State(); Stage.Enter(this, 26, 14);
    }

    void State()
    {
        if (_it == null) return; var p = W.Player; bool now = p.Current?.Id == _it.T.Id, over = IsMouseOver, liked = p.Store.IsLiked(_it.T.Id);
        if (now) _title.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); else _title.Foreground = Ui.Res<Brush>("Ink");
        _glyph.Text = now && p.WantPlay ? Ico.Pause : Ico.Play; _glyph.Opacity = over ? 1 : 0; _shade.Opacity = over || now ? 1 : 0; _num.Opacity = over || now ? 0 : 1;
        _eq.Visibility = now && !over ? Visibility.Visible : Visibility.Collapsed; _eq.Run(now && !over && p.WantPlay);
        _like.Content = liked ? Ico.HeartFill : Ico.Heart; if (liked) _like.SetResourceReference(Control.ForegroundProperty, "Accent"); else _like.ClearValue(Control.ForegroundProperty);
        _like.ToolTip = liked ? "Ne plus aimer" : "Aimer"; _got.Visibility = W.Offline.Of(_it.T.Id) == Saved.Yes ? Visibility.Visible : Visibility.Collapsed; _title.Opacity = _artist.Opacity = _album.Opacity = p.Usable(_it.T) ? 1 : .45; _like.Opacity = liked || over ? 1 : 0; _more.Opacity = over ? 1 : 0;
    }
}

public sealed class QueueRow : Grid
{
    static MainWindow W => MainWindow.It; static QueueRow? _from;
    readonly Border _bg = new() { CornerRadius = new(12), Background = Ui.Res<Brush>("Hover"), Opacity = 0 }, _art = new() { Width = 40, Height = 40, CornerRadius = new(8) }, _line = new() { Height = 2, VerticalAlignment = VerticalAlignment.Top, CornerRadius = new(1), Opacity = 0 };
    readonly TextBlock _t = Ui.Text("", 13.5, "Ink", FontWeights.SemiBold), _a = Ui.Text("", 12.5, "Ink2"); readonly Button _del; readonly TextBlock _fit = Ui.Text("", 12.5, "Ink2", FontWeights.SemiBold); QueueItem? _it; Point _down;
    public QueueRow()
    {
        Height = 54; Background = Brushes.Transparent; AllowDrop = true; Cursor = Cursors.Hand;
        ColumnDefinitions.Add(new() { Width = new(54) }); ColumnDefinitions.Add(new()); ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Images.SetPx(_art, 120); _line.SetResourceReference(Border.BackgroundProperty, "Accent"); SetColumnSpan(_bg, 3); SetColumnSpan(_line, 3);
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; s.Children.Add(_t); s.Children.Add(_a); SetColumn(s, 1);
        _del = Ui.IconButton(Ico.Cancel, "Retirer de la file", () => { if (_it != null) W.Player.Remove(_it.Index); }, 32, 11); SetColumn(_del, 2); _del.Opacity = 0; SetColumn(_fit, 2); _fit.VerticalAlignment = VerticalAlignment.Center; _fit.HorizontalAlignment = HorizontalAlignment.Right; _fit.Margin = new(8, 0, 10, 0); _fit.IsHitTestVisible = false;
        foreach (var e in new UIElement[] { _bg, _art, s, _fit, _del, _line }) Children.Add(e);
        MouseEnter += (_, _) => { Ui.Fade(_bg, 1, 90); _del.Opacity = 1; if (_it is { Now: false }) _fit.Opacity = 0; }; MouseLeave += (_, _) => { Ui.Fade(_bg, 0, 160); _del.Opacity = 0; _fit.Opacity = 1; };
        DataContextChanged += (_, _) =>
        {
            _it = DataContext as QueueItem; if (_it == null) return; _t.Text = _it.T.Title; _a.Text = _it.Tag != null ? _it.Tag + "  •  " + _it.T.Artist : _it.T.Artist; _fit.Text = _it.Fit is { } f ? f + " %" : ""; ToolTip = _it.Fit is { } g ? $"S'enchaîne à {g} % avec le titre en cours" : null; if (_it.Fit >= 60) _fit.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); else _fit.Foreground = Ui.Res<Brush>("Ink2"); Images.SetSrc(_art, _it.T.Thumb); _del.Visibility = _it.Now ? Visibility.Collapsed : Visibility.Visible;
            if (_it.Now) _t.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); else _t.Foreground = Ui.Res<Brush>("Ink");
        };
        MouseLeftButtonDown += (_, e) => { _down = e.GetPosition(this); if (e.ClickCount == 2 && _it is { Now: false }) W.Player.JumpTo(_it.Index); };
        MouseRightButtonUp += (_, e) => { e.Handled = true; if (_it != null) Menus.Open(this, _it.T); };
        MouseMove += (_, e) => { if (e.LeftButton != MouseButtonState.Pressed || _it is not { Now: false } || _from != null || (e.GetPosition(this) - _down).Length < 6) return; _from = this; Opacity = .45; try { DragDrop.DoDragDrop(this, "file", DragDropEffects.Move); } finally { _from = null; Opacity = 1; } };
        DragEnter += (_, _) => { if (_from != null && _it is { Now: false }) _line.Opacity = 1; }; DragLeave += (_, _) => _line.Opacity = 0;
        Drop += (_, _) => { _line.Opacity = 0; if (_from?._it is { } f && _it is { Now: false } && f.Index != _it.Index) { int to = _it.Index > f.Index ? _it.Index - 1 : _it.Index; Dispatcher.BeginInvoke(() => W.Player.Move(f.Index, to)); } };
    }
}

/// <summary>Carte de verre : se soulève avec un ressort, un reflet suit la souris sur la surface et le bord.</summary>
public sealed class CardView : Grid
{
    static MainWindow W => MainWindow.It;
    public CardView(Card c)
    {
        Width = 184; Height = 246; Margin = new(0, 6, 16, 8); Background = Brushes.Transparent; Cursor = Cursors.Hand; bool round = c.Kind == CardKind.Artist; var lift = new TranslateTransform(); var body = new Grid { RenderTransform = lift }; Children.Add(body);
        body.Children.Add(new Border { CornerRadius = new(22), Background = Ui.Res<Brush>("Glass"), BorderBrush = Ui.Res<Brush>("Line"), BorderThickness = new(1) });
        var sheen = new Border { CornerRadius = new(22), BorderThickness = new(1.4), Opacity = 0, IsHitTestVisible = false }; body.Children.Add(sheen);
        var zoom = new ScaleTransform(1, 1); var art = Covers.Of(c, 160, 14, 300); art.VerticalAlignment = VerticalAlignment.Top; art.HorizontalAlignment = HorizontalAlignment.Center; art.Margin = new(0, 12, 0, 0); art.RenderTransform = zoom; art.RenderTransformOrigin = new(.5, .5); body.Children.Add(art);
        var up = new TranslateTransform(0, 10); var play = new Button { Style = Ui.Res<Style>("RoundPlay"), Content = Ico.Play, Width = 46, Height = 46, FontSize = 17, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 118, 20, 0), Opacity = 0, RenderTransform = up };
        System.Windows.Automation.AutomationProperties.SetName(play, "Lire " + c.Title); play.Click += (_, e) => { e.Handled = true; W.PlayCard(c); }; body.Children.Add(play);
        var s = new StackPanel { Margin = new(14, 184, 14, 0) }; var t = Ui.Text(c.Title, 14, "Ink", FontWeights.SemiBold); var u = Ui.Text(c.Subtitle, 12.5, "Ink2"); u.Margin = new(0, 3, 0, 0); if (round) t.TextAlignment = u.TextAlignment = TextAlignment.Center; s.Children.Add(t); s.Children.Add(u); body.Children.Add(s);
        RadialGradientBrush? a = null, b = null;
        void Z(double v, double y) { zoom.BeginAnimation(ScaleTransform.ScaleXProperty, Ui.Anim(v, 500, null, Ui.Spring)); zoom.BeginAnimation(ScaleTransform.ScaleYProperty, Ui.Anim(v, 500, null, Ui.Spring)); lift.BeginAnimation(TranslateTransform.YProperty, Ui.Anim(y, 560, null, Ui.Spring)); }
        static RadialGradientBrush Glow(byte o, double r) => new() { MappingMode = BrushMappingMode.Absolute, RadiusX = r, RadiusY = r, GradientStops = { new(Color.FromArgb(o, 255, 255, 255), 0), new(Color.FromArgb(0, 255, 255, 255), 1) } };
        MouseEnter += (_, _) => { if (a == null) { sheen.Background = a = Glow(38, 150); sheen.BorderBrush = b = Glow(210, 130); } Ui.Fade(sheen, 1, 200); Z(1.03, -5); Ui.Fade(play, 1, 150); up.BeginAnimation(TranslateTransform.YProperty, Ui.Anim(0, 480, null, Ui.Spring)); if (c.Track != null) W.Player.Cache.Hint(c.Track); };
        MouseMove += (_, e) => { if (a != null) a.Center = a.GradientOrigin = b!.Center = b.GradientOrigin = e.GetPosition(body); };
        MouseLeave += (_, _) => { Ui.Fade(sheen, 0, 260); Z(1, 0); Ui.Fade(play, 0, 150); up.BeginAnimation(TranslateTransform.YProperty, Ui.Anim(10, 260)); };
        MouseLeftButtonUp += (_, _) => { if (c.Kind == CardKind.Song) W.PlayCard(c); else W.OpenCard(c); };
        MouseRightButtonUp += (_, e) => { if (c.Track != null) { e.Handled = true; Menus.Open(this, c.Track); } else if (c.Own != null) { e.Handled = true; Menus.Open(this, c.Own); } };
    }
}

/// <summary>Tous les autres blocs d'une page.</summary>
public sealed class BlockView : ContentControl
{
    static MainWindow W => MainWindow.It;
    public BlockView() { Focusable = false; HorizontalContentAlignment = HorizontalAlignment.Stretch; DataContextChanged += (_, _) => { Content = DataContext == null ? null : Build(DataContext); if (DataContext is not (null or Tools or Shelf or CardGrid)) Stage.Enter(this, 55); }; }

    static FrameworkElement Build(object o) => o switch
    {
        Hero h => HeroView(h), Shelf s => ShelfView(s), Section s => SectionView(s), Quick q => QuickView(q), Chips c => ChipsView(c), Note n => NoteView(n), Top t => TopView(t), Bones b => BonesView(b), SettingsBlock => SettingsView.Build(), MixBlock => new MixView(), ImportBlock => new ImportPage(), DjSwitch => DjView(), Feature => FeatureView(), Moods m => MoodsView(m), CardGrid g => GridView(g), Strip => StripView(), ImportBar b => ImportView(b.List), Tools t => ToolsView(t),
        Greeting g => new TextBlock { Text = g.Text, FontSize = 30, FontFamily = Ui.Display, FontWeight = FontWeights.SemiBold, Margin = new(4, 12, 0, 18) }, _ => new Border { Height = 24 }
    };

    static FrameworkElement DjView()
    {
        var p = W.Player; bool on = p.Store.Settings.Dj; var g = new Grid { Margin = new(10, 12, 10, 2) }; g.ColumnDefinitions.Add(new()); g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        string what = !on ? "Choisit la suite et enchaîne comme un DJ." : p.Mixing ? "Ça part au prochain temps fort…" : p.BridgeAt is { } at ? $"{Player.Name(p.NextMove!.Value)} à {(int)at / 60}:{(int)at % 60:00}" : "Compare les titres à venir…";
        var s = new StackPanel { Margin = new(0, 0, 14, 0) }; s.Children.Add(Ui.Text("Mode DJ", 13.5, "Ink", FontWeights.SemiBold)); var h = Ui.Text(what, 12.5, "Ink2"); h.TextWrapping = TextWrapping.Wrap; s.Children.Add(h); g.Children.Add(s);
        var c = new CheckBox { Style = Ui.Res<Style>("Switch"), IsChecked = on, VerticalAlignment = VerticalAlignment.Center }; System.Windows.Automation.AutomationProperties.SetName(c, "Mode DJ"); c.Click += (_, _) => { bool v = c.IsChecked == true; p.Dispatch(() => p.SetDj(v)); }; Grid.SetColumn(c, 1); g.Children.Add(c);
        if (!on) return g;
        var all = new StackPanel(); all.Children.Add(g); var go = new Button { Style = Ui.Res<Style>("PillBtn"), Content = "Enchaîner maintenant", Margin = new(10, 10, 10, 0), HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = !p.Mixing }; go.Click += (_, _) => p.Dispatch(p.MixNow); all.Children.Add(go);
        var see = new Button { Style = Ui.Res<Style>("PillBtn"), Content = "Voir et retoucher", Margin = new(10, 8, 10, 0), HorizontalAlignment = HorizontalAlignment.Left }; see.Click += (_, _) => W.GoMix(); all.Children.Add(see); return all;
    }

    /// <summary>Boutons à bascule côte à côte, qui passent à la ligne.</summary>
    internal static FrameworkElement Pills(IEnumerable<(string text, string help, Func<bool> on, Action click)> items)
    {
        var w = new WrapPanel { MaxWidth = 330, HorizontalAlignment = HorizontalAlignment.Right }; Action? paint = null;
        foreach (var (text, help, on, click) in items)
        {
            var b = new Button { Content = text, ToolTip = help, Margin = new(0, 0, 8, 8) }; void Paint() => b.Style = Ui.Res<Style>(on() ? "PrimaryBtn" : "PillBtn"); Paint(); paint += Paint; b.Click += (_, _) => { click(); paint?.Invoke(); System.Windows.Automation.AutomationProperties.SetItemStatus(b, on() ? "Activé" : "Désactivé"); };
            System.Windows.Automation.AutomationProperties.SetItemStatus(b, on() ? "Activé" : "Désactivé"); w.Children.Add(b);
        }
        return w;
    }

    static FrameworkElement HeroView(Hero h)
    {
        var g = new Grid { Margin = new(4, 10, 0, 22) }; g.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new());
        bool round = h.Kind == CardKind.Artist;
        var art = h.Own != null ? Covers.Of(h.Own, 212, 24, 500) : h.Glyph != null ? Covers.Glyph(h.Glyph, 212, 24) : Covers.Image(h.Thumb, 212, round ? 106 : 24, 500);
        g.Children.Add(art);
        var s = new StackPanel { Margin = new(28, 0, 8, 4), VerticalAlignment = VerticalAlignment.Bottom };
        var title = new TextBlock { Text = h.Title, FontSize = h.Title.Length > 32 ? 30 : 44, FontFamily = Ui.Display, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, MaxHeight = 112, TextTrimming = TextTrimming.CharacterEllipsis };
        s.Children.Add(title); if (h.Own?.Note is { Length: > 0 } note) { var d = Ui.Text(note, 14, "Ink2"); d.TextWrapping = TextWrapping.Wrap; d.MaxHeight = 42; d.Margin = new(1, 6, 0, 0); s.Children.Add(d); }
        var sub = Ui.Text(h.Subtitle, 14, "Ink2"); sub.TextWrapping = TextWrapping.Wrap; sub.MaxHeight = 42; sub.Margin = new(1, 8, 0, 18); s.Children.Add(sub);
        var b = new WrapPanel(); var p = W.Player;
        if (h.Tracks.Count > 0)
        {
            var go = Ui.Pill("Écouter", () => p.Play(h.Tracks, 0, false), true, Ico.Play); go.Margin = new(0, 0, 10, 6); b.Children.Add(go);
            var mix = Ui.Pill("Aléatoire", () => p.Play(h.Tracks, -1, true), false, Ico.Shuffle); mix.Margin = new(0, 0, 10, 6); b.Children.Add(mix);
        }
        if (h.Tracks.Count > 0 && (h.Card is { Kind: not CardKind.Artist } || h.Own != null || h.OfflineKey != null))
            b.Children.Add(OfflineButton(h.OfflineKey ?? h.Own?.Id ?? h.Card!.Id, h.Tracks, () => { if (h.Card is { } k) W.Offline.TogglePage(k, new PageData { Kind = h.Kind, Id = k.Id, Title = h.Title, Subtitle = h.Subtitle, Thumb = h.Thumb, Tracks = h.Tracks }); else W.Offline.ToggleList(h.OfflineKey ?? h.Own!.Id); }));
        if (h.Card is { } c)
        {
            var hb = Ui.IconButton("", "Enregistrer dans la bibliothèque", () => { }, 40, 17);
            void Paint() { bool on = p.Store.M.Saved.Any(x => x.Id == c.Id); hb.Content = on ? Ico.HeartFill : Ico.Heart; hb.ToolTip = on ? "Retirer de la bibliothèque" : "Enregistrer dans la bibliothèque"; if (on) hb.SetResourceReference(Control.ForegroundProperty, "Accent"); else hb.ClearValue(Control.ForegroundProperty); }
            hb.Click += (_, _) => { if (p.Store.M.Saved.RemoveAll(x => x.Id == c.Id) == 0) p.Store.M.Saved.Insert(0, new Card { Kind = c.Kind, Id = c.Id, Params = c.Params, Title = h.Title, Subtitle = c.Subtitle, Thumb = h.Thumb }); Paint(); Ui.Pop(hb); p.Store.Save(true); };
            Paint(); b.Children.Add(hb);
            if (c.Kind != CardKind.Artist && h.Tracks.Count > 0)
                b.Children.Add(Ui.IconButton(Ico.Add, "Copier dans mes playlists", () => { p.Store.M.Playlists.Insert(0, new Playlist { Name = h.Title, Tracks = h.Tracks.ToList() }); p.Store.Save(true); W.Say($"« {h.Title} » est dans tes playlists"); }, 40, 15));
        }
        if (h.Own is { } own)
        {
            b.Children.Add(Ui.IconButton(Ico.Edit, "Modifier la playlist", () => W.EditList(own), 40, 15)); Button? more = null;
            b.Children.Add(more = Ui.IconButton(Ico.More, "Plus d'actions", () => Menus.Open(more!, own), 40, 16));
        }
        s.Children.Add(b); Grid.SetColumn(s, 1); g.Children.Add(s); return g;
    }

    /// <summary>Bouton de téléchargement d'une liste, entouré de sa progression.</summary>
    static FrameworkElement OfflineButton(string key, List<Track> tracks, Action toggle)
    {
        var o = W.Offline; var g = new Grid { Width = 40, Height = 40 }; var b = Ui.IconButton(Ico.Download, "", toggle, 40, 16); var ring = new Ring { Width = 40, Height = 40 }; g.Children.Add(b); g.Children.Add(ring);
        void Paint() { bool on = o.IsSynced(key); double v = o.Progress(tracks); ring.Visibility = on && v < 1 ? Visibility.Visible : Visibility.Collapsed; if (on) ring.To(v); b.Content = on && v >= 1 ? Ico.Done : Ico.Download; b.ToolTip = !on ? "Télécharger pour écouter hors ligne" : v >= 1 ? "Téléchargé. Cliquer pour supprimer le téléchargement" : $"Téléchargement : {v:0 %}. Cliquer pour annuler"; System.Windows.Automation.AutomationProperties.SetName(b, (string)b.ToolTip); if (on) b.SetResourceReference(Control.ForegroundProperty, "Accent"); else b.ClearValue(Control.ForegroundProperty); }
        Paint(); g.Loaded += (_, _) => { o.Changed -= Paint; o.Changed += Paint; Paint(); }; g.Unloaded += (_, _) => o.Changed -= Paint; return g;
    }

    static FrameworkElement ToolsView(Tools t) { if (t.View.Parent is ContentControl old) old.Content = null; return t.View; }
    static FrameworkElement GridView(CardGrid g) { var w = new WrapPanel { Margin = new(4, 4, 0, 10) }; foreach (var c in g.Cards) { var v = new CardView(c); Stage.Enter(v, 38, 24); w.Children.Add(v); } return w; }

    /// <summary>Import en cours, à reprendre, ou liste des titres introuvables.</summary>
    static FrameworkElement ImportView(Playlist l)
    {
        var root = new Border { Style = Ui.Res<Style>("Panel"), Margin = new(4, 0, 4, 14), Padding = new(20, 12, 12, 12) }; var g = new Grid { MinHeight = 34 }; root.Child = g; var t = Ui.Text("", 14, "Ink"); t.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(t);
        var b = Ui.Pill("", () => { if (l.Pending.Count > 0) _ = W.Resume(l); else _ = W.ShowMissing(l); }); b.Height = 32; b.HorizontalAlignment = HorizontalAlignment.Right; g.Children.Add(b);
        void Paint() { int n = l.Pending.Count; t.Text = n > 0 && W.Importing ? $"Import en cours : encore {n} titre{(n > 1 ? "s" : "")}" : n > 0 ? $"Il reste {n} titre{(n > 1 ? "s" : "")} à importer" : $"{l.Missing.Count} titre{(l.Missing.Count > 1 ? "s" : "")} introuvable{(l.Missing.Count > 1 ? "s" : "")} sur YouTube"; b.Content = n > 0 ? "Reprendre" : "Voir"; b.Visibility = n > 0 && W.Importing ? Visibility.Collapsed : Visibility.Visible; }
        Paint(); root.Loaded += (_, _) => { W.ImportStep -= Paint; W.ImportStep += Paint; Paint(); }; root.Unloaded += (_, _) => W.ImportStep -= Paint; return root;
    }

    /// <summary>Avancement global des téléchargements.</summary>
    static FrameworkElement StripView()
    {
        var o = W.Offline; var root = new Border { Style = Ui.Res<Style>("Panel"), Margin = new(4, 0, 4, 16), Padding = new(20, 14, 14, 14) }; var g = new Grid { MinHeight = 34 }; root.Child = g; var t = Ui.Text("", 14, "Ink"); t.VerticalAlignment = VerticalAlignment.Top; var tr = new Border { Height = 5, CornerRadius = new(2.5), Background = Ui.Frozen("#22FFFFFF"), VerticalAlignment = VerticalAlignment.Bottom }; var scale = new ScaleTransform(0, 1); var bar = new Border { Height = 5, CornerRadius = new(2.5), VerticalAlignment = VerticalAlignment.Bottom, RenderTransform = scale }; bar.SetResourceReference(Border.BackgroundProperty, "AccentGrad"); var retry = Ui.Pill("Réessayer", o.Retry); retry.Height = 32; retry.HorizontalAlignment = HorizontalAlignment.Right; g.Children.Add(t); g.Children.Add(tr); g.Children.Add(bar); g.Children.Add(retry);
        void Paint()
        {
            int bad = o.FailedCount; var (d, n) = o.Batch; bool w = o.Working; root.Visibility = w || bad > 0 ? Visibility.Visible : Visibility.Collapsed; tr.Visibility = bar.Visibility = w ? Visibility.Visible : Visibility.Collapsed; retry.Visibility = !w && bad > 0 ? Visibility.Visible : Visibility.Collapsed;
            t.Text = w ? (o.Active ? $"{n - d} titres en attente d'une connexion" : $"Téléchargement : {d} sur {n}") : $"{bad} titre{(bad > 1 ? "s n'ont" : " n'a")} pas pu être téléchargé{(bad > 1 ? "s" : "")}"; t.VerticalAlignment = w ? VerticalAlignment.Top : VerticalAlignment.Center; scale.BeginAnimation(ScaleTransform.ScaleXProperty, Ui.Anim(n == 0 ? 0 : d / (double)n, 400));
        }
        Paint(); root.Loaded += (_, _) => { o.Changed -= Paint; o.Changed += Paint; Paint(); }; root.Unloaded += (_, _) => o.Changed -= Paint; return root;
    }

    /// <summary>Grand bandeau d'accueil : le titre en cours, prêt à repartir.</summary>
    static FrameworkElement FeatureView()
    {
        var p = W.Player; var g = new Grid { Height = 208, Margin = new(4, 0, 4, 18) }; var bg = new Border { CornerRadius = new(26) }; g.Children.Add(bg); g.Children.Add(new Border { CornerRadius = new(26), Background = Ui.Frozen("#3807040F"), BorderBrush = Ui.Res<Brush>("Rim"), BorderThickness = new(1) });
        var art = new Border { Width = 160, Height = 160, CornerRadius = new(20), HorizontalAlignment = HorizontalAlignment.Left, Margin = new(24, 0, 0, 0), Cursor = Cursors.Hand }; Images.SetPx(art, 500); RenderOptions.SetBitmapScalingMode(art, BitmapScalingMode.HighQuality); art.MouseLeftButtonUp += (_, _) => W.ToggleFull(); g.Children.Add(art);
        var s = new StackPanel { Margin = new(210, 0, 24, 0), VerticalAlignment = VerticalAlignment.Center }; var title = new TextBlock { FontSize = 31, FontFamily = Ui.Display, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis }; var artist = Ui.Text("", 15, "Ink2"); artist.Margin = new(1, 4, 0, 18); s.Children.Add(title); s.Children.Add(artist);
        var row = new StackPanel { Orientation = Orientation.Horizontal }; var go = Ui.Pill("", p.Toggle, true); go.Margin = new(0, 0, 10, 0); row.Children.Add(go); row.Children.Add(Ui.Pill("Lancer une radio", () => { if (p.Current is { } c) p.PlayRadio(c); }, false, Ico.Radio)); s.Children.Add(row); g.Children.Add(s); string? shown = null;
        async void Paint()
        {
            go.Content = p.WantPlay ? "Mettre en pause" : "Reprendre"; if (p.Current is not { } t || shown == t.Id) return; shown = t.Id; title.Text = t.Title; artist.Text = t.Artist; Images.SetSrc(art, t.Thumb); var m = await Images.MoodOf(t.Thumb); if (shown != t.Id) return;
            bg.Background = new ImageBrush(m.Blur) { Stretch = Stretch.UniformToFill, Viewbox = new(0, .2, 1, .6) }; if (bg.IsLoaded) { Ui.Fade(bg, 1, 500, .3); Ui.Pop(art, .92); }
        }
        Paint(); g.Loaded += (_, _) => { p.TrackChanged -= Paint; p.StateChanged -= Paint; p.TrackChanged += Paint; p.StateChanged += Paint; }; g.Unloaded += (_, _) => { p.TrackChanged -= Paint; p.StateChanged -= Paint; }; return g;
    }

    static FrameworkElement MoodsView(Moods m)
    {
        var u = new UniformGrid { Columns = 4, Margin = new(0, 0, 0, 12) }; u.SizeChanged += (_, _) => u.Columns = Math.Clamp((int)(u.ActualWidth / 210), 2, 6);
        foreach (var (name, q, a, b) in m.List)
        {
            var z = new ScaleTransform(1, 1); var t = new Button { Cursor = Cursors.Hand, Height = 86, Margin = new(5), RenderTransform = z, RenderTransformOrigin = new(.5, .5), FocusVisualStyle = Ui.Res<Style>("Focus") }; var f = new FrameworkElementFactory(typeof(Grid)); var bd = new FrameworkElementFactory(typeof(Border)); bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(20)); bd.SetValue(Border.BackgroundProperty, Covers.Grad(a, b)); bd.SetValue(Border.BorderBrushProperty, Ui.Frozen("#40FFFFFF")); bd.SetValue(Border.BorderThicknessProperty, new Thickness(1)); f.AppendChild(bd); f.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter))); t.Template = new ControlTemplate(typeof(Button)) { VisualTree = f };
            t.Content = new TextBlock { Text = name, FontSize = 17, FontFamily = Ui.Display, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new(18, 0, 10, 14), VerticalAlignment = VerticalAlignment.Bottom }; void Z(double v) { z.BeginAnimation(ScaleTransform.ScaleXProperty, Ui.Anim(v, 480, null, Ui.Spring)); z.BeginAnimation(ScaleTransform.ScaleYProperty, Ui.Anim(v, 480, null, Ui.Spring)); }
            t.MouseEnter += (_, _) => Z(1.035); t.MouseLeave += (_, _) => Z(1); t.Click += (_, _) => W.GoMood(name, q); Stage.Enter(u, 0); u.Children.Add(t);
        }
        return u;
    }

    static FrameworkElement SectionView(Section s)
    {
        var g = new Grid { Margin = new(4, 14, 4, 10) }; g.Children.Add(Ui.Text(s.Text, 20, "Ink", FontWeights.SemiBold));
        if (s.Action != null) { var b = Ui.Pill(s.Label ?? "", s.Action); b.HorizontalAlignment = HorizontalAlignment.Right; b.Height = 32; b.FontSize = 13; g.Children.Add(b); }
        return g;
    }

    static FrameworkElement ShelfView(Shelf s)
    {
        var g = new Grid { Margin = new(4, 14, 0, 12) }; g.RowDefinitions.Add(new() { Height = GridLength.Auto }); g.RowDefinitions.Add(new());
        var row = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var c in s.Cards.Take(24)) { var v = new CardView(c); Stage.Enter(v, 30, 24); row.Children.Add(v); }
        var sv = new ScrollViewer { Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Padding = new(0) };
        sv.Loaded += (_, _) => Smooth.Attach(sv, true); Grid.SetRow(sv, 1);
        var head = new DockPanel { Margin = new(0, 0, 4, 10) }; var nav = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(nav, Dock.Right);
        Button l = Ui.IconButton(Ico.Left, "Précédent", () => Smooth.To(sv, Smooth.Target(sv) - sv.ViewportWidth * .8), 32, 11), r = Ui.IconButton(Ico.Right, "Suivant", () => Smooth.To(sv, Smooth.Target(sv) + sv.ViewportWidth * .8), 32, 11);
        sv.ScrollChanged += (_, _) => { nav.Visibility = sv.ScrollableWidth > 1 ? Visibility.Visible : Visibility.Hidden; l.IsEnabled = sv.HorizontalOffset > 1; r.IsEnabled = sv.HorizontalOffset < sv.ScrollableWidth - 1; };
        nav.Children.Add(l); nav.Children.Add(r); head.Children.Add(nav); head.Children.Add(Ui.Text(s.Title, 20, "Ink", FontWeights.SemiBold)); g.Children.Add(head); g.Children.Add(sv); return g;
    }

    static FrameworkElement QuickView(Quick q)
    {
        var u = new UniformGrid { Columns = 2, Margin = new(0, 0, 0, 8) }; u.SizeChanged += (_, _) => u.Columns = u.ActualWidth > 860 ? 3 : 2;
        foreach (var c in q.Cards)
        {
            var g = new Grid { Height = 62, Margin = new(4), Background = Brushes.Transparent, Cursor = Cursors.Hand }; var bg = new Border { CornerRadius = new(14), Background = Ui.Res<Brush>("Hover") }; var hi = new Border { CornerRadius = new(14), Background = Ui.Res<Brush>("Hover"), Opacity = 0 };
            var art = new Border { Width = 50, Height = 50, CornerRadius = new(10), HorizontalAlignment = HorizontalAlignment.Left, Margin = new(6, 0, 0, 0) }; Images.SetPx(art, 120); Images.SetSrc(art, c.Thumb);
            var s = new StackPanel { Margin = new(68, 0, 56, 1), VerticalAlignment = VerticalAlignment.Center }; s.Children.Add(Ui.Text(c.Title, 14, "Ink", FontWeights.SemiBold)); s.Children.Add(Ui.Text(c.Subtitle, 12.5, "Ink2"));
            var pl = new Button { Style = Ui.Res<Style>("RoundPlay"), Content = Ico.Play, Width = 38, Height = 38, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 0, 11, 0), Opacity = 0 }; pl.Click += (_, e) => { e.Handled = true; W.PlayCard(c); };
            foreach (var e in new UIElement[] { bg, hi, art, s, pl }) g.Children.Add(e);
            g.MouseEnter += (_, _) => { Ui.Fade(hi, 1, 100); Ui.Fade(pl, 1, 120); if (c.Track != null) W.Player.Cache.Hint(c.Track); }; g.MouseLeave += (_, _) => { Ui.Fade(hi, 0, 160); Ui.Fade(pl, 0, 160); };
            g.MouseLeftButtonUp += (_, _) => W.PlayCard(c); g.MouseRightButtonUp += (_, e) => { if (c.Track != null) { e.Handled = true; Menus.Open(g, c.Track); } }; u.Children.Add(g);
        }
        return u;
    }

    static FrameworkElement ChipsView(Chips c)
    {
        var w = new WrapPanel { Margin = new(4, 10, 0, 6) };
        foreach (var t in c.Texts) { var b = Ui.Pill(t, () => c.Click(t)); b.Height = 34; b.FontSize = 13; b.Padding = new(14, 0, 14, 0); b.Margin = new(0, 0, 8, 8); w.Children.Add(b); }
        return w;
    }

    static FrameworkElement NoteView(Note n)
    {
        var s = new StackPanel { Margin = new(20, 60, 20, 40), MaxWidth = 440 }; var t = Ui.Text(n.Title, 21, "Ink", FontWeights.SemiBold); t.TextAlignment = TextAlignment.Center; t.TextWrapping = TextWrapping.Wrap; var x = Ui.Text(n.Text, 14, "Ink2"); x.TextWrapping = TextWrapping.Wrap; x.TextAlignment = TextAlignment.Center; x.Margin = new(0, 8, 0, 20); s.Children.Add(t); s.Children.Add(x);
        if (n.Button != null) { var b = Ui.Pill(n.Button, n.Click!, true); b.HorizontalAlignment = HorizontalAlignment.Center; s.Children.Add(b); }
        return s;
    }

    static FrameworkElement TopView(Top t)
    {
        var c = t.Card; var g = new Grid { Margin = new(4, 8, 4, 12), Height = 148, Background = Brushes.Transparent, Cursor = Cursors.Hand }; g.Children.Add(new Border { Style = Ui.Res<Style>("Panel") });
        var art = new Border { Width = 112, Height = 112, CornerRadius = new(c.Kind == CardKind.Artist ? 56 : 14), HorizontalAlignment = HorizontalAlignment.Left, Margin = new(18, 0, 0, 0) }; Images.SetPx(art, 300); Images.SetSrc(art, c.Thumb); g.Children.Add(art);
        var s = new StackPanel { Margin = new(152, 0, 90, 4), VerticalAlignment = VerticalAlignment.Center }; s.Children.Add(Ui.Text(c.Title, 28, "Ink", FontWeights.Bold)); var u = Ui.Text(c.Subtitle, 14, "Ink2"); u.Margin = new(1, 6, 0, 0); s.Children.Add(u); g.Children.Add(s);
        var p = new Button { Style = Ui.Res<Style>("RoundPlay"), Content = Ico.Play, Width = 54, Height = 54, FontSize = 20, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 0, 24, 0) }; p.Click += (_, e) => { e.Handled = true; W.PlayCard(c); }; g.Children.Add(p);
        g.MouseLeftButtonUp += (_, _) => { if (c.Kind == CardKind.Song) W.PlayCard(c); else W.OpenCard(c); }; return g;
    }

    static FrameworkElement BonesView(Bones b)
    {
        var s = new StackPanel { Margin = new(4, 16, 0, 0) }; Border B(double w, double h, double r) => new() { Width = w, Height = h, CornerRadius = new(r), Background = Ui.Res<Brush>("Hover"), HorizontalAlignment = HorizontalAlignment.Left };
        if (b.Rows) for (int i = 0; i < 7; i++) { var r = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(11, 0, 0, 16) }; r.Children.Add(B(44, 44, 9)); var x = new StackPanel { Margin = new(14, 4, 0, 0) }; x.Children.Add(B(220 - i * 13 % 60, 13, 6)); var y = B(130, 11, 5); y.Margin = new(0, 9, 0, 0); x.Children.Add(y); r.Children.Add(x); s.Children.Add(r); }
        else for (int k = 0; k < 2; k++) { s.Children.Add(B(190, 20, 8)); var r = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 16, 0, 26) }; for (int i = 0; i < 8; i++) { var q = B(184, 246, 22); q.Margin = new(0, 0, 16, 0); r.Children.Add(q); } s.Children.Add(r); }
        if (Ui.Motion) { var a = new DoubleAnimation(1, .45, TimeSpan.FromMilliseconds(800)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever }; Timeline.SetDesiredFrameRate(a, 30); s.BeginAnimation(OpacityProperty, a); }
        return s;
    }
}

static class SettingsView
{
    public static FrameworkElement Build()
    {
        var w = MainWindow.It; var p = w.Player; var st = p.Store.Settings; var root = new StackPanel { Width = 720, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(4, 0, 0, 30) };
        void Row(string title, string help, FrameworkElement c)
        {
            var g = new Grid { Margin = new(0, 0, 30, 26) }; g.ColumnDefinitions.Add(new()); g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var s = new StackPanel { Margin = new(0, 0, 30, 0) }; s.Children.Add(Ui.Text(title, 15, "Ink", FontWeights.SemiBold)); var h = Ui.Text(help, 13, "Ink2"); h.TextWrapping = TextWrapping.Wrap; h.Margin = new(0, 3, 0, 0); s.Children.Add(h); g.Children.Add(s); c.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(c, 1); g.Children.Add(c); root.Children.Add(g);
        }
        FrameworkElement Slide(double min, double max, double v, double tick, Func<double, string> f, Action<double> set)
        {
            var s = new StackPanel { Orientation = Orientation.Horizontal }; var sl = new Slider { Minimum = min, Maximum = max, Value = v, Width = 210, TickFrequency = tick, IsSnapToTickEnabled = true, SmallChange = tick, LargeChange = tick }; var t = Ui.Text(f(v), 13, "Ink2"); t.Width = 66; t.TextAlignment = TextAlignment.Right; t.VerticalAlignment = VerticalAlignment.Center;
            sl.ValueChanged += (_, e) => { t.Text = f(e.NewValue); set(e.NewValue); p.Store.Save(); }; s.Children.Add(sl); s.Children.Add(t); return s;
        }
        CheckBox Toggle(bool v, string name, Action<bool> set) { var c = new CheckBox { Style = Ui.Res<Style>("Switch"), IsChecked = v }; System.Windows.Automation.AutomationProperties.SetName(c, name); c.Click += (_, _) => { set(c.IsChecked == true); p.Store.Save(); p.Apply(); }; return c; }
        Row("Transition entre les titres", "Le titre suivant démarre pendant que l'autre s'éteint. À 0, ils s'enchaînent sans coupure.", Slide(0, 12, st.Crossfade, 1, v => v == 0 ? "Sans" : $"{v:0} s", v => { st.Crossfade = v; p.Apply(); }));
        Row("Mode DJ", "Hibiki compare les titres à venir, choisit celui qui s'enchaîne le mieux et passe de l'un à l'autre comme un DJ. Il télécharge quelques titres d'avance.", Toggle(st.Dj, "Mode DJ", v => p.SetDj(v)));
        (string, string, Func<bool>, Action) Spot(string t, string help, int w) => (t, help, () => st.DjWhere == w, () => p.SetDjWhere(w));
        Row("DJ : où enchaîner", "Vers la fin : les titres passent presque en entier. Partout : au moins la moitié du titre, puis au meilleur moment. Courts extraits : environ une minute par titre.", BlockView.Pills(new[] { Spot("Vers la fin", "Presque tout le titre", 0), Spot("Partout", "Au moins la moitié du titre", 1), Spot("Courts extraits", "Environ une minute", 2) }));
        (string, string, Func<bool>, Action) Move(Moves m) => (Player.Name(m), Player.Help(m), () => (p.MovesOn & m) != 0, () => p.SetDjMove(m, (p.MovesOn & m) == 0));
        Row("DJ : gestes", "Hibiki choisit parmi ceux qui sont allumés et évite de refaire le même deux fois de suite. Si tout est éteint, il fait un simple fondu.", BlockView.Pills(new[] { Move(Moves.Mix), Move(Moves.Filter), Move(Moves.Cut), Move(Moves.Echo), Move(Moves.Roll), Move(Moves.Brake) }));
        Row("Volume égal entre les titres", "Baisse les titres trop forts et remonte les plus faibles.", Toggle(st.Normalize, "Volume égal", v => st.Normalize = v));
        Row("Continuer avec des titres similaires", "Quand la file se termine, Hibiki enchaîne dans le même style, en évitant ce que tu viens d'entendre.", Toggle(st.Autoplay, "Titres similaires", v => { st.Autoplay = v; p.PrepareNext(); }));
        static Slider Share(double v, Action<double> set) { var s = new Slider { Minimum = 0, Maximum = 1, Value = v, Width = 190, VerticalAlignment = VerticalAlignment.Center }; System.Windows.Automation.AutomationProperties.SetName(s, "Part de découvertes"); s.ValueChanged += (_, _) => set(s.Value); return s; }
        void Head(string t) { var h = Ui.Text(t, 20, "Ink", FontWeights.SemiBold); h.Margin = new(0, 10, 0, 16); root.Children.Add(h); }
        Head("Égaliseur"); var eq = new EqView { Width = 690, HorizontalAlignment = HorizontalAlignment.Left }.Bind(p); var chips = new WrapPanel { Margin = new(0, 0, 0, 12) };
        foreach (var (n, v) in EqView.Presets) { var c = Ui.Pill(n, () => p.SetEq(v)); c.Height = 34; c.FontSize = 13; c.Padding = new(14, 0, 14, 0); c.Margin = new(0, 0, 8, 8); chips.Children.Add(c); }
        root.Children.Add(chips); eq.Margin = new(0, 0, 0, 26); root.Children.Add(eq);
        Head("Apparence");
        var icons = new WrapPanel { Width = 290 }; Action? ring = null; foreach (var (key, name) in AppIcon.All)
        {
            var b = new Button { Width = 50, Height = 50, Margin = new(0, 0, 8, 8), ToolTip = name, Cursor = System.Windows.Input.Cursors.Hand, Style = Ui.Res<Style>("IconBtn"), Content = new Image { Source = AppIcon.Image(key), Width = 38, Height = 38 } }; RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.HighQuality); System.Windows.Automation.AutomationProperties.SetName(b, "Icône " + name);
            ring += () => { bool on = AppIcon.Known(st.AppIcon) == key; if (on) b.SetResourceReference(Control.BackgroundProperty, "AccentGrad"); else b.ClearValue(Control.BackgroundProperty); System.Windows.Automation.AutomationProperties.SetItemStatus(b, on ? "Choisie" : ""); }; b.Click += (_, _) => { w.SetIcon(key); ring!(); }; icons.Children.Add(b);
        }
        ring!(); Row("Icône de l'application", "Dans la fenêtre, la barre des tâches et sur tes raccourcis.", icons);
        Row("Animations", "Fond vivant, entrées en cascade, spectre et ressorts. À couper pour économiser la batterie.", Toggle(st.Motion, "Animations", v => { st.Motion = v; w.ApplyMotion(); }));
        Row("Réseau de points", "Les points reliés en fond, comme dans Hikari. Ils suivent la souris et réagissent aux basses.", Toggle(st.Graph, "Réseau de points", v => { st.Graph = v; w.ApplyMotion(); }));
        Row("Couleurs de la pochette", "L'interface prend les couleurs du titre en cours. Sinon, elle reste violette.", Toggle(st.CoverColors, "Couleurs de la pochette", v => { st.CoverColors = v; w.Recolor(); }));
        Head("Recommandations");
        Row("Découvertes", "Plus à gauche, des titres que tu connais. Plus à droite, des nouveautés.", Share(st.Discovery, v => { st.Discovery = v; p.Store.Save(); }));
        Row("Ce que Hibiki a appris", "Tes goûts sont calculés et gardés uniquement sur cet ordinateur.", Ui.Pill("Oublier", async () => { if (await w.Confirm("Oublier tes goûts ?", "Les recommandations repartiront de zéro. Tes titres aimés et tes playlists ne changent pas.", "Oublier")) { w.Taste.Forget(); w.Say("C'est oublié"); } }));
        Head("Changer d'appareil");
        Row("Enregistrer ma bibliothèque", "Un fichier avec tes playlists, titres aimés, effets et goûts, à ouvrir dans Hibiki sur un autre ordinateur ou ton téléphone. Aucun compte.", Ui.Pill("Enregistrer", w.SaveLibrary));
        Row("Reprendre une bibliothèque", "Ajoute ce qui manque ici, sans rien effacer.", Ui.Pill("Choisir un fichier", w.PickLibrary));
        Head("Hors ligne");
        Row("Mode hors ligne", "N'utilise que les titres téléchargés, sans aucune connexion.", Toggle(st.OfflineMode, "Mode hors ligne", v => w.Offline.SetMode(v)));
        var kept = Ui.Text($"{p.Cache.OfflineSize() / 1e6:0} Mo", 14, "Ink2"); Row("Titres téléchargés", "Ils ne sont jamais effacés automatiquement.", kept);
        Row("Espace pour les titres déjà écoutés", "Ils se relancent instantanément. Les plus anciens sont effacés quand la limite est atteinte.", Slide(0.5, 10, st.CacheGb, 0.5, v => $"{v:0.#} Go", v => st.CacheGb = v));
        var size = Ui.Text("", 13, "Ink2"); void Show() => size.Text = $"{p.Cache.Size() / 1e6:0} Mo utilisés";
        Show(); size.VerticalAlignment = VerticalAlignment.Center; size.Margin = new(0, 0, 14, 0); var line = new StackPanel { Orientation = Orientation.Horizontal }; line.Children.Add(size); line.Children.Add(Ui.Pill("Vider", () => { p.Cache.Trim(0); Show(); }));
        Row("Vider cet espace", "Tes titres aimés et tes playlists sont conservés.", line);
        Head("Raccourcis");
        foreach (var (k, t) in new[] { ("Espace", "Lecture ou pause"), ("Ctrl + ← →", "Titre précédent ou suivant"), ("← →", "Reculer ou avancer de 5 secondes"), ("Ctrl + F", "Rechercher"), ("Ctrl + L", "Aimer le titre en cours"), ("Échap", "Fermer l'écran de lecture") })
        { var g = new Grid { Margin = new(0, 0, 0, 12) }; g.ColumnDefinitions.Add(new() { Width = new(150) }); g.ColumnDefinitions.Add(new()); g.Children.Add(Ui.Text(k, 14, "Ink")); var x = Ui.Text(t, 14, "Ink2"); Grid.SetColumn(x, 1); g.Children.Add(x); root.Children.Add(g); }
        // La page suit la place disponible, par exemple quand la file est ouverte à côté.
        var page = new Grid(); page.SizeChanged += (_, e) => root.Width = Math.Clamp(e.NewSize.Width - 4, 420, 720); page.Children.Add(root); return page;
    }
}
