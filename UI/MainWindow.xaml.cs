using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Hibiki.Audio;
using Hibiki.Core;

namespace Hibiki.UI;

public partial class MainWindow : Window
{
    public static MainWindow It { get; private set; } = null!;
    public Player Player { get; } public NowPlaying Now { get; } public Offline Offline { get; } public Taste Taste { get; }
    readonly Store _store = new(); readonly StreamCache _cache = new(); readonly Engine _engine; readonly bool _test; MediaKeys? _keys;
    readonly SolidColorBrush _accent = new(), _soft = new() { Opacity = .22 };
    static readonly DependencyProperty TintProperty = DependencyProperty.Register("Tint", typeof(Color), typeof(MainWindow), new PropertyMetadata(Color.FromRgb(0xA7, 0x8B, 0xFA)));
    static readonly DependencyProperty Tint2Property = DependencyProperty.Register("Tint2", typeof(Color), typeof(MainWindow), new PropertyMetadata(Color.FromRgb(0xF0, 0x8B, 0xF4)));
    readonly Stack<PageView> _back = new(); PageView? _page;
    readonly Button _playBtn, _shuffle, _repeat, _queueBtn, _mute, _maxBtn, _moon; Mini? _mini; public Mini? MiniWindow => _mini; readonly Slider _vol; double _beforeMute = .7; PageView? _queue;
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(100) }, _type = new() { Interval = TimeSpan.FromMilliseconds(320) };
    CancellationTokenSource? _search; List<Shelf>? _home, _charts; DateTime _homeAt; bool _frames; TimeSpan _last; int _mood;

    public MainWindow(bool test)
    {
        It = this; _test = test; _engine = new Engine(test); Player = new Player(_store, _cache, _engine, Dispatcher); _cache.LimitGb = () => _store.Settings.CacheGb; _store.OnUi = f => Dispatcher.CheckAccess() ? f() : Dispatcher.Invoke(f);
        Offline = new Offline(_store, _cache, Dispatcher); YtMusic.Blocked = () => Offline.Active; Player.Offline = () => Offline.Active; Player.Usable = t => !Offline.Active || _cache.OnDisk(t.Id);
        Taste = new Taste(_store, id => YtMusic.Radio(id)) { Usable = t => Player.Usable(t), Offline = () => Offline.Active }; Player.Taste = Taste; Taste.MixChanged += () => { if (_page is { Key: "foryou", Rebuild: { } r } q) q.Set(r(), false); };
        // WPF gèle les pinceaux partagés ; une liaison l'en empêche, ce qui permet d'animer la couleur d'accent partout à la fois.
        void Bind(DependencyObject o, DependencyProperty to, DependencyProperty from) => System.Windows.Data.BindingOperations.SetBinding(o, to, new System.Windows.Data.Binding { Source = this, Path = new PropertyPath(from) });
        LinearGradientBrush Grad(double opacity) { var g = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 1), Opacity = opacity }; var a = new GradientStop { Offset = 0 }; var b = new GradientStop { Offset = 1 }; Bind(a, GradientStop.ColorProperty, TintProperty); Bind(b, GradientStop.ColorProperty, Tint2Property); g.GradientStops.Add(a); g.GradientStops.Add(b); return g; }
        Bind(_accent, SolidColorBrush.ColorProperty, TintProperty); Bind(_soft, SolidColorBrush.ColorProperty, TintProperty);
        Resources["Accent"] = _accent; Resources["AccentSoft"] = _soft; Resources["AccentGrad"] = Grad(1); Resources["AccentBlob"] = Grad(.42); InitializeComponent();
        if (test) { WindowStartupLocation = WindowStartupLocation.Manual; Left = -6000; Top = 0; ShowInTaskbar = false; ShowActivated = false; }
        Ui.Motion = _store.Settings.Motion && SystemParameters.ClientAreaAnimation;

        Button Win(string g, string tip, Action a) => Ui.IconButton(g, tip, a, 38, 10);
        WinBtns.Children.Add(Win(Ico.Min, "Réduire", () => WindowState = WindowState.Minimized)); WinBtns.Children.Add(_maxBtn = Win(Ico.Max, "Agrandir", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized)); WinBtns.Children.Add(Win(Ico.Close, "Fermer", Close));
        StateChanged += (_, _) => { bool m = WindowState == WindowState.Maximized; Root.Margin = new(m ? 7 : 0); _maxBtn.Content = m ? Ico.Restore : Ico.Max; Ambient(); };

        foreach (var (t, g, k, a) in new (string, string, string, Action)[] { ("Accueil", Ico.Home, "home", GoHome), ("Pour toi", Ico.Star, "foryou", GoForYou), ("Explorer", Ico.Explore, "explore", GoExplore), ("Bibliothèque", Ico.Compass, "library", GoLibrary), ("Titres aimés", Ico.Heart, "liked", GoLiked), ("Téléchargements", Ico.Download, "offline", GoOffline), ("Historique", Ico.Clock, "history", GoHistory) }) Nav.Children.Add(NavItem(t, g, k, a));
        SideGrid.SizeChanged += (_, _) => MoveBlob(false);
        NavBottom.Children.Add(NavItem("Importer de Spotify", Ico.Link, "import", GoImport)); NavBottom.Children.Add(NavItem("Réglages", Ico.Settings, "settings", () => Go("settings", () => new() { new Greeting("Réglages"), new SettingsBlock() }))); AddList.Click += (_, _) => { var m = new ContextMenu { PlacementTarget = AddList, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom }; m.Items.Add(Menus.Item("Nouvelle playlist", Ico.Add, async () => await NewList())); m.Items.Add(Menus.Item("Importer de Spotify ou YouTube", Ico.Link, async () => { if (await Ask("Importer une playlist", "Lien d'une playlist publique Spotify ou YouTube", "", "Importer") is { } l) await Import(l); })); m.IsOpen = true; }; ListsScroll.Loaded += (_, _) => Smooth.Attach(ListsScroll);

        Fx = new FxBar(Player); Ctl.Children.Add(Fx.Left); Ctl.Children.Add(_shuffle = Ui.IconButton(Ico.Shuffle, "Lecture aléatoire", Player.ToggleShuffle)); Ctl.Children.Add(Ui.IconButton(Ico.Prev, "Précédent", Player.Previous, 38, 16));
        _playBtn = new Button { Style = Ui.Res<Style>("RoundPlay"), Width = 46, Height = 46, FontSize = 17, Margin = new(8, 0, 8, 0), Content = Ico.Play }; _playBtn.Click += (_, _) => Player.Toggle(); Ctl.Children.Add(_playBtn);
        Ctl.Children.Add(Ui.IconButton(Ico.Next, "Suivant", Player.Next, 38, 16)); Ctl.Children.Add(_repeat = Ui.IconButton(Ico.Repeat, "Répéter", Player.CycleRepeat)); Ctl.Children.Add(Fx.Right); void Fit() { bool wide = ActualWidth >= FxBar.Wide; BarMid.Width = wide ? new(FxBar.Middle) : new(1.9, GridUnitType.Star); _vol!.Width = wide ? 92 : 60; Fx.Fit(ActualWidth); } SizeChanged += (_, e) => { if (e.WidthChanged) Fit(); };
        RightCtl.Children.Add(Ui.IconButton(Ico.Mic, "Paroles", ToggleFull)); RightCtl.Children.Add(_queueBtn = Ui.IconButton(Ico.List, "File d'attente", ToggleQueue)); RightCtl.Children.Add(_moon = Ui.IconButton(Ico.Moon, "Minuterie", SleepMenu)); RightCtl.Children.Add(Ui.IconButton(Ico.Mini, "Mini-lecteur", OpenMini)); RightCtl.Children.Add(_mute = Ui.IconButton(Ico.Volume, "Couper le son", () => { if (_vol!.Value > 0) { _beforeMute = _vol.Value; _vol.Value = 0; } else _vol.Value = _beforeMute; }));
        _vol = new Slider { Minimum = 0, Maximum = 1, Width = 92, Value = _store.Settings.Volume, LargeChange = .1, SmallChange = .05 }; System.Windows.Automation.AutomationProperties.SetName(_vol, "Volume");
        void VolIcon() => _mute.Content = _vol.Value <= 0 ? Ico.Mute : Ico.Volume; VolIcon(); _vol.ValueChanged += (_, e) => { Player.SetVolume(e.NewValue); VolIcon(); }; RightCtl.Children.Add(_vol); RightCtl.PreviewMouseWheel += (_, e) => { _vol.Value += Math.Sign(e.Delta) * .04; e.Handled = true; };

        ArtBtn.Click += (_, _) => ToggleFull(); BarArtist.Click += (_, _) => { if (Player.Current is { ArtistId: { } id } t) OpenCard(new Card { Kind = CardKind.Artist, Id = id, Title = t.Artist }); };
        LikeBtn.Click += (_, _) => Like(); Wave.Seeked += Player.Seek; Wave.Hovering += s => { PosText.Text = Track.Time(s ?? Player.Position); }; BackBtn.Click += (_, _) => Back();
        SearchBox.MouseLeftButtonDown += (_, _) => SearchText.Focus(); SearchClear.Click += (_, _) => { SearchText.Clear(); SearchText.Focus(); };
        SearchText.GotKeyboardFocus += (_, _) => { SearchBox.BorderBrush = _accent; if (_page?.Key != "search") { ShowSearch(); } }; SearchText.LostKeyboardFocus += (_, _) => SearchBox.BorderBrush = Ui.Res<Brush>("Line");
        SearchText.TextChanged += (_, _) => { bool any = SearchText.Text.Length > 0; SearchHint.Visibility = any ? Visibility.Collapsed : Visibility.Visible; SearchClear.Visibility = any ? Visibility.Visible : Visibility.Collapsed; _type.Stop(); _type.Start(); Instant(SearchText.Text.Trim()); };
        _type.Tick += (_, _) => { _type.Stop(); _ = Search(SearchText.Text.Trim(), false); }; SearchText.KeyDown += (_, e) => { if (e.Key == Key.Enter) { _type.Stop(); _ = Search(SearchText.Text.Trim(), true); } else if (e.Key == Key.Escape) { Keyboard.ClearFocus(); Focus(); e.Handled = true; } };

        ToastBtn.Click += (_, _) => { var a = _toastAct; _toastAct = null; _toast?.Stop(); Ui.Fade(Toast, 0, 160); Toast.IsHitTestVisible = false; a?.Invoke(); };
        OffPill.Click += (_, _) => { if (_store.Settings.OfflineMode) Offline.SetMode(false); else { Say("Nouvel essai de connexion…"); _ = Offline.Probe(); } };
        Imports = new ImportQueue(_store); Imports.Notice += m => Say(m); Imports.Step += () => ImportStep?.Invoke(); _store.SaveFailed += () => Dispatcher.BeginInvoke(() => Say("Hibiki n'arrive pas à enregistrer ta bibliothèque. Vérifie la place sur le disque.")); Offline.Notice += m => Say(m); Offline.Changed += Badge; Offline.ModeChanged += Mode;
        PreviewMouseMove += (_, e) => { var q = e.GetPosition(Root); Graph.Mouse(q, true); _spotTo = q; _moved = DateTime.Now; if (!_frames) Ambient(); if (Spot.Opacity == 0) { _spotAt = q; Ui.Fade(Spot, 1, 500); } };
        MouseLeave += (_, _) => { Graph.Mouse(new(-999, -999), false); Ui.Fade(Spot, 0, 500); }; PreviewMouseLeftButtonDown += (_, e) => { if (_store.Settings.Graph && Ui.Motion && Ui.Parent<System.Windows.Controls.Primitives.ButtonBase>(e.OriginalSource as DependencyObject) == null) Graph.Shock(e.GetPosition(Root)); };
        Now = new NowPlaying(this); Full.Children.Add(Now);
        Player.TrackChanged += OnTrack; Player.StateChanged += OnState; Player.QueueChanged += FillQueue; Player.Notice += m => Say(m); _store.Changed += () => { _mine?.Dirty(); Sidebar(); LikeIcon(); if (_page?.Rebuild is { } r) _page.Set(r(), false); };
        _tick.Tick += (_, _) => Progress(); Activated += (_, _) => Ambient(); Deactivated += (_, _) => Ambient();
        PreviewKeyDown += Keys; MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.XButton1) { if (Now.IsOpen) Now.Close(); else Back(); } };
        WearIcon(); Sidebar(); OnTrack(); OnState(); Mode(); ApplyMotion();
        SourceInitialized += (_, _) => { if (!test) try { _keys = new MediaKeys(new WindowInteropHelper(this).Handle, Player, Dispatcher); } catch (Exception e) { Log.Write("Touches multimédia", e); } };
        ContentRendered += async (_, _) => { if (Player.Current is { } t) { try { await _cache.Open(t); } catch { } } Offline.Start(); _ = Task.Run(Images.TrimDisk); };
        Closing += (_, _) => { Player.StopTrial(false); Player.Close(Leave.Other); _mini?.Leave(); Player.SaveQueue(); _store.Flush(); _engine.Dispose(); };
    }

    /// <summary>Icône des fenêtres ; celle des raccourcis ne change qu'au moment du choix.</summary>
    void WearIcon() { var i = AppIcon.Image(_store.Settings.AppIcon); Icon = i; Logo.Source = i; if (_mini != null) _mini.Icon = i; }
    public void SetIcon(string key)
    {
        _store.Settings.AppIcon = key; _store.Save(); WearIcon(); if (_test && AppIcon.Places == null) return;
        try { AppIcon.Shortcuts(key); Say("Icône changée. Si un raccourci garde l'ancienne, Windows la mettra à jour au prochain démarrage."); } catch (Exception e) { Log.Write("Icône", e); Say("La fenêtre a changé d'icône, mais pas les raccourcis."); }
    }
    public void BringBack() { _mini?.Close(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Show(); Activate(); Topmost = true; Topmost = false; }

    // ---- navigation ----

    RadioButton NavItem(string text, string glyph, string key, Action go) { var b = new RadioButton { Style = Ui.Res<Style>("MainNav"), Content = text, Tag = glyph, Uid = key, Margin = new(0, 1, 0, 1) }; b.Click += (_, _) => go(); return b; }

    void Sidebar()
    {
        Lists.Children.Clear();
        foreach (var l in _store.M.Playlists)
        {
            var b = ListItem(l.Name, $"Playlist  •  {l.Tracks.Count} titre{(l.Tracks.Count > 1 ? "s" : "")}", Covers.Of(l, 38, 9, 120), "pl:" + l.Id, () => GoList(l)); b.AllowDrop = true; b.MouseRightButtonUp += (_, e) => { e.Handled = true; Menus.Open(b, l); };
            b.DragEnter += (_, _) => { if (Drag.T != null) { b.Background = null; b.Opacity = .7; } }; b.DragLeave += (_, _) => b.Opacity = 1; b.DragOver += (_, e) => { e.Effects = Drag.T != null ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; }; b.Drop += (_, _) => { b.Opacity = 1; if (Drag.T is { } t) { Dispatcher.BeginInvoke(() => AddTo(l, new[] { t })); } }; Lists.Children.Add(b);
        }
        foreach (var c in _store.M.Saved) Lists.Children.Add(ListItem(c.Title, c.Kind == CardKind.Artist ? "Artiste" : c.Kind == CardKind.Album ? "Album" : "Playlist", Covers.Image(c.Thumb, 38, c.Kind == CardKind.Artist ? 19 : 9, 120), c.Id, () => OpenCard(c)));
        if (Lists.Children.Count == 0) { var t = Ui.Text("Tes playlists et les albums que tu enregistres apparaîtront ici.", 13, "Ink2"); t.TextWrapping = TextWrapping.Wrap; t.Margin = new(14, 4, 10, 0); Lists.Children.Add(t); }
        MarkNav();
    }

    void MarkNav() { foreach (var b in Nav.Children.OfType<RadioButton>().Concat(Lists.Children.OfType<RadioButton>()).Concat(NavBottom.Children.OfType<RadioButton>())) b.IsChecked = b.Uid == _page?.Key; BackBtn.IsEnabled = _back.Count > 0; Dispatcher.BeginInvoke(() => MoveBlob(true), DispatcherPriority.Loaded); }

    RadioButton ListItem(string name, string sub, FrameworkElement cover, string key, Action go)
    {
        var g = new Grid(); g.ColumnDefinitions.Add(new() { Width = new(49) }); g.ColumnDefinitions.Add(new()); cover.HorizontalAlignment = HorizontalAlignment.Left; g.Children.Add(cover); var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; s.Children.Add(Ui.Text(name, 13.5, "Ink", FontWeights.SemiBold)); s.Children.Add(Ui.Text(sub, 12, "Ink2")); Grid.SetColumn(s, 1); g.Children.Add(s);
        var b = new RadioButton { Style = Ui.Res<Style>("ListNav"), Content = g, Uid = key, Margin = new(0, 1, 2, 1) }; System.Windows.Automation.AutomationProperties.SetName(b, name); b.Click += (_, _) => go(); return b;
    }

    /// <summary>La pastille glisse d'un menu à l'autre avec un ressort.</summary>
    void MoveBlob(bool glide)
    {
        var b = Nav.Children.OfType<RadioButton>().Concat(NavBottom.Children.OfType<RadioButton>()).FirstOrDefault(x => x.IsChecked == true);
        if (b == null || b.ActualHeight < 1) { Ui.Fade(Blob, 0, 180); return; }
        double y = b.TransformToAncestor(SideGrid).Transform(new()).Y; bool was = Blob.Opacity > .1; Ui.Fade(Blob, 1, 180);
        if (glide && was && Ui.Motion) BlobAt.BeginAnimation(TranslateTransform.YProperty, Ui.Anim(y, 620, null, Ui.Spring)); else { BlobAt.BeginAnimation(TranslateTransform.YProperty, null); BlobAt.Y = y; }
    }

    int _ready = -1;
    void Badge()
    {
        int r = Ready().Count; if (r != _ready) { _ready = r; if (_page is { Key: "offline", Rebuild: { } f } pg) pg.Set(f(), false); }
        Marker();
    }
    void Marker() { foreach (var b in Nav.Children.OfType<RadioButton>().Where(b => b.Uid == "offline")) { var (d, n) = Offline.Batch; Ui.SetBadge(b, Offline.Working ? $"{d}/{n}" : ""); } }
    void Mode()
    {
        OffPill.Visibility = Offline.Active ? Visibility.Visible : Visibility.Collapsed; OffPill.Content = Offline.Connected ? "Mode hors ligne  •  Désactiver" : "Pas de connexion";
        if (_page == null || _page.Key is "home" or "explore") { _page = null; Host.Children.Clear(); _home = null; GoHome(); } else if (_page.Rebuild is { } r) _page.Set(r(), false);
    }

    PageView Push(string key)
    {
        if (Now.IsOpen) Now.Close();
        if (_page != null && _page.Key != key) _back.Push(_page);
        if (_back.Count > 20) { var keep = _back.Take(12).Reverse().ToList(); _back.Clear(); foreach (var k in keep) _back.Push(k); }
        var p = new PageView(key); Swap(p); return p;
    }
    void Swap(PageView p)
    {
        var old = _page; Host.Children.Clear(); p.BeginAnimation(OpacityProperty, null); p.IsHitTestVisible = true;
        // L'ancienne page s'efface sous la nouvelle.
        if (old != null && old != p && Ui.Motion) { Host.Children.Add(old); old.IsHitTestVisible = false; var a = Ui.Anim(0, 130); a.Completed += (_, _) => { if (_page != old) Host.Children.Remove(old); }; old.BeginAnimation(OpacityProperty, a); }
        if (p.Key != "search") { _type.Stop(); _search?.Cancel(); } // quitter la recherche l'arrête
        _page = p; Host.Children.Add(p); MarkNav(); if (p.Key != "search" && SearchText.IsKeyboardFocused) { Keyboard.ClearFocus(); Focus(); } }
    void Go(string key, Func<List<object>> build) { var p = Push(key); p.Rebuild = build; p.Set(build()); }
    void Back() { if (_back.Count == 0) return; if (Now.IsOpen) Now.Close(); var p = _back.Pop(); Swap(p); if (p.Rebuild != null) p.Set(p.Rebuild(), false); else if (p.Key == "search" && _searching is { } q) _ = Search(q, false); Ui.Enter(p, 0, 220); }

    static List<object> Rows(List<Track> l, bool num = false) => l.Select((t, i) => (object)new TrackItem(t, l, i, num)).ToList();
    static string Count(List<Track> l) { int m = l.Sum(t => t.Seconds) / 60; return $"{l.Count} titre{(l.Count > 1 ? "s" : "")}" + (m > 0 ? "  •  " + (m >= 60 ? $"{m / 60} h {m % 60:00} min" : $"{m} min") : ""); }

    // Une seule demande à la fois, partagée entre l'accueil et Explorer.
    Task? _homeJob, _chartJob;
    Task HomeNow() { async Task Get() { _home = await YtMusic.Home(); _homeAt = DateTime.Now; } return _homeJob is { IsCompleted: false } ? _homeJob : _homeJob = Get(); }
    Task ChartsNow() { async Task Get() => _charts = await YtMusic.Charts(); return _chartJob is { IsCompleted: false } ? _chartJob : _chartJob = Get(); }

    public async void GoHome()
    {
        var p = Push("home"); var hour = DateTime.Now.Hour; string hi = hour is >= 5 and < 18 ? "Bonjour" : "Bonsoir"; var personal = new List<Shelf>();
        List<object> Make()
        {
            var l = new List<object> { new Greeting(hi) }; if (Player.Current != null) l.Add(new Feature()); var recent = _store.M.History.Where(Player.Usable).Take(6).Select(ToCard).ToList(); if (recent.Count > 1) l.Add(new Quick(recent));
            l.AddRange(personal); if (_home != null) l.AddRange(_home); if (_charts != null) l.AddRange(_charts); return l;
        }
        List<object> Away()
        {
            var l = Make(); if (!Offline.Active) return l; l.RemoveAll(x => x is Shelf); var mine = OfflineCards(); var songs = Ready();
            if (mine.Count > 0) { l.Add(new Section("Disponible hors ligne")); l.Add(new CardGrid(mine)); } if (songs.Count > 0) { l.Add(new Section("Titres téléchargés")); l.AddRange(Rows(songs)); }
            if (songs.Count == 0) l.Add(new Note("Rien à écouter hors ligne", "Une fois connecté, utilise la flèche de téléchargement d'un album ou d'une playlist pour l'emporter.")); return l;
        }
        if (Offline.Active) { p.Rebuild = Away; p.Set(Away()); return; }
        bool fresh = _home != null && DateTime.Now - _homeAt < TimeSpan.FromMinutes(30);
        if (fresh) p.Set(Make()); else { var l = Make(); l.RemoveAll(x => x is Shelf); l.Add(new Bones(false)); p.Set(l); }
        try
        {
            async Task<Shelf?> You() { try { await Taste.Refresh(); Taste.Seen(Choice.Mix); return Taste.M.Mix.Count < 5 ? null : new Shelf { Title = "Pour toi", Cards = Taste.M.Mix.Take(20).Select(ToCard).ToList() }; } catch (Exception e) { Log.Write("Pour toi", e); return null; } }
            var you = You(); var seeds = _store.M.History.Take(60).OrderByDescending(t => _store.M.Plays.GetValueOrDefault(t.Id)).Take(1).ToList(); var mixes = seeds.Select(async s => { try { await you; var r = (await Taste.Around(s)).Where(t => !Taste.Resting(Taste.Key(t))).Prepend(s).ToList(); return new Shelf { Title = "Parce que tu écoutes " + s.Title, Cards = r.Skip(1).Take(20).Select(ToCard).ToList() }; } catch (Exception e) { Log.Write("Recommandations", e); return null; } }).ToList();
            if (!fresh) { var h = HomeNow(); var c = ChartsNow(); await h; try { await c; } catch (Exception e) { Log.Write("Classements", e); } }
            if (await you is { } y) personal.Add(y); personal.AddRange((await Task.WhenAll(mixes)).Where(s => s is { Cards.Count: > 0 })!); if (!fresh || personal.Count > 0) p.Set(Make(), !fresh);
        }
        catch (Exception e) { Log.Write("Accueil", e); p.Set(new() { new Greeting(hi), Offline_(GoHome) }); }
    }
    static Card ToCard(Track t) => new() { Kind = CardKind.Song, Id = t.Id, Title = t.Title, Subtitle = t.Artist, Thumb = t.Thumb, Track = t };
    static Note Failed(Exception e, Action retry) => e is YtMusic.BusyException ? new("YouTube demande une pause", "Trop de demandes d'affilée. Réessaie dans quelques minutes ; ta bibliothèque et tes téléchargements restent disponibles.", "Réessayer", retry) : Offline_(retry);
    static Note Offline_(Action retry) => new("Impossible de charger cette page", "Vérifie ta connexion internet puis réessaie.", "Réessayer", retry);

    Choice _kind = Choice.Mix;
    static readonly (Choice kind, string name, string help)[] Kinds = { (Choice.Mix, "Pour toi", "Un mélange de titres connus et de découvertes"), (Choice.Never, "Jamais écoutés", "Uniquement des titres que tu n'as jamais lancés dans Hibiki"), (Choice.New, "À découvrir", "Rien de ta bibliothèque, mais proche de tes goûts"), (Choice.Known, "Mes valeurs sûres", "Ce que tu aimes déjà, en variant d'une fois sur l'autre"), (Choice.Surprise, "Surprends-moi", "Des artistes que tu n'écoutes pas encore, tirés au hasard") };
    void GoForYou()
    {
        PageView p = null!; Button again = null!; Tools tools = null!; bool busy = false; int turn = 0; var kind = _kind; var shown = new List<Track>();
        Slider s = new() { Minimum = 0, Maximum = 1, Width = 190, Value = _store.Settings.Discovery, VerticalAlignment = VerticalAlignment.Center, Margin = new(12, 0, 12, 0) }; System.Windows.Automation.AutomationProperties.SetName(s, "Part de découvertes"); TextBlock T(string x) { var t = Ui.Text(x, 13.5, "Ink2"); t.VerticalAlignment = VerticalAlignment.Center; return t; }
        var bar = new Grid { Margin = new(4, 0, 4, 12) }; var left = new StackPanel { Orientation = Orientation.Horizontal }; left.Children.Add(T("Titres connus")); left.Children.Add(s); left.Children.Add(T("Découvertes")); bar.Children.Add(left); again = Ui.Pill("Renouveler", () => _ = Load(true)); again.Height = 36; again.FontSize = 13; again.HorizontalAlignment = HorizontalAlignment.Right; bar.Children.Add(again);
        // Le curseur ne concerne que le mélange ; les autres choix disent déjà ce qu'ils contiennent.
        var hint = T(""); bar.Children.Add(hint); var pills = BlockView.Pills(Kinds.Select(k => (k.name, k.help, (Func<bool>)(() => kind == k.kind), (Action)(() => { _kind = kind = k.kind; Look(); _ = Load(false); })))); pills.Margin = new(0, 0, 0, 6); pills.MaxWidth = double.PositiveInfinity; pills.HorizontalAlignment = HorizontalAlignment.Left; void Look() { left.Visibility = kind == Choice.Mix ? Visibility.Visible : Visibility.Collapsed; hint.Visibility = kind == Choice.Mix ? Visibility.Collapsed : Visibility.Visible; hint.Text = Kinds.First(k => k.kind == kind).help; } Look();
        var both = new StackPanel(); both.Children.Add(pills); both.Children.Add(bar); tools = new Tools(both);
        var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) }; wait.Tick += (_, _) => { wait.Stop(); _ = Load(true); }; s.ValueChanged += (_, _) => { _store.Settings.Discovery = s.Value; _store.Save(); wait.Stop(); wait.Start(); };
        p = Push("foryou");
        List<object> Make()
        {
            var l = (kind == Choice.Mix ? Taste.M.Mix : shown).Where(Player.Usable).ToList(); if (l.Count > 0) Taste.Seen(kind); int n = l.Count(t => t.Fresh); var o = new List<object> { new Hero(CardKind.Local, "Pour toi", Count(l) + (n > 0 ? $"  •  {n} découverte{(n > 1 ? "s" : "")}" : ""), null, Ico.Star, l), tools };
            if (l.Count > 0) o.AddRange(Rows(l)); else if (busy) o.Add(new Bones(true)); else o.Add(kind == Choice.Mix || Taste.M.Mix.Count == 0 ? new Note("Hibiki ne te connaît pas encore", "Écoute ou aime quelques titres, et cette page se remplira avec ce qui te ressemble.") : new Note("Rien à proposer ici pour l'instant", "Écoute encore quelques titres, ou essaie un autre choix au-dessus.")); return o;
        }
        async Task Load(bool force)
        {
            int mine = ++turn; var asked = kind; busy = true; if (asked != Choice.Mix) shown = Taste.M.Others.GetValueOrDefault(asked)?.Tracks ?? new(); if (asked != Choice.Mix || Taste.M.Mix.Count == 0) p.Set(Make(), false); again.IsEnabled = false;
            try { var l = await Taste.Select(asked, force); if (mine != turn) return; shown = l; } catch (Exception e) { Log.Write("Pour toi", e); } if (mine != turn) return; busy = false; again.IsEnabled = true; if (_page == p) p.Set(Make(), false);
        }
        p.Rebuild = Make; p.Set(Make()); _ = Load(false);
    }

    List<Track> Ready() => Offline.Wanted().Where(t => Offline.Of(t.Id) == Saved.Yes).ToList();
    Card LikedCard() => new() { Kind = CardKind.Local, Id = "liked", Title = "Titres aimés", Subtitle = $"{_store.M.Liked.Count} titres" };
    static Card ToCard(Playlist l) => new() { Kind = CardKind.Local, Id = "pl:" + l.Id, Title = l.Name, Subtitle = $"{l.Tracks.Count} titre{(l.Tracks.Count > 1 ? "s" : "")}", Own = l };
    List<Card> OfflineCards() { var l = new List<Card>(); if (Offline.IsSynced(Offline.Liked)) l.Add(LikedCard()); l.AddRange(_store.M.Playlists.Where(p => Offline.IsSynced(p.Id)).Select(ToCard)); l.AddRange(_store.M.OfflinePages.Select(p => p.Card)); return l; }

    void GoLiked() => GoTracks("liked", () => _store.M.Liked, l => new Hero(CardKind.Local, "Titres aimés", Count(l), null, Ico.HeartFill, l, null, null, Offline.Liked), null, new Note("Aucun titre aimé", "Clique sur le cœur d'un titre pour le retrouver ici."));
    public void GoList(Playlist l) => GoTracks("pl:" + l.Id, () => l.Tracks, t => new Hero(CardKind.Local, l.Name, Count(l.Tracks), null, null, t, null, l), l, new Note("Cette playlist est vide", "Cherche un titre et fais-le glisser ici, ou importe une playlist avec le bouton +.", "Chercher un titre", () => SearchText.Focus()));
    public void GoImport() => Go("import", () => new() { new Greeting("Importer de Spotify"), new ImportBlock() });
    public void GoMix() { if (_page?.Key != "mix") Go("mix", () => new() { new Greeting("Enchaînement"), new MixBlock() }); }
    void GoTop() => Go("top", () => { var l = _store.MostPlayed(50); var o = new List<object> { new Hero(CardKind.Local, "Tes plus écoutés", Count(l), null, Ico.Star, l) }; if (l.Count == 0) o.Add(new Note("Pas encore assez d'écoutes", "Cette liste se remplit toute seule avec les titres que tu réécoutes.")); o.AddRange(Rows(l, true)); return o; });
    void GoHistory() => Go("history", () => { var l = _store.M.History.ToList(); var o = new List<object> { new Greeting("Historique") }; if (l.Count == 0) o.Add(new Note("Rien pour l'instant", "Les titres que tu écoutes apparaîtront ici.")); o.AddRange(Rows(l)); return o; });

    /// <summary>Liste de l'utilisateur, avec filtre, tri et changement d'ordre à la souris.</summary>
    void GoTracks(string key, Func<List<Track>> source, Func<List<Track>, Hero> hero, Playlist? own, Note empty)
    {
        string filter = "", sort = "Ordre choisi"; var box = new TextBox { Style = Ui.Res<Style>("Input"), MaxLength = 80, Padding = new(13, 0, 10, 0) }; var hint = Ui.Text("Filtrer", 14, "Ink2"); hint.Margin = new(13, 0, 0, 0); hint.IsHitTestVisible = false; hint.VerticalAlignment = VerticalAlignment.Center; var inner = new Grid(); inner.Children.Add(hint); inner.Children.Add(box); System.Windows.Automation.AutomationProperties.SetName(box, "Filtrer cette liste");
        var bar = new Grid { Margin = new(4, 0, 4, 10) }; bar.Children.Add(new Border { Width = 260, Height = 36, CornerRadius = new(13), HorizontalAlignment = HorizontalAlignment.Left, Background = Ui.Res<Brush>("Hover"), BorderBrush = Ui.Res<Brush>("Line"), BorderThickness = new(1), Child = inner });
        if (own == null) sort = "Ajout récent"; string first = sort; var by = Ui.Pill(sort, () => { }); by.Height = 36; by.FontSize = 13; by.HorizontalAlignment = HorizontalAlignment.Right; by.ToolTip = "Trier"; bar.Children.Add(by); var tools = new Tools(bar); var p = Push(key);
        List<object> Make()
        {
            var all = source(); var o = new List<object> { hero(all) }; if (own is { } w && (w.Pending.Count > 0 || w.Missing.Count > 0)) o.Add(new ImportBar(w)); if (all.Count == 0) { if (own?.Pending.Count is null or 0) o.Add(empty); return o; }
            var view = all.Select((t, i) => (t, i)).Where(x => filter.Length == 0 || Has(x.t, filter)); view = sort switch { "Titre" => view.OrderBy(x => x.t.Title, StringComparer.CurrentCultureIgnoreCase), "Artiste" => view.OrderBy(x => x.t.Artist, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.t.Album), "Durée" => view.OrderBy(x => x.t.Seconds), _ => view };
            var l = view.ToList(); var tracks = l.Select(x => x.t).ToList(); bool free = own != null && filter.Length == 0 && sort == first; o.Add(tools); o.AddRange(l.Select((x, n) => (object)new TrackItem(x.t, tracks, n, false, own, x.i, free))); if (l.Count == 0) o.Add(new Note("Aucun titre ne correspond", "Essaie un autre mot.")); return o;
        }
        box.TextChanged += (_, _) => { filter = box.Text.Trim(); hint.Visibility = box.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible; int at = box.CaretIndex; p.Set(Make(), false); Dispatcher.BeginInvoke(() => { box.Focus(); box.CaretIndex = at; }, DispatcherPriority.Input); };
        by.Click += (_, _) => { var m = new ContextMenu { PlacementTarget = by, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom }; foreach (var n in new[] { first, "Titre", "Artiste", "Durée" }) m.Items.Add(Menus.Item(n, sort == n ? "\uE73E" : "", () => { sort = n; by.Content = n; p.Set(Make(), false); })); m.IsOpen = true; };
        p.Rebuild = Make; p.Set(Make());
    }
    static bool Has(Track t, string q) => System.Globalization.CultureInfo.CurrentCulture.CompareInfo is var c && q.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => c.IndexOf($"{t.Title} {t.Artist} {t.Album}", w, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0);

    public void GoLibrary() => Go("library", () =>
    {
        var o = new List<object> { new Greeting("Bibliothèque") }; var l = new List<Card> { LikedCard(), new() { Kind = CardKind.Local, Id = "top", Title = "Tes plus écoutés", Subtitle = "Mise à jour automatique" } }; l.AddRange(_store.M.Playlists.Select(ToCard)); o.Add(new Section("Playlists", () => AddList.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)), "Créer ou importer")); o.Add(new CardGrid(l));
        foreach (var (n, k) in new[] { ("Albums", CardKind.Album), ("Artistes", CardKind.Artist), ("Playlists enregistrées", CardKind.Playlist) }) if (_store.M.Saved.Where(c => c.Kind == k).ToList() is { Count: > 0 } s) { o.Add(new Section(n)); o.Add(new CardGrid(s)); }
        return o;
    });

    public void GoOffline() => Go("offline", () =>
    {
        var l = Ready(); var c = OfflineCards(); var o = new List<object> { new Hero(CardKind.Local, "Téléchargements", Count(l) + $"  •  {_cache.OfflineSize() / 1e6:0} Mo", null, Ico.Download, l), new Strip() };
        if (c.Count > 0) { o.Add(new Section("Playlists et albums")); o.Add(new CardGrid(c)); } if (l.Count > 0) { o.Add(new Section("Tous les titres")); o.AddRange(Rows(l)); }
        else if (!Offline.Working) o.Add(new Note("Emporte ta musique", "Ouvre un album ou une playlist et clique sur la flèche de téléchargement. Pour un seul titre, fais un clic droit puis « Télécharger ».", "Explorer", GoExplore)); return o;
    });

    static readonly Moods AllMoods = new(new() { ("Détente", "chill", "#4F46E5", "#22D3EE"), ("Concentration", "concentration", "#0F766E", "#65A30D"), ("Sport", "workout sport", "#E11D48", "#F97316"), ("Fête", "fête hits", "#C026D3", "#F43F5E"), ("Gaming", "gaming music", "#7C3AED", "#2563EB"), ("Anime", "anime openings", "#DB2777", "#A78BFA"), ("Rap français", "rap français", "#B45309", "#DC2626"), ("Pop", "pop hits", "#D946EF", "#6366F1"), ("Rock", "rock classics", "#991B1B", "#F59E0B"), ("Électro", "electro house", "#0891B2", "#7C3AED"), ("Lo-fi", "lofi beats", "#6D5BD0", "#F0ABFC"), ("Sommeil", "sommeil musique douce", "#1E3A8A", "#6366F1") });
    async void GoExplore()
    {
        var p = Push("explore"); var o = new List<object> { new Greeting("Explorer"), AllMoods }; if (Offline.Active) { o.Add(OffNote()); p.Set(o); return; }
        if (_charts == null) { p.Set(new(o) { new Bones(false) }); try { await ChartsNow(); } catch (Exception e) { Log.Write("Classements", e); o.Add(Offline_(GoExplore)); p.Set(o, false); return; } o.AddRange(_charts!); if (_home != null) o.AddRange(_home); p.Set(o, false); return; }
        o.AddRange(_charts); if (_home != null) o.AddRange(_home); p.Set(o);
    }
    public async void GoMood(string name, string q)
    {
        var p = Push("mood:" + name); if (Offline.Active) { p.Set(new() { new Greeting(name), OffNote() }); return; } p.Set(new() { new Greeting(name), new Bones(false) });
        try { var l = YtMusic.Search(q, YtMusic.Playlists); var s = YtMusic.Search(q, YtMusic.Songs); _ = Task.WhenAll(l, s).ContinueWith(t => _ = t.Exception, TaskScheduler.Default); var o = new List<object> { new Greeting(name) }; if ((await l).cards is { Count: > 0 } c) o.Add(new Shelf { Title = "Playlists", Cards = c }); var t = (await s).tracks; if (t.Count > 0) { o.Add(new Section("Titres")); o.AddRange(Rows(t)); } p.Set(o); }
        catch (Exception e) { Log.Write("Ambiance", e); p.Set(new() { new Greeting(name), Failed(e, () => { _page = null; GoMood(name, q); }) }); }
    }
    Note OffNote() => new("Tu es hors ligne", "Tes titres téléchargés restent disponibles.", "Voir les téléchargements", GoOffline);

    public async void OpenCard(Card c)
    {
        if (c.Kind == CardKind.Song) { PlayCard(c); return; }
        if (c.Id == "liked") { GoLiked(); return; } if (c.Id == "top") { GoTop(); return; } if (c.Own != null) { GoList(c.Own); return; }
        if (_page?.Key == c.Id && !Now.IsOpen) return;
        List<object>? Kept() => Offline.Page(c.Id) is { } k ? new List<object> { new Hero(k.Card.Kind, k.Card.Title, k.Subtitle, k.Card.Thumb, null, k.Tracks, k.Card) }.Concat(Rows(k.Tracks, k.Card.Kind == CardKind.Album)).ToList() : null;
        if (Offline.Active) { Push(c.Id).Set(Kept() ?? new() { OffNote() }); return; }
        var p = Push(c.Id); p.Set(new() { new Hero(c.Kind, c.Title, c.Subtitle, c.Thumb, null, new()), new Bones(true) });
        try
        {
            var d = await YtMusic.Open(c); var l = new List<object> { new Hero(d.Kind, d.Title, d.Subtitle, d.Thumb, null, d.Tracks, c) };
            if (d.Kind == CardKind.Artist && d.Tracks.Count > 0) l.Add(new Section("Titres populaires")); if (d.Tracks.Count == 0 && d.Shelves.Count == 0) l.Add(new Note("Rien à écouter ici", "YouTube ne propose aucun titre pour cette page.")); l.AddRange(Rows(d.Tracks, d.Kind == CardKind.Album)); if (d.Partial) l.Add(new Note("La suite de la liste n'a pas pu être chargée", $"Seuls les {d.Tracks.Count} premiers titres sont là.", "Réessayer", () => { _page = null; OpenCard(c); })); l.Add(new Section("")); l.AddRange(d.Shelves); p.Set(l, false);
        }
        catch (Exception e) { Log.Write("Page " + c.Id, e); p.Set(Kept() ?? new() { Failed(e, () => { _page = null; OpenCard(c); }) }); }
    }

    public async void PlayCard(Card c)
    {
        if (c.Track != null) { Player.Play(new[] { c.Track.Mine() }, 0); return; }
        if (c.Own != null) { Player.Play(c.Own.Tracks, 0, false); return; } if (c.Id == "liked") { Player.Play(_store.M.Liked, 0, false); return; } if (c.Id == "top") { Player.Play(_store.MostPlayed(50), 0, false); return; }
        if (Offline.Page(c.Id) is { } k) { Player.Play(k.Tracks, 0, false); return; }
        int asked = ++Player.Asked; try { var d = await YtMusic.Open(c); if (asked != Player.Asked) return; if (d.Tracks.Count > 0) Player.Play(d.Tracks, 0, false); else Say("Rien à lire ici"); } catch (Exception e) { Log.Write("Lecture de " + c.Id, e); Say("Impossible de charger. Vérifie ta connexion internet."); }
    }

    // ---- recherche ----

    LibrarySearch? _mine;
    /// <summary>Ce que l'utilisateur possède déjà et qui correspond, avec les identifiants pour ne pas les répéter plus bas.</summary>
    List<object> Mine(string q, HashSet<string> ids)
    {
        _mine ??= new(_store, () => Offline.Wanted()); var o = new List<object>(); var r = _mine.Find(q, 12); var t = r.Tracks.Where(Player.Usable).Take(4).ToList(); foreach (var x in t) ids.Add(x.Id);
        var cards = r.Lists.Select(ToCard).Concat(r.Saved).Concat(r.Artists.Where(a => a.Id != null).Select(a => new Card { Kind = CardKind.Artist, Id = a.Id!, Title = a.Name, Subtitle = "Artiste", Thumb = a.Thumb })).DistinctBy(c => c.Id).Take(8).ToList();
        if (t.Count == 0) { if (cards.Count > 0) o.Add(new Shelf { Title = "Dans ta bibliothèque", Cards = cards }); return o; } o.Add(new Section("Dans ta bibliothèque")); o.AddRange(t.Select(x => (object)new TrackItem(x, new() { x }, 0))); if (cards.Count > 0) o.Add(new Shelf { Title = "Tes playlists, albums et artistes", Cards = cards }); return o;
    }
    /// <summary>À chaque lettre : la bibliothèque répond tout de suite, YouTube suit quand la frappe se calme.</summary>
    void Instant(string q)
    {
        if (_page is not { Key: "search" } p || q.Length < 2 || Offline.Active || Importer.Spotify(q) != null) return; var l = Mine(q, new()); if (l.Count == 0) return; _search?.Cancel(); _searching = null; l.Add(new Bones(true)); p.Set(l, false);
    }
    void ShowSearch() { _mine?.Dirty(); var p = Push("search"); if (SearchText.Text.Trim().Length > 0) { _ = Search(SearchText.Text.Trim(), false); return; } p.Set(Idle()); }
    List<object> Idle()
    {
        var l = new List<object> { new Greeting("Rechercher") }; if (_store.M.Searches.Count > 0) { l.Add(new Section("Recherches récentes", () => { _store.M.Searches.Clear(); _store.Save(); _page?.Set(Idle()); }, "Effacer")); l.Add(new Chips(_store.M.Searches, Query)); }
        if (_charts != null) l.AddRange(_charts); return l;
    }
    public void Query(string q) { SearchText.Text = q; SearchText.CaretIndex = q.Length; _type.Stop(); _ = Search(q, true); }

    string? _searching; // la recherche pas encore affichée en entier
    async Task Search(string q, bool commit)
    {
        if (commit && q == _searching && _page?.Key == "search" && _search is { IsCancellationRequested: false } && q.Length > 0) { _store.Searched(q); return; } // Entrée pendant que la même recherche arrive
        _searching = null;
        _search?.Cancel(); var cts = _search = new(); var ct = cts.Token; var p = _page?.Key == "search" ? _page : Push("search");
        if (q.Length == 0) { p.Set(Idle()); return; }
        if (Importer.Spotify(q) != null) { SearchText.Clear(); _type.Stop(); await Import(q); return; }
        if (Offline.Active)
        {
            _mine ??= new(_store, () => Offline.Wanted()); var mine = _mine.Find(q, 1000).Tracks.Where(Player.Usable).Take(100).ToList(); var o = new List<object> { new Section("Dans tes titres hors ligne") }; if (mine.Count == 0) o.Add(new Note("Aucun résultat hors ligne", "Seuls tes titres téléchargés sont disponibles sans connexion.")); o.AddRange(Rows(mine)); p.Set(o); return;
        }
        var (vid, list) = YtMusic.ParseLink(q);
        if (list != null && !list.StartsWith("RD")) { SearchText.Clear(); _type.Stop(); OpenCard(new Card { Kind = CardKind.Playlist, Id = "VL" + list, Title = "Playlist" }); return; }
        if (vid != null) { SearchText.Clear(); _type.Stop(); int asked = ++Player.Asked; try { var r = await YtMusic.Radio(vid); if (asked != Player.Asked) return; if (r.FirstOrDefault(t => t.Id == vid) is { } t) Player.Play(new[] { t }, 0); else Say("Cette vidéo n'est pas lisible"); } catch (Exception e) { Log.Write("Lien", e); Say("Ce lien n'a pas pu être ouvert"); } return; }
        _searching = q; if (commit) _store.Searched(q); var known = new HashSet<string>(); var own = Mine(q, known); p.Set(new(own) { new Bones(true) }, false);
        try
        {
            var sug = YtMusic.Suggest(q, ct); var songs = YtMusic.Search(q, YtMusic.Songs, ct); var top = YtMusic.Search(q, null, ct);
            _ = Task.WhenAll(sug, top, songs).ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
            var tracks = (await songs).tracks; ct.ThrowIfCancellationRequested(); if (tracks.Count > 0) _cache.Hint(tracks[0]);
            async Task<T?> Try<T>(Task<T> t) { try { return await t; } catch (HttpRequestException e) { Log.Write("Recherche", e); return default; } }
            var tc = (await Try(top)).cards?.FirstOrDefault(); var s = await Try(sug); var l = new List<object>(own);
            if (s is { Count: > 1 }) l.Add(new Chips(s.Where(x => !x.Equals(q, StringComparison.CurrentCultureIgnoreCase)).Take(5).ToList(), Query)); if (tc != null) l.Add(new Top(tc));
            if (tracks.Any(t => !known.Contains(t.Id))) { l.Add(new Section("Titres")); l.AddRange(tracks.Where(t => !known.Contains(t.Id)).Select(t => (object)new TrackItem(t, new() { t }, 0)).Take(8)); }
            if (ct.IsCancellationRequested) return;
            if (tracks.Count == 0 && tc == null) { l.Add(new Note("Aucun résultat pour « " + q + " »", "Vérifie l'orthographe ou essaie avec le nom de l'artiste.")); _searching = null; p.Set(l); return; }
            p.Set(new(l) { new Bones(false) }, own.Count == 0); if (!commit) await Task.Delay(900, ct); // le reste seulement quand la frappe est finie, pour ne pas surcharger YouTube
            var rest = new[] { ("Artistes", YtMusic.Artists), ("Albums", YtMusic.Albums), ("Playlists", YtMusic.Playlists) }.Select(x => (x.Item1, task: Try(YtMusic.Search(q, x.Item2, ct)))).ToList();
            foreach (var (name, t) in rest) if ((await t).cards is { Count: > 0 } cards) l.Add(new Shelf { Title = name, Cards = cards });
            if (!ct.IsCancellationRequested) { _searching = null; p.Set(l, false); }
        }
        catch (Exception) when (ct.IsCancellationRequested) { }
        catch (YtMusic.BusyException) { _searching = null; p.Set(new(own) { new Note("Trop de recherches d'affilée", "YouTube demande une pause. Attends quelques minutes ; ta bibliothèque et tes téléchargements restent disponibles.", "Réessayer", () => _ = Search(q, commit)) }); }
        catch (Exception e) { _searching = null; Log.Write("Recherche", e); p.Set(new(own) { Offline_(() => _ = Search(q, false)) }); }
    }

    // ---- barre de lecture ----

    async void OnTrack()
    {
        var t = Player.Current; Info.Visibility = LikeBtn.Visibility = t == null ? Visibility.Hidden : Visibility.Visible; ArtBtn.IsEnabled = t != null; Title = t == null ? "Hibiki" : $"{t.Title} · {t.Artist}";
        int v = ++_mood; if (t != null) { BarTitle.Text = t.Title; BarTitle.ToolTip = t.Title; BarArtist.Content = t.Artist; BarArtist.IsEnabled = t.ArtistId != null; Images.SetSrc(Art, t.Thumb); Ui.Enter(Info, 8, 320); Ui.Pop(Art, .86); }
        Wave.Cancel(); LikeIcon(); FillQueue(); Progress();
        var m = await Images.MoodOf(t?.Thumb); if (v != _mood) return;
        double sec = Math.Clamp(Player.TransitionSeconds, .9, 6); Paint(m, sec);
    }

    void Paint(Images.Mood m, double sec)
    {
        if (!_store.Settings.CoverColors) { var v = Images.Default(); m = m with { Accent = v.Accent, Accent2 = v.Accent2, Blur = v.Blur }; }
        var c = m.Accent; var d = new Duration(TimeSpan.FromSeconds(Ui.Motion ? Math.Min(sec, 2) : .01)); BeginAnimation(TintProperty, new ColorAnimation(c, d)); BeginAnimation(Tint2Property, new ColorAnimation(m.Accent2, d));
        var i = new Image { Source = m.Blur, Stretch = Stretch.UniformToFill, Opacity = 0, RenderTransformOrigin = new(.5, .5), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; i.RenderTransform = new TransformGroup { Children = { _zoom, _turn } };
        int shade = Backdrop.Children.Count - 1; if (shade < 0) { Backdrop.Children.Add(new Border { Background = Ui.Frozen("#7207040F") }); shade = 0; }
        Backdrop.Children.Insert(shade, i); var a = Ui.Anim(1, sec * 1000, 0, new SineEase { EasingMode = EasingMode.EaseInOut });
        a.Completed += (_, _) => { int k = Backdrop.Children.IndexOf(i); for (int n = k - 1; n >= 0; n--) Backdrop.Children.RemoveAt(n); }; i.BeginAnimation(OpacityProperty, a);
    }

    readonly ScaleTransform _zoom = new(1.25, 1.25); readonly RotateTransform _turn = new(0); double _phase;
    public void ApplyMotion() { Ui.Motion = _store.Settings.Motion && SystemParameters.ClientAreaAnimation; Graph.Visibility = _store.Settings.Graph ? Visibility.Visible : Visibility.Collapsed; Spot.Visibility = Ui.Motion ? Visibility.Visible : Visibility.Collapsed; Ambient(); OnState(); }
    public async void Recolor() { var m = await Images.MoodOf(Player.Current?.Thumb); Paint(m, 1); }
    Point _spotAt, _spotTo; DateTime _moved;

    /// <summary>La boucle d'animation ne tourne que si elle sert : musique en cours, fenêtre visible et au premier plan.</summary>
    void Ambient()
    {
        bool visible = WindowState != WindowState.Minimized && IsVisible, on = visible && ((Player.WantPlay && Now?.IsOpen == true) || ((IsActive || _test) && Ui.Motion && (Player.WantPlay || (DateTime.Now - _moved).TotalSeconds < 3)));
        if (on != _frames) { _frames = on; if (on) { _last = default; CompositionTarget.Rendering += Frame; } else CompositionTarget.Rendering -= Frame; }
        if (Player.WantPlay && (visible || _mini != null)) _tick.Start(); else _tick.Stop();
    }

    void Frame(object? o, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime; if (now == _last) return; double dt = _last == default ? .016 : Math.Min(.1, (now - _last).TotalSeconds); 
        if (!Now.IsOpen && _last != default && dt < .03) return; // 30 images/s suffisent pour la dérive du fond
        _last = now; if (Ui.Motion) { _phase += dt; _turn.Angle = Math.Sin(_phase * .05) * 9; _zoom.ScaleX = _zoom.ScaleY = 1.32 + Math.Sin(_phase * .083) * .07; }
        if (Ui.Motion && !Now.IsOpen)
        {
            double k = 1 - Math.Exp(-dt * 7); _spotAt = new(_spotAt.X + (_spotTo.X - _spotAt.X) * k, _spotAt.Y + (_spotTo.Y - _spotAt.Y) * k); SpotAt.X = _spotAt.X - 450; SpotAt.Y = _spotAt.Y - 450;
            if (_store.Settings.Graph) Graph.Step(dt, Player.WantPlay ? _engine : null);
        }
        Now.Tick(dt); if (!Player.WantPlay && (DateTime.Now - _moved).TotalSeconds > 3) Ambient();
    }

    void OnState()
    {
        bool on = Player.WantPlay; string g = on ? Ico.Pause : Ico.Play; if ((string)_playBtn.Content != g) { _playBtn.Content = g; } _playBtn.ToolTip = on ? "Pause" : "Lecture"; System.Windows.Automation.AutomationProperties.SetName(_playBtn, on ? "Pause" : "Lecture");
        if (Player.Loading && Ui.Motion) { var a = new DoubleAnimation(1, .5, TimeSpan.FromMilliseconds(420)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromMilliseconds(250) }; _playBtn.BeginAnimation(OpacityProperty, a); } else _playBtn.BeginAnimation(OpacityProperty, null);
        void Lit(Button b, bool lit) { if (lit) b.SetResourceReference(ForegroundProperty, "Accent"); else b.ClearValue(ForegroundProperty); }
        Lit(_shuffle, _store.Settings.Shuffle); Lit(_repeat, _store.Settings.Repeat > 0); _repeat.Content = _store.Settings.Repeat == 2 ? Ico.RepeatOne : Ico.Repeat; _repeat.ToolTip = new[] { "Répéter", "Répéter : toute la file", "Répéter : ce titre" }[_store.Settings.Repeat]; bool nap = Player.SleepAt != null || Player.StopAfterTrack; Lit(_moon, nap); _moon.ToolTip = Player.StopAfterTrack ? "Arrêt à la fin du titre" : Player.SleepAt is { } z ? $"Arrêt à {z:HH:mm}" : "Minuterie"; Progress(); Ambient();
    }

    void Progress()
    {
        double p = Player.Position, d = Player.Duration; if (!Wave.IsMouseOver) PosText.Text = Player.Current == null ? "" : Track.Time(p); DurText.Text = Player.Current == null ? "" : Track.Time(d);
        var data = Player.Loading ? null : _engine.Current; if (!Wave.Dragging) Wave.Update(p, d, data?.Buffered ?? (Player.Loading ? 0 : 1), data?.Analysis?.Wave); _mini?.Progress(p, d);
    }

    public void ChangeVolume(double d) => _vol.Value += d;
    void Like() { if (Player.Current is { } t) { _store.ToggleLike(t); Ui.Pop(LikeBtn); } }
    void LikeIcon() { bool on = Player.Current is { } t && _store.IsLiked(t.Id); LikeBtn.Content = on ? Ico.HeartFill : Ico.Heart; LikeBtn.ToolTip = on ? "Ne plus aimer" : "Aimer"; if (on) LikeBtn.SetResourceReference(ForegroundProperty, "Accent"); else LikeBtn.ClearValue(ForegroundProperty); }
    public void ToggleFull() { if (Now.IsOpen) Now.Close(); else Now.Open(); Ambient(); }

    public void ToggleQueue()
    {
        if (Now.IsOpen) { Now.Close(); Ambient(); if (_queue != null) return; }
        if (_queue != null) { _queue = null; Side.Child = null; Side.Visibility = Visibility.Collapsed; SideCol.Width = new(0); _queueBtn.ClearValue(ForegroundProperty); return; }
        _queue = new PageView("queue", new(8, 2, 4, 8)); Side.Child = _queue; Side.Visibility = Visibility.Visible; SideCol.Width = new(340); _queueBtn.SetResourceReference(ForegroundProperty, "Accent"); FillQueue();
        if (Ui.Motion) { var t = new TranslateTransform(40, 0); Side.RenderTransform = t; t.BeginAnimation(TranslateTransform.XProperty, Ui.Anim(0, 340, 40)); Ui.Fade(Side, 1, 220, 0); }
    }

    void FillQueue()
    {
        if (_queue == null) return; double at = _queue.Scroll?.VerticalOffset ?? 0; var l = new List<object>();
        if (Player.Current is { } c) { l.Add(new Section("En lecture")); l.Add(new QueueItem(c, Player.Index, true, null, Player.Tag(c))); l.Add(new DjSwitch()); }
        if (Player.Index + 1 < Player.Queue.Count) { l.Add(new Section("À suivre")); for (int i = Player.Index + 1; i < Player.Queue.Count; i++) l.Add(new QueueItem(Player.Queue[i], i, false, Player.Fit(Player.Queue[i]), Player.Tag(Player.Queue[i]))); }
        if (l.Count == 0) l.Add(new Note("La file est vide", "Lance un titre pour la remplir.")); _queue.Set(l, false); _queue.Scroll?.ScrollToVerticalOffset(at);
    }

    // ---- messages et boîtes de dialogue ----

    DispatcherTimer? _toast; Action? _toastAct;
    public void Say(string text, string? button = null, Action? act = null, bool stay = false)
    {
        bool up = Toast.Opacity < .1; ToastText.Text = text; _toastAct = act; ToastBtn.Content = button; ToastBtn.Visibility = button != null ? Visibility.Visible : Visibility.Collapsed; Toast.IsHitTestVisible = button != null;
        if (up) { var t = new TranslateTransform(0, 22); Toast.RenderTransform = t; t.BeginAnimation(TranslateTransform.YProperty, Ui.Anim(0, 560, 22, Ui.Spring)); } Ui.Fade(Toast, 1, 180); _toast?.Stop(); if (stay) return;
        _toast = new() { Interval = TimeSpan.FromSeconds(button != null ? 6 : 3.2) }; _toast.Tick += (_, _) => { _toast.Stop(); Ui.Fade(Toast, 0, 260); Toast.IsHitTestVisible = false; }; _toast.Start();
    }

    void SleepMenu()
    {
        var m = new ContextMenu { PlacementTarget = _moon, Placement = System.Windows.Controls.Primitives.PlacementMode.Top }; void Add(string t, double v) => m.Items.Add(Menus.Item(t, Ico.Moon, () => { Player.SetSleep(v); Say(v == 0 ? "Minuterie annulée" : v < 0 ? "La musique s'arrêtera à la fin du titre" : $"La musique s'arrêtera à {DateTime.Now.AddMinutes(v):HH:mm}"); }));
        Add("Dans 15 minutes", 15); Add("Dans 30 minutes", 30); Add("Dans 45 minutes", 45); Add("Dans 1 heure", 60); Add("À la fin du titre", -1); if (Player.SleepAt != null || Player.StopAfterTrack) Add("Annuler la minuterie", 0); m.IsOpen = true;
    }

    public void OpenMini()
    {
        if (_mini != null) return; if (Now.IsOpen) ToggleFull(); _mini = new Mini(this, _test) { Icon = Icon }; _mini.Closed += (_, _) => { _mini = null; if (!_closing) { Show(); Activate(); Ambient(); } }; _mini.Show(); Hide(); Ambient();
    }
    bool _closing; protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { _closing = true; base.OnClosing(e); }

    // ---- playlists ----

    public void RemoveFrom(Playlist l, Track t, int i)
    {
        if (i < 0 || i >= l.Tracks.Count || l.Tracks[i].Id != t.Id) return; l.Tracks.RemoveAt(i); _store.Save(true); Say($"« {t.Title} » retiré", "Annuler", () => { l.Tracks.Insert(Math.Min(i, l.Tracks.Count), t); _store.Save(true); });
    }
    public void MoveIn(Playlist l, int from, int to) { if (from < 0 || from >= l.Tracks.Count) return; var t = l.Tracks[from]; l.Tracks.RemoveAt(from); l.Tracks.Insert(Math.Clamp(to, 0, l.Tracks.Count), t); _store.Save(true); }
    public void DeleteList(Playlist l)
    {
        int i = _store.M.Playlists.IndexOf(l); if (i < 0) return; bool synced = _store.M.Synced.Remove(l.Id); _store.M.Playlists.RemoveAt(i); if (_page?.Key == "pl:" + l.Id) { _page.Rebuild = null; GoLibrary(); } var rest = _back.Where(p => p.Key != "pl:" + l.Id).Reverse().ToList(); _back.Clear(); foreach (var p in rest) _back.Push(p); _store.Save(true);
        Say($"« {l.Name} » supprimée", "Annuler", () => { _store.M.Playlists.Insert(Math.Min(i, _store.M.Playlists.Count), l); if (synced) _store.M.Synced.Add(l.Id); _store.Save(true); });
    }
    public async void EditList(Playlist l)
    {
        string? cover = l.Cover; Border Box(TextBox t, double h) => new() { Height = h, CornerRadius = new(12), Background = Ui.Res<Brush>("Hover"), BorderBrush = Ui.Frozen("#30FFFFFF"), BorderThickness = new(1), Child = t };
        var name = new TextBox { Style = Ui.Res<Style>("Input"), Text = l.Name, MaxLength = 80, Padding = new(12, 0, 12, 0) }; var note = new TextBox { Style = Ui.Res<Style>("Input"), Text = l.Note, MaxLength = 200, Padding = new(12, 0, 12, 0) }; var s = new StackPanel { Margin = new(0, 16, 0, 0) }; var pic = new ContentControl { Width = 92, Height = 92, Focusable = false }; void Show() => pic.Content = Covers.Of(new Playlist { Tracks = l.Tracks, Cover = cover }, 92, 16, 300); Show();
        var side = new StackPanel { Margin = new(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; var pick = Ui.Pill("Choisir une image", () =>
        {
            var d = new Microsoft.Win32.OpenFileDialog { Filter = "Images|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.gif", Title = "Image de la playlist" }; if (d.ShowDialog(this) != true) return;
            try { var dir = System.IO.Path.Combine(Store.Dir, "couvertures"); System.IO.Directory.CreateDirectory(dir); var f = Guid.NewGuid().ToString("N") + System.IO.Path.GetExtension(d.FileName); System.IO.File.Copy(d.FileName, System.IO.Path.Combine(dir, f)); cover = f; Show(); } catch (Exception e) { Log.Write("Image de playlist", e); Say("Cette image n'a pas pu être copiée"); }
        }); pick.HorizontalAlignment = HorizontalAlignment.Left; var auto = Ui.Pill("Pochettes des titres", () => { cover = null; Show(); }); auto.Margin = new(0, 8, 0, 0); auto.HorizontalAlignment = HorizontalAlignment.Left; side.Children.Add(pick); side.Children.Add(auto); var row = new StackPanel { Orientation = Orientation.Horizontal }; row.Children.Add(pic); row.Children.Add(side); s.Children.Add(row);
        foreach (var (t, b) in new[] { ("Nom", name), ("Description", note) }) { var k = Ui.Text(t, 13, "Ink2"); k.Margin = new(0, 14, 0, 6); s.Children.Add(k); s.Children.Add(Box(b, 42)); System.Windows.Automation.AutomationProperties.SetName(b, t); }
        if (!await Dialog("Modifier la playlist", s, "Enregistrer", () => name.Text.Trim().Length > 0, name)) return; l.Name = name.Text.Trim(); l.Note = note.Text.Trim(); l.Cover = cover; _store.Save(true);
    }

    public FxBar Fx { get; }
    internal Button PlayButton => _playBtn;
    public ImportQueue Imports { get; }
    public bool Importing => Imports.Busy;
    public Task Import(string link) => ImportLinks(new[] { link });

    public async Task ImportLinks(IReadOnlyList<string> links)
    {
        if (Offline.Active) { Say("Il faut une connexion pour importer une playlist"); return; }
        var all = new List<Playlist>(); int bad = 0; string? why = null;
        for (int i = 0; i < links.Count; i++) { Say(links.Count == 1 ? "Lecture de la playlist…" : $"Lecture des playlists, {i + 1} sur {links.Count}…", stay: true); try { all.Add(await Importer.Read(links[i])); } catch (FormatException e) { bad++; why = e.Message; } catch (Exception e) { bad++; Log.Write("Import", e); why = "Cette playlist n'a pas pu être lue. Réessaie dans un moment."; } }
        if (all.Count == 0) { Say(links.Count == 1 ? why! : "Aucun de ces liens n'a pu être lu"); return; } await Take(all, bad == 0 ? "" : bad == 1 ? " Un lien n'a pas pu être lu." : $" {bad} liens n'ont pas pu être lus.", all.Any(l => l.Pending.Count == 100));
    }

    public async void PickImport()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Filter = "Playlists ou bibliothèque Hibiki|*.csv;*.json;*.zip;*.hibiki", Title = "Fichier à importer", Multiselect = true }; if (d.ShowDialog(this) == true) await ImportFiles(d.FileNames);
    }
    // ---- passer sa bibliothèque d'un appareil à l'autre ----

    public async void SaveLibrary()
    {
        var d = new Microsoft.Win32.SaveFileDialog { Filter = "Bibliothèque Hibiki|*.hibiki", FileName = $"Hibiki {DateTime.Now:yyyy-MM-dd}.hibiki", Title = "Enregistrer ma bibliothèque" }; if (d.ShowDialog(this) != true) return;
        try { using var m = new System.IO.MemoryStream(); Transfer.Export(_store, Taste, m); var tmp = d.FileName + ".tmp"; await System.IO.File.WriteAllBytesAsync(tmp, m.ToArray()); System.IO.File.Move(tmp, d.FileName, true); Say("Fichier enregistré. Envoie-le sur ton autre appareil, puis ouvre-le dans ses réglages."); }
        catch (Exception e) { Log.Write("Export de la bibliothèque", e); Say("Le fichier n'a pas pu être enregistré."); }
    }
    public async void PickLibrary() { var d = new Microsoft.Win32.OpenFileDialog { Filter = "Bibliothèque Hibiki|*.hibiki", Title = "Bibliothèque à reprendre" }; if (d.ShowDialog(this) == true) await TakeLibrary(d.FileName); }
    public async Task TakeLibrary(string file)
    {
        try
        {
            var (b, covers) = await Task.Run(() => { using var s = System.IO.File.OpenRead(file); var x = Transfer.Read(s, out var c); return (x, c); }); var sum = Transfer.Compare(b, _store); var body = new StackPanel(); var t = Ui.Text(Transfer.Tell(sum) + "\n\nRien de ce que tu as ici n'est effacé. Les musiques téléchargées ne sont pas dans le fichier.", 14, "Ink2"); t.TextWrapping = TextWrapping.Wrap; t.Margin = new(0, 8, 0, 14); body.Children.Add(t);
            CheckBox Box(string text, bool on, bool can) { var g = new Grid { Margin = new(0, 4, 0, 4), Visibility = can ? Visibility.Visible : Visibility.Collapsed }; var n = Ui.Text(text, 14); n.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(n); var c = new CheckBox { Style = Ui.Res<Style>("Switch"), IsChecked = on && can, HorizontalAlignment = HorizontalAlignment.Right }; System.Windows.Automation.AutomationProperties.SetName(c, text); g.Children.Add(c); body.Children.Add(g); return c; }
            var tastes = Box("Reprendre mes goûts", true, sum.Tastes); var sound = Box("Reprendre les réglages du son", false, sum.Sound); if (!await Dialog("Reprendre cette bibliothèque ?", body, "Reprendre", () => true)) return;
            Transfer.Merge(b, covers, _store, Taste, sound.IsChecked == true, tastes.IsChecked == true); Player.Apply(); Player.SetFx(); GoLibrary(); Say("Ta bibliothèque est à jour");
        }
        catch (FormatException e) { Say(e.Message); } catch (Exception e) { Log.Write("Import de la bibliothèque", e); Say("Ce fichier n'a pas pu être lu."); }
    }
    public async Task ImportFiles(IReadOnlyList<string> files)
    {
        if (files.FirstOrDefault(f => f.EndsWith(Transfer.Extension, StringComparison.OrdinalIgnoreCase)) is { } lib) { await TakeLibrary(lib); return; }
        var all = new List<Playlist>(); string? why = null; int bad = 0;
        foreach (var f in files) try { all.AddRange(await Task.Run(() => { using var s = System.IO.File.OpenRead(f); var l = ImportFile.Read(System.IO.Path.GetFileName(f), s, out int b); bad += b; return l; })); } catch (FormatException e) { bad++; why = e.Message; } catch (Exception e) { bad++; Log.Write("Import d'un fichier", e); why = "Ce fichier n'a pas pu être lu."; }
        if (all.Count == 0) { Say(why ?? "Ce fichier n'a pas pu être lu."); return; } await Take(all, bad == 0 ? "" : bad == 1 ? " Attention, un fichier abîmé a été laissé de côté." : $" Attention, {bad} fichiers abîmés ont été laissés de côté.");
    }
    async Task Take(List<Playlist> all, string more, bool cut = false)
    {
        _store.M.Playlists.InsertRange(0, all); _store.Save(true); if (all.Count == 1) GoList(all[0]); else GoLibrary(); int n = all.Sum(l => l.Pending.Count); var what = all.Count == 1 ? $"« {all[0].Name} »" : $"{all.Count} playlists";
        if (n == 0) { Say($"{what} : {all.Sum(l => l.Tracks.Count)} titres importés.{more}"); return; } var then = Offline.Active ? "La recherche se lancera avec « Reprendre », une fois connecté." : Importing ? "Ils passeront à la suite de l'import en cours." : "Tu peux continuer à écouter pendant ce temps.";
        if (cut) Say($"{what} : Spotify ne montre que les 100 premiers titres. Un fichier permet de tout importer.{more}", "Voir", GoImport); else Say($"{what} : {n} titre{(n > 1 ? "s" : "")} à chercher.{more} {then}");
        if (!Offline.Active) await Imports.Add(all);
    }

    public Task Resume(Playlist l) { if (Offline.Active) { Say("Il faut une connexion pour importer une playlist"); return Task.CompletedTask; } return Imports.Run(l); }
    public event Action? ImportStep;
    public async Task ShowMissing(Playlist l) { if (await Confirm("Titres introuvables", string.Join("\n", l.Missing.Take(18)) + (l.Missing.Count > 18 ? $"\net {l.Missing.Count - 18} autres" : ""), "Ne plus afficher")) { l.Missing.Clear(); _store.Save(true); } }

    Task<bool> Dialog(string title, UIElement body, string ok, Func<bool> can, UIElement? focus = null)
    {
        var tcs = new TaskCompletionSource<bool>(); var s = new StackPanel { Width = 360 }; var h = Ui.Text(title, 20, "Ink", FontWeights.SemiBold); h.TextWrapping = TextWrapping.Wrap; s.Children.Add(h); s.Children.Add(body);
        void Done(bool r) { if (r && !can()) return; Modal.PreviewKeyDown -= K; Ui.Fade(Modal, 0, 140); Modal.IsHitTestVisible = false; var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) }; t.Tick += (_, _) => { t.Stop(); if (!Modal.IsHitTestVisible) Modal.Visibility = Visibility.Collapsed; }; t.Start(); tcs.TrySetResult(r); }
        void K(object o, KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Done(false); } else if (e.Key == Key.Enter && e.OriginalSource is not Button) { e.Handled = true; Done(true); } }
        var b = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 22, 0, 0) }; var no = Ui.Pill("Annuler", () => Done(false)); no.Margin = new(0, 0, 10, 0); var yes = Ui.Pill(ok, () => Done(true), true); b.Children.Add(no); b.Children.Add(yes); s.Children.Add(b);
        var box = new Border { Background = Ui.Res<Brush>("Solid"), BorderBrush = Ui.Frozen("#2CFFFFFF"), BorderThickness = new(1), CornerRadius = new(22), Padding = new(26), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = s };
        Modal.Children.Clear(); Modal.Children.Add(box); Modal.Visibility = Visibility.Visible; Modal.IsHitTestVisible = true; Modal.PreviewKeyDown += K; KeyboardNavigation.SetTabNavigation(Modal, KeyboardNavigationMode.Cycle); Ui.Fade(Modal, 1, 160, 0); Ui.Enter(box, 12, 280); Dispatcher.BeginInvoke(() => (focus ?? no).Focus(), DispatcherPriority.Input); return tcs.Task;
    }

    public async Task<string?> Ask(string title, string label, string value, string ok = "Enregistrer")
    {
        var t = new TextBox { Style = Ui.Res<Style>("Input"), Text = value, MaxLength = 300, Padding = new(12, 0, 12, 0) }; var l = Ui.Text(label, 13, "Ink2"); l.Margin = new(0, 16, 0, 6); var s = new StackPanel(); s.Children.Add(l); s.Children.Add(new Border { Height = 42, CornerRadius = new(12), Background = Ui.Res<Brush>("Hover"), BorderBrush = Ui.Frozen("#30FFFFFF"), BorderThickness = new(1), Child = t }); t.SelectAll(); System.Windows.Automation.AutomationProperties.SetName(t, label);
        return await Dialog(title, s, ok, () => t.Text.Trim().Length > 0, t) ? t.Text.Trim() : null;
    }
    public Task<bool> Confirm(string title, string text, string ok) { var t = Ui.Text(text, 14, "Ink2"); t.TextWrapping = TextWrapping.Wrap; t.Margin = new(0, 8, 0, 0); return Dialog(title, t, ok, () => true); }

    async Task NewList() { if (await Ask("Nouvelle playlist", "Nom de la playlist", "") is { } n) { var l = new Playlist { Name = n }; _store.M.Playlists.Insert(0, l); _store.Save(true); GoList(l); } }
    public void AddTo(Playlist l, IEnumerable<Track> tracks)
    {
        var add = tracks.Where(t => l.Tracks.All(x => x.Id != t.Id)).ToList(); if (add.Count == 0) { Say($"Déjà dans « {l.Name} »"); return; }
        l.Tracks.AddRange(add.Select(t => t.Mine())); _store.Save(true); Say($"Ajouté à « {l.Name} »");
    }

    void Keys(object o, KeyEventArgs e)
    {
        if (Modal.Visibility == Visibility.Visible && Modal.IsHitTestVisible) return;
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control, none = Keyboard.Modifiers == ModifierKeys.None, typing = Keyboard.FocusedElement is TextBox; e.Handled = true;
        if (ctrl && e.Key == Key.F) { if (Now.IsOpen) ToggleFull(); SearchText.Focus(); SearchText.SelectAll(); }
        else if (ctrl && e.Key == Key.L) Like(); else if (ctrl && e.Key == Key.Right && !typing) Player.Next(); else if (ctrl && e.Key == Key.Left && !typing) Player.Previous();
        else if (typing) e.Handled = false; else if (none && e.Key == Key.Escape && Now.IsOpen) ToggleFull(); else if (none && e.Key == Key.Space && Keyboard.FocusedElement is not System.Windows.Controls.Primitives.ButtonBase) Player.Toggle();
        else if (none && e.Key == Key.Right && Keyboard.FocusedElement is not Slider) Player.Seek(Player.Position + 5); else if (none && e.Key == Key.Left && Keyboard.FocusedElement is not Slider) Player.Seek(Math.Max(0, Player.Position - 5)); else e.Handled = false;
    }
}
