using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Hibiki.Core;

namespace Hibiki.UI;

/// <summary>L'écran : pages, mini-lecteur, onglets, lecture en grand et panneaux.</summary>
public sealed class Shell : Panel
{
    public static Shell It { get; private set; } = null!;
    static Player P => Hub.Player; static Store St => Hub.Store; static Offline Off => Hub.Offline;
    readonly Backdrop _back = new(); readonly Panel _host = new(); readonly StackPanel _bottom = new(); readonly Grid _tabs = new() { ColumnDefinitions = new("*,*,*,*"), Height = 58 }; readonly Border _pill = new() { IsVisible = false }; readonly TextBlock _pillText = Ui.Text("", 13, Ui.OnAccent, FontWeight.SemiBold);
    public MiniPlayer Mini { get; } public FullPlayer Full { get; } public Sheets Sheet { get; } = new(); readonly Border _toast; readonly TextBlock _toastText = Ui.Text("", 14.5, wrap: true); readonly Press _toastBtn; Action? _toastAct; readonly DispatcherTimer _toastOff = new() { Interval = TimeSpan.FromSeconds(3.6) };
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(200) }; readonly Stack<Page> _pages = new(); Page? _page; public Page? Current => _page; public Thickness Safe { get; private set; }
    static readonly (string name, string key, string g, string f)[] Tabs = { ("Accueil", "home", Ico.Home, Ico.HomeFill), ("Recherche", "search", Ico.Search, Ico.SearchFill), ("Pour toi", "foryou", Ico.Star, Ico.StarFill), ("Bibliothèque", "library", Ico.Library, Ico.LibraryFill) };

    public Shell()
    {
        // Curseurs et interrupteurs suivent la couleur de la pochette, comme le reste.
        foreach (var k in new[] { "SliderTrackValueFill", "SliderThumbBackground", "ToggleSwitchFillOn" }) foreach (var x in new[] { "", "PointerOver", "Pressed" }) Resources[k + x] = Ui.Accent; foreach (var x in new[] { "", "PointerOver", "Pressed" }) Resources["ToggleSwitchKnobFillOn" + x] = Ui.OnAccent;
        It = this; Background = Ui.Dark; ClipToBounds = true; Mini = new MiniPlayer(); Full = new FullPlayer { IsVisible = false }; Children.Add(_back); Children.Add(_host);
        for (int i = 0; i < Tabs.Length; i++) { var (n, k, g, _) = Tabs[i]; var s = Ui.Stack(3, new Glyph(g, 24) { HorizontalAlignment = HorizontalAlignment.Center }, new TextBlock { Text = n, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center }); s.VerticalAlignment = VerticalAlignment.Center; var b = new Press(s, () => Tab(k), .9) { Tag = k }; Avalonia.Automation.AutomationProperties.SetName(b, n); _tabs.Children.Add(b.At(i)); }
        _bottom.VerticalAlignment = VerticalAlignment.Bottom; _bottom.Children.Add(Mini); _bottom.Children.Add(new Border { Child = _tabs, Background = Ui.B("#F507040F"), BorderBrush = Ui.B("#14FFFFFF"), BorderThickness = new(0, 1, 0, 0) }); Children.Add(_bottom);
        _pill.Child = new Press(_pillText, () => { if (Hub.S.OfflineMode) Off.SetMode(false); else { Say("Nouvel essai de connexion…"); _ = Off.Probe(); } }) { Background = Ui.Accent, CornerRadius = new(14), Padding = new(14, 6) }; _pill.HorizontalAlignment = HorizontalAlignment.Center; _pill.VerticalAlignment = VerticalAlignment.Top; Children.Add(_pill); Children.Add(_maj); Children.Add(Full); Children.Add(Sheet);
        _toastBtn = new Press(Ui.Text("Annuler", 14.5, Ui.Accent, FontWeight.Bold), () => { var a = _toastAct; HideToast(); a?.Invoke(); }) { Padding = new(14, 8) }; _toast = new Border { Child = Ui.Cols("*,Auto", _toastText, _toastBtn), Background = Ui.Solid, BorderBrush = Ui.Line, BorderThickness = new(1), CornerRadius = new(18), Padding = new(18, 12, 10, 12), VerticalAlignment = VerticalAlignment.Bottom, IsVisible = false, MaxWidth = 520 }; Children.Add(_toast); _toastOff.Tick += (_, _) => HideToast(); _tick.Tick += (_, _) => Progress();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e); It = this; var top = TopLevel.GetTopLevel(this)!;
        _top = top; if (top.InsetsManager is { } im) { im.DisplayEdgeToEdgePreference = true; im.SafeAreaChanged += Insets; Insets(im, null!); } else Inset(new(0, 6, 0, 0)); top.BackRequested += BackKey; if (top.InputPane is { } ip) ip.StateChanged += Keyboard;
        P.TrackChanged += OnTrack; P.StateChanged += OnState; P.FxChanged += Full.State; P.QueueChanged += Full.FillQueue; P.Notice += Notice; St.Changed += Stale; St.Changed += Rebuild; Off.Notice += Notice; Off.ModeChanged += Mode; Off.Changed += OffChanged; Hub.Taste.MixChanged += MixChanged; Device.VisibleChanged += Shown; Hub.UpdateReady += Offer; Hub.Imports.Notice += Notice; St.SaveFailed += Unsaved;
        Mode(); OnTrack(); OnState(); _tick.Start(); Offer();
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e); _tick.Stop(); _search?.Cancel(); P.TrackChanged -= OnTrack; P.StateChanged -= OnState; P.FxChanged -= Full.State; P.QueueChanged -= Full.FillQueue; P.Notice -= Notice; St.Changed -= Stale; St.Changed -= Rebuild; Off.Notice -= Notice; Off.ModeChanged -= Mode; Off.Changed -= OffChanged; Hub.Taste.MixChanged -= MixChanged; Device.VisibleChanged -= Shown; Hub.UpdateReady -= Offer; Hub.Imports.Notice -= Notice; St.SaveFailed -= Unsaved;
        if (_top is { } t) { if (t.InsetsManager is { } im) im.SafeAreaChanged -= Insets; t.BackRequested -= BackKey; if (t.InputPane is { } ip) ip.StateChanged -= Keyboard; _top = null; }
    }
    // Au tout début, Android donne des marges en pixels : on les relit une fois la taille connue.
    protected override void OnSizeChanged(SizeChangedEventArgs e) { base.OnSizeChanged(e); if (TopLevel.GetTopLevel(this)?.InsetsManager is { } im) Inset(im.SafeAreaPadding); }
    void Insets(object? s, EventArgs e) { if (s is Avalonia.Controls.Platform.IInsetsManager m) Inset(m.SafeAreaPadding); }
    void Inset(Thickness t) { Safe = t; Mini.Margin = new(10 + t.Left, 0, 10 + t.Right, 6); _tabs.Margin = new(6 + t.Left, 0, 6 + t.Right, t.Bottom); _pill.Margin = new(0, t.Top + 4, 0, 0); _maj.Margin = new(12 + t.Left, t.Top + 8, 12 + t.Right, 0); Full.Inset(t); Sheet.Inset(t); foreach (var p in _pages.Append(_page)) if (p != null) Pad(p); }
    void Pad(Page p) { bool mini = P.Current != null; p.Pad(new(0, Safe.Top + 8 + (Off.Active ? 30 : 0), 0, Safe.Bottom + 58 + (mini ? 72 : 0) + 18)); p.Margin = new(Safe.Left, 0, Safe.Right, 0); _toast.Margin = new(14, 0, 14, Safe.Bottom + 58 + (mini ? 76 : 8)); }
    void Keyboard(object? s, Avalonia.Controls.Platform.InputPaneStateEventArgs e) { bool up = e.NewState == Avalonia.Controls.Platform.InputPaneState.Open; _bottom.IsVisible = !up; Sheet.Keyboard(up ? e.EndRect.Height : 0); }
    void Shown() { if (Device.Visible) { _tick.Start(); OnTrack(); OnState(); Progress(); } else _tick.Stop(); }

    // ---- état ----

    int _mood;
    async void OnTrack()
    {
        var t = P.Current; Mini.Show(t); Full.Show(t); if (_page != null) Pad(_page); if (!Device.Visible) return; int v = ++_mood; var (a, b) = Hub.S.CoverColors ? await Images.Mood(t?.Thumb) : Images.Plain; if (v != _mood) return;
        _back.To(a, b); Full.Back.To(a, b); var (a0, b0) = (Ui.Accent.Color, Ui.AccentGrad.GradientStops[1].Color); Ui.Tween(this, 700, k => { var c = Backdrop.Mix(a0, a, k); Ui.Accent.Color = Ui.AccentSoft.Color = c; Ui.AccentGrad.GradientStops[0].Color = c; Ui.AccentGrad.GradientStops[1].Color = Backdrop.Mix(b0, b, k); });
    }
    public void Recolor() => OnTrack();
    void OnState() { Mini.State(); Full.State(); Progress(); }
    void Progress() { if (!Device.Visible) return; double p = P.Position, d = P.Duration; Mini.Progress(p, d); if (Full.IsVisible) Full.Progress(p, d); }
    TopLevel? _top; void Unsaved() => Avalonia.Threading.Dispatcher.UIThread.Post(() => Say("Hibiki n'arrive pas à enregistrer ta bibliothèque. Vérifie la place libre."));
    void Notice(string m) => Say(m);
    void Rebuild() { Full.Show(P.Current); if (_page?.Rebuild is { } r) _page.Set(r(), false); }
    void MixChanged() { if (_page is { Key: "foryou", Rebuild: { } r } p) p.Set(r(), false); }
    int _ready = -1; void OffChanged() { int n = Off.Working ? Off.Batch.done : -1; if (n != _ready) { _ready = n; if (_page is { Key: "offline", Rebuild: { } r } p) p.Set(r(), false); } }
    void Mode()
    {
        _pill.IsVisible = Off.Active; _pillText.Text = Off.Connected ? "Mode hors ligne  •  Désactiver" : "Pas de connexion";
        if (_page == null || _page.Key is "home" or "foryou") { var k = _page?.Key; _page = null; _host.Children.Clear(); _home = null; if (k == "foryou") GoForYou(); else GoHome(); } else { Pad(_page); if (_page.Rebuild is { } r) _page.Set(r(), false); }
    }

    public void Say(string m, string? btn = null, Action? act = null, bool stay = false)
    {
        _toastText.Text = m; _toastAct = act; _toastBtn.IsVisible = act != null; if (btn != null) ((TextBlock)_toastBtn.Child!).Text = btn; _toastOff.Stop(); if (!stay) { _toastOff.Interval = TimeSpan.FromSeconds(act != null ? 6 : 3.6); _toastOff.Start(); } if (!_toast.IsVisible) { _toast.IsVisible = true; Ui.Enter(_toast, 24, 260); }
    }
    public void HideToast() { if (!_toast.IsVisible) return; _toastOff.Stop(); _toastAct = null; Ui.Tween(_toast, 160, k => _toast.Opacity = 1 - k, () => { if (!_toastOff.IsEnabled) _toast.IsVisible = false; _toast.Opacity = 1; }); }

    // ---- mise à jour ----

    readonly Border _maj = new() { Background = Ui.Solid, BorderBrush = Ui.Line, BorderThickness = new(1), CornerRadius = new(20), Padding = new(18, 14), VerticalAlignment = VerticalAlignment.Top, MaxWidth = 520, IsVisible = false, BoxShadow = BoxShadows.Parse("0 12 40 0 #90000000") };
    void Offer()
    {
        if (Hub.Update is not { } u || _maj.IsVisible) return; void Hide() { Hub.DropUpdate(); _maj.IsVisible = false; }
        var notes = new ScrollViewer { MaxHeight = 170, Content = Ui.Text(u.r.Notes, 14, Ui.Ink2, wrap: true) }; Press go = null!;
        go = Ui.Pill(u.file != null ? "Installer" : "Voir", async () =>
        {
            if (u.file == null) { Hide(); if (Uri.TryCreate(u.r.Page, UriKind.Absolute, out var page) && page.Scheme == "https") _ = TopLevel.GetTopLevel(this)!.Launcher.LaunchUriAsync(page); return; }
            go.IsEnabled = false; try { if (!await Task.Run(() => Updater.Valid(u.file, u.r))) throw new InvalidOperationException("Le fichier a changé"); Hub.Flush(); await Device.It.Install(u.file); } catch (OperationCanceledException) { } catch (Exception e) { Log.Write("Installation de la mise à jour", e); Hide(); Say("La mise à jour n'a pas pu s'installer. Hibiki reste comme avant."); } go.IsEnabled = true;
        }, true); Avalonia.Automation.AutomationProperties.SetName(go, "Installer la mise à jour");
        _maj.Child = Ui.Stack(10, Ui.Text($"Hibiki {u.r.Version} est {(u.file != null ? "prêt" : "disponible")}", 17, null, FontWeight.Bold), notes, Ui.Cols("Auto,Auto", go, Ui.Pill("Plus tard", Hide).M(10))); _maj.IsVisible = true; Ui.Enter(_maj, -20, 300);
    }

    // ---- navigation ----

    void Tab(string k)
    {
        Device.It.Tick(); if (_page?.Key == k) { _page.ToTop(); if (k == "search") _box?.Focus(); return; } _pages.Clear(); if (k != "home") { _page = null; if (_homePage != null) _pages.Push(_homePage); } else _page = null;
        switch (k) { case "home": GoHome(); break; case "search": GoSearch(); break; case "foryou": GoForYou(); break; default: GoLibrary(); break; }
    }
    Page? _homePage;
    Page Push(string key, Control? header = null) { if (Full.IsOpen) Full.Close(); if (_page != null && _page.Key != key) _pages.Push(_page); var p = new Page(key, header); Swap(p); if (key == "home") _homePage = p; return p; }
    void Swap(Page p)
    {
        if (p.Key != "search") { _type.Stop(); _search?.Cancel(); } _page = p; Pad(p); _host.Children.Clear(); _host.Children.Add(p);
        var root = _pages.Append(p).LastOrDefault(x => Tabs.Any(t => t.key == x.Key && x.Key != "home"))?.Key ?? "home";
        foreach (Press b in _tabs.Children) { bool on = (string)b.Tag! == root; var t = Tabs.First(x => x.key == (string)b.Tag!); var s = (StackPanel)b.Child!; var g = (Glyph)s.Children[0]; g.Data = on ? t.f : t.g; g.Fill = on ? Ui.Ink : Ui.Ink3; ((TextBlock)s.Children[1]).Foreground = g.Fill; }
    }
    void Go(string key, Func<List<object>> build) { var p = Push(key); p.Rebuild = build; p.Set(build()); }
    public bool Back()
    {
        if (Sheet.IsOpen) { Sheet.Close(); return true; } if (Full.IsOpen) { Full.Close(); return true; } if (_pages.Count == 0) return false; var p = _pages.Pop(); Swap(p); if (p.Rebuild != null) p.Set(p.Rebuild(), false); else if (p.Key == "search" && _searching is { } q) _ = Search(q, false); Ui.Enter(p, 0, 200); return true;
    }
    void BackKey(object? s, RoutedEventArgs e) { if (Back()) e.Handled = true; }
    List<object> Top(string title) => new() { BackBar(title) };
    Any BackBar(string title) => new(() => { var t = Ui.Text(title, 18, null, FontWeight.SemiBold); return Ui.Cols("Auto,*", Ui.Icon(Ico.Left, "Retour", () => Back()), t.M(4)).M(6, 0, 18, 4); });
    static List<object> Rows(List<Track> l, bool num = false) => l.Select((t, i) => (object)new Row(t, l, i, null, num)).ToList();
    static string Count(List<Track> l) { int m = l.Sum(t => t.Seconds) / 60; return $"{l.Count} titre{(l.Count > 1 ? "s" : "")}" + (m > 0 ? "  •  " + (m >= 60 ? $"{m / 60} h {m % 60:00} min" : $"{m} min") : ""); }
    static Card ToCard(Track t) => new() { Kind = CardKind.Song, Id = t.Id, Title = t.Title, Subtitle = t.Artist, Thumb = t.Thumb, Track = t };
    static Card ToCard(Playlist l) => new() { Kind = CardKind.Local, Id = "pl:" + l.Id, Title = l.Name, Subtitle = $"{l.Tracks.Count} titre{(l.Tracks.Count > 1 ? "s" : "")}", Own = l };
    static Note Failed(Exception e, Action retry) => e is YtMusic.BusyException ? new("YouTube demande une pause", "Trop de demandes d'affilée. Réessaie dans quelques minutes ; ta bibliothèque et tes téléchargements restent disponibles.", "Réessayer", retry) : new("Impossible de charger cette page", "Vérifie ta connexion internet puis réessaie.", "Réessayer", retry);
    Note OffNote() => new("Tu es hors ligne", "Tes titres téléchargés restent disponibles.", "Voir les téléchargements", GoOffline);

    // ---- accueil ----

    List<Shelf>? _home, _charts; DateTime _homeAt; Task? _homeJob, _chartJob;
    Task HomeNow() { async Task Get() { _home = await YtMusic.Home(); _homeAt = DateTime.Now; } return _homeJob is { IsCompleted: false } ? _homeJob : _homeJob = Get(); }
    Task ChartsNow() { async Task Get() => _charts = await YtMusic.Charts(); return _chartJob is { IsCompleted: false } ? _chartJob : _chartJob = Get(); }

    public async void GoHome()
    {
        var p = Push("home"); var personal = new List<Shelf>(); string hi = DateTime.Now.Hour is >= 5 and < 18 ? "Bonjour" : "Bonsoir";
        List<object> Make(bool shelves)
        {
            var l = new List<object> { new Big(hi, (Ico.Settings, "Réglages", GoSettings)) }; var recent = St.M.History.Where(P.Usable).Take(6).ToList(); if (recent.Count > 1) l.Add(new Any(() => Quick(recent)));
            if (Off.Active) { var mine = OfflineCards(); var songs = ReadyTracks(); if (mine.Count > 0) { l.Add(new Head("Disponible hors ligne")); l.Add(new Any(() => Blocs.Grid2(mine))); } if (songs.Count > 0) { l.Add(new Head("Titres téléchargés")); l.AddRange(Rows(songs)); } else l.Add(new Note("Rien à écouter hors ligne", "Une fois connecté, utilise la flèche de téléchargement d'un album ou d'une playlist pour l'emporter.")); return l; }
            if (!shelves) { l.Add(new Bones(false)); return l; } l.AddRange(personal); if (_home != null) l.AddRange(_home); if (_charts != null) l.AddRange(_charts); return l;
        }
        if (Off.Active) { p.Rebuild = () => Make(true); p.Set(Make(true)); return; }
        bool fresh = _home != null && DateTime.Now - _homeAt < TimeSpan.FromMinutes(30); p.Set(Make(fresh));
        try
        {
            async Task<Shelf?> You() { try { await Hub.Taste.Refresh(); Hub.Taste.Seen(Choice.Mix); return Hub.Taste.M.Mix.Count < 5 ? null : new Shelf { Title = "Pour toi", Cards = Hub.Taste.M.Mix.Take(20).Select(ToCard).ToList() }; } catch (Exception e) { Log.Write("Pour toi", e); return null; } }
            async Task<Shelf?> Like(Task first) { if (St.M.History.Take(60).MaxBy(t => St.M.Plays.GetValueOrDefault(t.Id)) is not { } s) return null; try { await first; var r = (await Hub.Taste.Around(s)).Where(t => !Hub.Taste.Resting(Hub.Taste.Key(t))).Take(20).Select(ToCard).ToList(); return new Shelf { Title = "Parce que tu écoutes " + s.Title, Cards = r }; } catch (Exception e) { Log.Write("Recommandations", e); return null; } }
            var you = You(); var like = Like(you); if (!fresh) { var h = HomeNow(); var c = ChartsNow(); await h; try { await c; } catch (Exception e) { Log.Write("Classements", e); } p.Set(Make(true)); }
            foreach (var s in new[] { await you, await like }) if (s is { Cards.Count: > 0 }) personal.Add(s); if (personal.Count > 0) p.Set(Make(true), false);
        }
        catch (Exception e) { Log.Write("Accueil", e); var l = Make(true); l.Add(Failed(e, () => { _page = null; GoHome(); })); p.Set(l); }
    }
    static Control Quick(List<Track> l)
    {
        var g = new Avalonia.Controls.Primitives.UniformGrid { Columns = 2, Margin = new(13, 2, 13, 0) }; foreach (var t in l) { var x = Ui.Text(t.Title, 13.5, null, FontWeight.SemiBold, true); x.MaxLines = 2; x.TextTrimming = TextTrimming.CharacterEllipsis; g.Children.Add(new Press(Ui.Cols("Auto,*", new Cover(t.Thumb, 54, 0), x.M(10, 0, 8, 0)), () => P.Play(new[] { t.Mine() }, 0)) { Background = Ui.Soft, CornerRadius = new(12), ClipToBounds = true, Margin = new(5), Height = 54, Hold = () => Sheets.Track(t) }); } return g;
    }

    // ---- recherche ----

    TextBox? _box; CancellationTokenSource? _search; string? _searching; readonly DispatcherTimer _type = new() { Interval = TimeSpan.FromMilliseconds(420) }; bool _typeSet;
    static readonly Moods AllMoods = new(new() { ("Détente", "chill", "#4F46E5", "#22D3EE"), ("Concentration", "concentration", "#0F766E", "#65A30D"), ("Sport", "workout sport", "#E11D48", "#F97316"), ("Fête", "fête hits", "#C026D3", "#F43F5E"), ("Gaming", "gaming music", "#7C3AED", "#2563EB"), ("Anime", "anime openings", "#DB2777", "#A78BFA"), ("Rap français", "rap français", "#B45309", "#DC2626"), ("Pop", "pop hits", "#D946EF", "#6366F1"), ("Rock", "rock classics", "#991B1B", "#F59E0B"), ("Électro", "electro house", "#0891B2", "#7C3AED"), ("Lo-fi", "lofi beats", "#6D5BD0", "#F0ABFC"), ("Sommeil", "sommeil musique douce", "#1E3A8A", "#6366F1") });

    /// <summary>Champ de texte à l'allure de l'appli.</summary>
    public static TextBox Input(string hint, string text = "", int max = 200)
    {
        var b = new TextBox { Text = text, PlaceholderText = hint, MaxLength = max, FontSize = 16, MinHeight = 48, Padding = new(16, 13), CornerRadius = new(16), BorderThickness = new(1), Background = Ui.Soft, VerticalContentAlignment = VerticalAlignment.Center }; foreach (var k in new[] { "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" }) b.Resources[k] = Ui.B("#22FFFFFF"); b.Resources["TextControlBorderBrush"] = b.Resources["TextControlBorderBrushPointerOver"] = Ui.Line; b.Resources["TextControlBorderBrushFocused"] = Ui.Accent; return b;
    }
    LibrarySearch? _mine;
    List<object> Mine(string q, HashSet<string> ids)
    {
        _mine ??= new(St, () => Off.Wanted()); var o = new List<object>(); var r = _mine.Find(q, 12); var t = r.Tracks.Where(P.Usable).Take(4).ToList(); foreach (var x in t) ids.Add(x.Id);
        var cards = r.Lists.Select(ToCard).Concat(r.Saved).Concat(r.Artists.Where(a => a.Id != null).Select(a => new Card { Kind = CardKind.Artist, Id = a.Id!, Title = a.Name, Subtitle = "Artiste", Thumb = a.Thumb })).DistinctBy(c => c.Id).Take(8).ToList();
        if (t.Count == 0) { if (cards.Count > 0) o.Add(new Shelf { Title = "Dans ta bibliothèque", Cards = cards }); return o; } o.Add(new Head("Dans ta bibliothèque")); o.AddRange(t.Select(x => (object)new Row(x, new() { x }, 0))); if (cards.Count > 0) o.Add(new Shelf { Title = "Tes playlists, albums et artistes", Cards = cards }); return o;
    }
    /// <summary>À chaque lettre : la bibliothèque répond tout de suite, YouTube suit quand la frappe se calme.</summary>
    void Instant(string q)
    {
        if (_page is not { Key: "search" } p || q.Length < 2 || Off.Active || Importer.Spotify(q) != null) return; var l = Mine(q, new()); if (l.Count == 0) return; _search?.Cancel(); _searching = null; l.Add(new Bones(true)); p.Set(l, false);
    }
    void Stale() => _mine?.Dirty();
    public void GoSearch(string q = "")
    {
        Stale();
        if (!_typeSet) { _typeSet = true; _type.Tick += (_, _) => { _type.Stop(); if (_page?.Key == "search") _ = Search(_box!.Text?.Trim() ?? "", false); }; }
        _box = Input("Titres, artistes, albums, ou un lien", q); _box.Margin = new(18, 6, 18, 10); var box = _box; box.TextChanged += (_, _) => { _type.Stop(); _type.Start(); Instant(box.Text?.Trim() ?? ""); }; box.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Return) { e.Handled = true; HideKeyboard(); _type.Stop(); _ = Search(box.Text?.Trim() ?? "", true); } };
        Push("search", Ui.Stack(0, Blocs.Make(new Big("Recherche")), box)); if (q.Length > 0) _ = Search(q, true); else _page!.Set(Idle());
    }
    void HideKeyboard() => TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
    List<object> Idle() { var l = new List<object>(); if (St.M.Searches.Count > 0) { l.Add(new Head("Recherches récentes", "Effacer", () => { St.M.Searches.Clear(); St.Save(); _page?.Set(Idle(), false); })); l.Add(new Chips(St.M.Searches.ToList(), Query)); } l.Add(new Head("Ambiances")); l.Add(AllMoods); return l; }
    public void Query(string q) { if (_page?.Key != "search") { GoSearch(q); return; } HideKeyboard(); _box!.Text = q; _type.Stop(); _ = Search(q, true); }

    async Task Search(string q, bool commit)
    {
        if (_page is not { Key: "search" } p) return; if (commit && q == _searching && _search is { IsCancellationRequested: false } && q.Length > 0) { St.Searched(q); return; }
        _searching = null; _search?.Cancel(); var cts = _search = new(); var ct = cts.Token; if (q.Length == 0) { p.Set(Idle(), false); return; }
        if (Importer.Spotify(q) != null) { _box!.Text = ""; _type.Stop(); await Import(q); return; }
        if (Off.Active) { _mine ??= new(St, () => Off.Wanted()); var mine = _mine.Find(q, 1000).Tracks.Where(P.Usable).Take(100).ToList(); var o = new List<object> { new Head("Dans tes titres hors ligne") }; if (mine.Count == 0) o.Add(new Note("Aucun résultat hors ligne", "Seuls tes titres téléchargés sont disponibles sans connexion.")); o.AddRange(Rows(mine)); p.Set(o, false); return; }
        var (vid, list) = YtMusic.ParseLink(q); if (list != null && !list.StartsWith("RD")) { _box!.Text = ""; _type.Stop(); OpenCard(new Card { Kind = CardKind.Playlist, Id = "VL" + list, Title = "Playlist" }); return; }
        if (vid != null) { _box!.Text = ""; _type.Stop(); int asked = ++P.Asked; try { var r = await YtMusic.Radio(vid); if (asked != P.Asked) return; if (r.FirstOrDefault(t => t.Id == vid) is { } t) P.Play(new[] { t }, 0); else Say("Cette vidéo n'est pas lisible"); } catch (Exception e) { Log.Write("Lien", e); Say("Ce lien n'a pas pu être ouvert"); } return; }
        _searching = q; if (commit) St.Searched(q); var known = new HashSet<string>(); var own = Mine(q, known); p.Set(new(own) { new Bones(true) }, false);
        try
        {
            async Task<T?> Try<T>(Task<T> t) { try { return await t; } catch (HttpRequestException e) { Log.Write("Recherche", e); return default; } }
            var sug = YtMusic.Suggest(q, ct); var songs = YtMusic.Search(q, YtMusic.Songs, ct); var top = YtMusic.Search(q, null, ct); _ = Task.WhenAll(sug, songs, top).ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
            var tracks = (await songs).tracks; ct.ThrowIfCancellationRequested(); if (tracks.Count > 0) Hub.Cache.Hint(tracks[0]); var best = (await Try(top)).cards?.FirstOrDefault(); var s = await Try(sug); ct.ThrowIfCancellationRequested(); var l = new List<object>(own); var news = tracks.Where(t => !known.Contains(t.Id)).ToList();
            if (s is { Count: > 1 } && !commit) l.Add(new Chips(s.Where(x => !x.Equals(q, StringComparison.CurrentCultureIgnoreCase)).Take(4).ToList(), Query)); if (best != null && best.Kind != CardKind.Song) { l.Add(new Head("Meilleur résultat")); l.Add(new Any(() => Best(best))); }
            if (news.Count > 0) { l.Add(new Head("Titres")); l.AddRange(news.Take(commit ? 20 : 8).Select(t => (object)new Row(t, new() { t }, 0))); } if (tracks.Count == 0 && best == null) { _searching = null; l.Add(new Note("Aucun résultat pour « " + q + " »", "Vérifie l'orthographe ou essaie avec le nom de l'artiste.")); p.Set(l, false); return; }
            p.Set(new(l) { new Bones(false) }, false); if (!commit) await Task.Delay(900, ct); var rest = new[] { ("Artistes", YtMusic.Artists), ("Albums", YtMusic.Albums), ("Playlists", YtMusic.Playlists) }.Select(x => (x.Item1, t: Try(YtMusic.Search(q, x.Item2, ct)))).ToList(); int at = l.FindIndex(x => x is Head { Text: "Titres" }); at = at < 0 ? l.Count : at + 7; var shelves = new List<object>();
            foreach (var (n, t) in rest) if ((await t).cards is { Count: > 0 } c) shelves.Add(new Shelf { Title = n, Cards = c }); if (ct.IsCancellationRequested) return; _searching = null; l.InsertRange(Math.Clamp(at, 0, l.Count), shelves); p.Set(l, false);
        }
        catch (Exception) when (ct.IsCancellationRequested) { }
        catch (Exception e) { _searching = null; Log.Write("Recherche", e); p.Set(new(own) { Failed(e, () => _ = Search(q, commit)) }, false); }
    }
    static Control Best(Card c) => new Press(Ui.Cols("Auto,*", new Cover(c.Thumb, 84, c.Kind == CardKind.Artist ? 42 : 14, 300), Ui.Stack(4, Ui.Text(c.Title, 20, null, FontWeight.Bold), Ui.Text(c.Subtitle, 14, Ui.Ink2)).M(16, 14)), () => It.OpenCard(c)) { Background = Ui.Soft, CornerRadius = new(20), Padding = new(14), Margin = new(18, 0) };
    static bool Has(Track t, string q) => System.Globalization.CultureInfo.CurrentCulture.CompareInfo is var c && q.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => c.IndexOf($"{t.Title} {t.Artist} {t.Album}", w, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0);

    public async void GoMood(string name, string q)
    {
        var p = Push("mood:" + name); if (Off.Active) { p.Set(new(Top(name)) { OffNote() }); return; } p.Set(new(Top(name)) { new Bones(false) });
        try { var s = YtMusic.Search(q, YtMusic.Songs); var l = YtMusic.Search(q, YtMusic.Playlists); _ = Task.WhenAll(l, s).ContinueWith(t => _ = t.Exception, TaskScheduler.Default); var o = Top(name); if ((await l).cards is { Count: > 0 } c) o.Add(new Shelf { Title = "Playlists", Cards = c }); var t = (await s).tracks; if (t.Count > 0) { o.Add(new Head("Titres")); o.AddRange(Rows(t)); } p.Set(o); }
        catch (Exception e) { Log.Write("Ambiance", e); p.Set(new(Top(name)) { Failed(e, () => { _page = null; GoMood(name, q); }) }); }
    }

    // ---- pour toi ----

    Choice _kind = Choice.Mix;
    static readonly (Choice kind, string name, string help)[] Kinds = { (Choice.Mix, "Pour toi", ""), (Choice.Never, "Jamais écoutés", "Des titres que tu n'as jamais lancés"), (Choice.New, "À découvrir", "Rien de ta bibliothèque, mais proche de tes goûts"), (Choice.Known, "Mes valeurs sûres", "Ce que tu aimes déjà, en variant"), (Choice.Surprise, "Surprends-moi", "Des artistes que tu n'écoutes pas encore") };
    public void GoForYou()
    {
        var tk = Hub.Taste; var p = Push("foryou"); bool busy = false; int turn = 0; var kind = _kind; var shown = new List<Track>(); double slid = 0;
        List<object> Make()
        {
            var l = (kind == Choice.Mix ? tk.M.Mix : shown).Where(P.Usable).ToList(); if (l.Count > 0) tk.Seen(kind); int n = l.Count(t => t.Fresh); var o = new List<object> { new Big("Pour toi", (Ico.Sync, "Renouveler", () => _ = Load(true))), new Any(Choices) }; if (l.Count > 0) o.Add(new Any(() => Intro(l, n)));
            if (l.Count > 0) o.AddRange(Rows(l)); else if (busy) o.Add(new Bones(true)); else if (kind != Choice.Mix && tk.M.Mix.Count > 0) o.Add(new Note("Rien à proposer ici pour l'instant", "Écoute encore quelques titres, ou essaie un autre choix au-dessus.")); else o.Add(new Note("Hibiki ne te connaît pas encore", "Écoute ou aime quelques titres, et cette page se remplira avec ce qui te ressemble.", "Chercher un titre", () => Tab("search"))); return o;
        }
        Control Choices()
        {
            var s = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, Margin = new(18, 0, 18, 0) }; var v = new ScrollViewer { Content = s, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Margin = new(0, 2, 0, 8) };
            foreach (var k in Kinds) { bool on = k.kind == kind; var b = new Press(Ui.Text(k.name, 14, on ? Ui.OnAccent : Ui.Ink, FontWeight.SemiBold), () => { if (kind == k.kind) return; slid = v.Offset.X; _kind = kind = k.kind; _ = Load(false); }) { Background = on ? Ui.AccentGrad : Ui.Soft, CornerRadius = new(19), Padding = new(15, 9) }; Avalonia.Automation.AutomationProperties.SetName(b, k.name); s.Children.Add(b); } v.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => v.Offset = new(slid, 0), DispatcherPriority.Loaded); return v;
        }
        Control Intro(List<Track> l, int n)
        {
            var sl = new Slider { Minimum = 0, Maximum = 1, Value = Hub.S.Discovery }; Avalonia.Automation.AutomationProperties.SetName(sl, "Part de découvertes"); var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) }; wait.Tick += (_, _) => { wait.Stop(); _ = Load(true); }; sl.ValueChanged += (_, _) => { Hub.S.Discovery = sl.Value; St.Save(); wait.Stop(); wait.Start(); };
            var play = Ui.Cols("Auto,Auto", Ui.Pill("Lecture", () => P.Play(l, 0, false), true, Ico.Play), Ui.Icon(Ico.Shuffle, "Lecture aléatoire", () => P.Play(l, -1, true)).M(8)); if (kind != Choice.Mix) return Ui.Stack(6, Ui.Text(Kinds.First(k => k.kind == kind).help + "  •  " + Count(l), 14, Ui.Ink2, wrap: true), play).M(18, 0, 18, 8);
            return Ui.Stack(6, Ui.Text(Count(l) + (n > 0 ? $"  •  {n} découverte{(n > 1 ? "s" : "")}" : ""), 14, Ui.Ink2), play, Ui.Cols("Auto,*,Auto", Ui.Text("Connus", 13, Ui.Ink3), sl.M(12, 0, 12, 0), Ui.Text("Découvertes", 13, Ui.Ink3))).M(18, 0, 18, 8);
        }
        async Task Load(bool force)
        {
            if (busy && force) return; int mine = ++turn; var asked = kind; busy = true; if (asked != Choice.Mix) shown = tk.M.Others.GetValueOrDefault(asked)?.Tracks ?? new(); if (asked != Choice.Mix || tk.M.Mix.Count == 0 || !force) p.Set(Make(), false);
            try { var l = await tk.Select(asked, force); if (mine != turn) return; shown = l; } catch (Exception e) { Log.Write("Pour toi", e); } if (mine != turn) return; busy = false; if (_page == p) { p.Set(Make(), force); if (force) Say("Nouvelle sélection prête"); }
        }
        p.Rebuild = Make; p.Set(Make()); _ = Load(false);
    }

    // ---- bibliothèque ----

    List<Track> ReadyTracks() => Off.Wanted().Where(t => Off.Of(t.Id) == Saved.Yes).ToList();
    Card LikedCard() => new() { Kind = CardKind.Local, Id = "liked", Title = "Titres aimés", Subtitle = $"{St.M.Liked.Count} titre{(St.M.Liked.Count > 1 ? "s" : "")}" };
    List<Card> OfflineCards() { var l = new List<Card>(); if (Off.IsSynced(Offline.Liked)) l.Add(LikedCard()); l.AddRange(St.M.Playlists.Where(x => Off.IsSynced(x.Id)).Select(ToCard)); l.AddRange(St.M.OfflinePages.Select(x => x.Card)); return l; }
    void GoLibrary() => Go("library", () =>
    {
        var o = new List<object> { new Big("Bibliothèque", (Ico.Add, "Créer ou importer", Sheets.NewList), (Ico.Settings, "Réglages", GoSettings)) }; var cards = new List<Card> { LikedCard(), new() { Kind = CardKind.Local, Id = "top", Title = "Tes plus écoutés", Subtitle = "Mise à jour automatique" } }; cards.AddRange(St.M.Playlists.Select(ToCard));
        o.Add(new Any(() => Ui.Stack(0, Line(Ico.Download, "Téléchargements", Off.Working ? $"{Off.Batch.done}/{Off.Batch.total} en cours" : $"{ReadyTracks().Count}", GoOffline), Line(Ico.Clock, "Historique", "", GoHistory)))); o.Add(new Head("Playlists")); o.Add(new Any(() => Blocs.Grid2(cards)));
        foreach (var (n, k) in new[] { ("Albums", CardKind.Album), ("Artistes", CardKind.Artist), ("Playlists enregistrées", CardKind.Playlist) }) if (St.M.Saved.Where(c => c.Kind == k).ToList() is { Count: > 0 } s) o.Add(new Shelf { Title = n, Cards = s }); return o;
    });
    public static Press Line(string g, string t, string info, Action act) => new(Ui.Cols("Auto,*,Auto,Auto", new Glyph(g, 24, Ui.Accent), Ui.Text(t, 16, null, FontWeight.Medium).M(16), Ui.Text(info, 14, Ui.Ink3), new Glyph(Ico.Right, 18, Ui.Ink3).M(8)), act, .98) { Padding = new(18, 14), MinHeight = 52 };
    public void GoOffline() => Go("offline", () =>
    {
        var l = ReadyTracks(); var c = OfflineCards(); var o = Top("Téléchargements"); var (d, n) = Off.Batch;
        if (Off.Working) o.Add(new Any(() => Ui.Stack(8, Ui.Text($"{d} sur {n}" + (Hub.S.WifiOnly && Device.It.Metered ? "  •  en attente du Wi-Fi" : ""), 14, Ui.Ink2), new ProgressBar { Minimum = 0, Maximum = Math.Max(1, n), Value = d, MinWidth = 10, Foreground = Ui.Accent, Height = 6, CornerRadius = new(3) }).M(18, 6, 18, 10))); int bad = Off.FailedCount; if (bad > 0) o.Add(new Note($"{bad} titre{(bad > 1 ? "s" : "")} en échec", "YouTube a refusé ou la connexion a coupé.", "Réessayer", Off.Retry));
        if (l.Count > 0) { o.Add(new Any(() => Ui.Cols("Auto,Auto,*", Ui.Pill("Lecture", () => P.Play(l, 0, false), true, Ico.Play), Ui.Icon(Ico.Shuffle, "Lecture aléatoire", () => P.Play(l, -1, true)).M(6), Ui.Text($"{Count(l)}  •  {Hub.Cache.OfflineSize() / 1e6:0} Mo", 13.5, Ui.Ink2).M(8)).M(18, 2, 18, 6))); if (c.Count > 0) { o.Add(new Head("Playlists et albums")); o.Add(new Any(() => Blocs.Grid2(c))); } o.Add(new Head("Tous les titres")); o.AddRange(Rows(l)); }
        else if (!Off.Working) o.Add(new Note("Emporte ta musique", "Ouvre un album ou une playlist et touche la flèche de téléchargement. Pour un seul titre, touche ⋮ puis « Télécharger ».", "Chercher de la musique", () => Tab("search"))); return o;
    });
    void GoHistory() => Go("history", () => { var l = St.M.History.ToList(); var o = Top("Historique"); if (l.Count == 0) o.Add(new Note("Rien pour l'instant", "Les titres que tu écoutes apparaîtront ici.")); o.AddRange(Rows(l)); return o; });
    void GoTop() => Go("top", () => { var l = St.MostPlayed(50); var o = Top(""); o.Add(new Hero(CardKind.Local, "Tes plus écoutés", Count(l), null, Ico.StarFill, l)); if (l.Count == 0) o.Add(new Note("Pas encore assez d'écoutes", "Cette liste se remplit toute seule avec les titres que tu réécoutes.")); o.AddRange(Rows(l, true)); return o; });
    void GoLiked() => Go("liked", () => { var l = St.M.Liked.ToList(); var o = Top(""); o.Add(new Hero(CardKind.Local, "Titres aimés", Count(l), null, Ico.HeartFill, l, null, null, Offline.Liked)); if (l.Count == 0) o.Add(new Note("Aucun titre aimé", "Touche le cœur d'un titre pour le retrouver ici.")); o.AddRange(Rows(l)); return o; });
    public void GoList(Playlist l) => Go("pl:" + l.Id, () =>
    {
        var t = l.Tracks.ToList(); var o = Top(""); o.Add(new Hero(CardKind.Local, l.Name, (l.Note.Length > 0 ? l.Note + "\n" : "") + Count(t), null, Ico.Music, t, null, l)); if (l.Pending.Count > 0) o.Add(new Note($"{l.Pending.Count} titres restent à importer", Importing ? "L'import continue, tu peux écouter pendant ce temps." : "L'import s'est arrêté avant la fin.", Importing ? null : "Reprendre", () => _ = Resume(l)));
        if (l.Missing.Count > 0 && l.Pending.Count == 0) o.Add(new Note($"{l.Missing.Count} titre{(l.Missing.Count > 1 ? "s" : "")} introuvable{(l.Missing.Count > 1 ? "s" : "")}", string.Join("\n", l.Missing.Take(8)) + (l.Missing.Count > 8 ? "\n…" : ""), "Ne plus afficher", () => { l.Missing.Clear(); St.Save(true); }));
        if (t.Count == 0 && l.Pending.Count == 0) o.Add(new Note("Cette playlist est vide", "Touche ⋮ sur un titre puis « Ajouter à une playlist ».", "Chercher un titre", () => Tab("search"))); o.AddRange(t.Select((x, i) => (object)new Row(x, t, i, l, false, true))); return o;
    });

    // ---- catalogue ----

    public async void OpenCard(Card c)
    {
        if (c.Kind == CardKind.Song) { PlayCard(c); return; } if (c.Id == "liked") { GoLiked(); return; } if (c.Id == "top") { GoTop(); return; } if (c.Own != null) { GoList(c.Own); return; } if (_page?.Key == c.Id && !Full.IsOpen) return;
        List<object>? Kept() { if (Off.Page(c.Id) is not { } k) return null; var o = Top(""); o.Add(new Hero(k.Card.Kind, k.Card.Title, k.Subtitle, k.Card.Thumb, Ico.Album, k.Tracks, k.Card)); o.AddRange(Rows(k.Tracks, k.Card.Kind == CardKind.Album)); return o; }
        if (Off.Active) { Push(c.Id).Set(Kept() ?? new(Top("")) { OffNote() }); return; } var p = Push(c.Id); p.Set(new(Top("")) { new Hero(c.Kind, c.Title, c.Subtitle, c.Thumb, Ico.Album, new()), new Bones(true) });
        try
        {
            var d = await YtMusic.Open(c); p.Rebuild = Full_; p.Set(Full_(), false);
            List<object> Full_()
            {
                var l = Top(""); l.Add(new Hero(d.Kind, d.Title, d.Subtitle, d.Thumb, Ico.Album, d.Tracks, c)); if (d.Kind == CardKind.Artist && d.Tracks.Count > 0) l.Add(new Head("Titres populaires")); if (d.Tracks.Count == 0 && d.Shelves.Count == 0) l.Add(new Note("Rien à écouter ici", "YouTube ne propose aucun titre pour cette page.")); l.AddRange(Rows(d.Tracks, d.Kind == CardKind.Album));
                if (d.Partial) l.Add(new Note("La suite de la liste n'a pas pu être chargée", $"Seuls les {d.Tracks.Count} premiers titres sont là.", "Réessayer", () => { _page = null; OpenCard(c); })); l.AddRange(d.Shelves); return l;
            }
        }
        catch (Exception e) { Log.Write("Page " + c.Id, e); p.Set(Kept() ?? new(Top("")) { Failed(e, () => { _page = null; OpenCard(c); }) }); }
    }
    public async void PlayCard(Card c)
    {
        if (c.Track != null) { P.Play(new[] { c.Track.Mine() }, 0); return; } if (Off.Page(c.Id) is { } k) { P.Play(k.Tracks, 0, false); return; }
        int asked = ++P.Asked; try { var d = await YtMusic.Open(c); if (asked != P.Asked) return; if (d.Tracks.Count > 0) P.Play(d.Tracks, 0, false); else Say("Rien à lire ici"); } catch (Exception e) { Log.Write("Lecture de " + c.Id, e); Say("Impossible de charger. Vérifie ta connexion internet."); }
    }
    public void PlayRow(Row r) { HideKeyboard(); if (P.Current?.Id == r.T.Id && !P.Loading) { if (P.WantPlay) Full.Open(); else P.Resume(); return; } P.Play(r.List, r.Index, false); }
    public void OpenArtist(Track t) { if (t.ArtistId != null) OpenCard(new Card { Kind = CardKind.Artist, Id = t.ArtistId, Title = t.Artist }); }
    public void OpenAlbum(Track t) { if (t.AlbumId != null) OpenCard(new Card { Kind = CardKind.Album, Id = t.AlbumId, Title = t.Album ?? "" }); }
    public bool IsSaved(string id) => St.M.Saved.Any(c => c.Id == id);
    public bool ToggleSaved(Card c, Hero h) { bool on = St.M.Saved.RemoveAll(x => x.Id == c.Id) == 0; if (on) St.M.Saved.Insert(0, new Card { Kind = h.Kind, Id = c.Id, Params = c.Params, Title = h.Title, Subtitle = c.Subtitle.Length > 0 ? c.Subtitle : h.Sub, Thumb = h.Thumb }); St.Save(); Say(on ? "Ajouté à la bibliothèque" : "Retiré de la bibliothèque"); return on; }
    public void ToggleOffline(Hero h, string key)
    {
        bool on = !Off.IsSynced(key); if (h.Card is { } c) Off.TogglePage(c, new PageData { Kind = h.Kind, Id = c.Id, Title = h.Title, Subtitle = h.Sub, Thumb = h.Thumb, Tracks = h.Tracks }); else Off.ToggleList(key); Say(!on ? "Téléchargement supprimé" : Hub.S.WifiOnly && Device.It.Metered ? "Le téléchargement commencera en Wi-Fi" : "Téléchargement lancé");
    }

    // ---- import et playlists ----

    public bool Importing => Hub.Imports.Busy;
    public async Task Import(string text)
    {
        var links = Importer.Links(text); if (links.Count == 0) return; if (Off.Active) { Say("Il faut une connexion pour importer une playlist"); return; } var all = new List<Playlist>(); int bad = 0; string? why = null;
        for (int i = 0; i < links.Count; i++) { Say(links.Count == 1 ? "Lecture de la playlist…" : $"Lecture des playlists, {i + 1} sur {links.Count}…", stay: true); try { all.Add(await Importer.Read(links[i])); } catch (FormatException e) { bad++; why = e.Message; } catch (Exception e) { bad++; Log.Write("Import", e); why = "Cette playlist n'a pas pu être lue. Réessaie dans un moment."; } }
        if (all.Count == 0) { Say(links.Count == 1 ? why! : "Aucun de ces liens n'a pu être lu"); return; } await Take(all, bad == 0 ? "" : bad == 1 ? " Un lien n'a pas pu être lu." : $" {bad} liens n'ont pas pu être lus.", all.Any(l => l.Pending.Count == 100));
    }
    public async void PickImport()
    {
        try
        {
            var got = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new() { Title = "Fichier à importer", AllowMultiple = false }); if (got.Count == 0) return; using var f = got[0]; await using var s = await f.OpenReadAsync(); await ImportFrom(f.Name, s);
        }
        catch (FormatException e) { Say(e.Message); } catch (Exception e) { Log.Write("Import d'un fichier", e); Say("Ce fichier n'a pas pu être lu."); }
    }
    /// <summary>Android enregistre où l'utilisateur veut ; l'iPhone passe par son panneau de partage.</summary>
    public async void SaveLibrary()
    {
        try
        {
            using var m = new System.IO.MemoryStream(); Transfer.Export(St, Hub.Taste, m); var name = $"Hibiki {DateTime.Now:yyyy-MM-dd}.hibiki"; var sp = TopLevel.GetTopLevel(this)!.StorageProvider;
            if (!sp.CanSave) { var dir = System.IO.Path.Combine(Store.Dir, "partage"); System.IO.Directory.CreateDirectory(dir); foreach (var old in System.IO.Directory.GetFiles(dir)) System.IO.File.Delete(old); var file = System.IO.Path.Combine(dir, name); await System.IO.File.WriteAllBytesAsync(file, m.ToArray()); if (!Device.It.Share(file)) Say("Ce téléphone n'a pas pu partager le fichier."); return; }
            using var f = await sp.SaveFilePickerAsync(new() { Title = "Enregistrer ma bibliothèque", SuggestedFileName = name }); if (f == null) return; await using (var s = await f.OpenWriteAsync()) { m.Position = 0; await m.CopyToAsync(s); } Say("Fichier enregistré. Ouvre-le dans Hibiki sur ton autre appareil.");
        }
        catch (Exception e) { Log.Write("Export de la bibliothèque", e); Say("Le fichier n'a pas pu être enregistré."); }
    }
    public async Task TakeLibrary(System.IO.Stream s)
    {
        var (b, covers) = await Task.Run(() => { var x = Transfer.Read(s, out var c); return (x, c); }); var sum = Transfer.Compare(b, St);
        ToggleSwitch Box(string name, bool on, bool can) { var t = new ToggleSwitch { IsChecked = on && can, IsVisible = can, OnContent = null, OffContent = null, MinWidth = 0 }; Avalonia.Automation.AutomationProperties.SetName(t, name); return t; }
        var tastes = Box("Reprendre mes goûts", true, sum.Tastes); var sound = Box("Reprendre les réglages du son", false, sum.Sound); Control L(string t, ToggleSwitch x) { var g = Ui.Cols("*,Auto", Ui.Text(t, 15), x); g.IsVisible = x.IsVisible; return g; }
        Sheet.Body("Reprendre cette bibliothèque ?", Transfer.Tell(sum) + "\n\nRien de ce que tu as ici n'est effacé. Les musiques téléchargées ne sont pas dans le fichier.", Ui.Stack(4, L("Reprendre mes goûts", tastes), L("Reprendre les réglages du son", sound)), "Reprendre", () =>
        {
            try { Transfer.Merge(b, covers, St, Hub.Taste, sound.IsChecked == true, tastes.IsChecked == true); P.Apply(); P.SetFx(); Tab("library"); Say("Ta bibliothèque est à jour"); } catch (Exception e) { Log.Write("Import de la bibliothèque", e); Say("Ce fichier n'a pas pu être repris."); }
        });
    }
    public async Task ImportFrom(string name, System.IO.Stream s)
    {
        if (name.EndsWith(Transfer.Extension, StringComparison.OrdinalIgnoreCase)) { await TakeLibrary(s); return; }
        int bad = 0; var all = await Task.Run(() => ImportFile.Read(name, s, out bad)); await Take(all, bad == 0 ? "" : bad == 1 ? " Attention, un fichier abîmé a été laissé de côté." : $" Attention, {bad} fichiers abîmés ont été laissés de côté.");
    }
    async Task Take(List<Playlist> all, string more, bool cut = false)
    {
        St.M.Playlists.InsertRange(0, all); St.Save(true); if (all.Count == 1) GoList(all[0]); else GoLibrary(); int n = all.Sum(l => l.Pending.Count); var what = all.Count == 1 ? $"« {all[0].Name} »" : $"{all.Count} playlists";
        if (n == 0) { Say($"{what} : {all.Sum(l => l.Tracks.Count)} titres importés.{more}"); return; } var then = Off.Active ? "Touche « Reprendre » une fois connecté." : Importing ? "Ils passeront à la suite de l'import en cours." : "Garde l'appli ouverte.";
        Say(cut ? $"{what} : Spotify ne montre que les 100 premiers titres. Un fichier permet de tout importer.{more}" : $"{what} : {n} titre{(n > 1 ? "s" : "")} à chercher.{more} {then}"); if (!Off.Active) await Hub.Imports.Add(all);
    }
    public Task Resume(Playlist l) { if (Off.Active) { Say("Il faut une connexion pour importer une playlist"); return Task.CompletedTask; } return Hub.Imports.Run(l); }
    public void AddTo(Playlist l, Track t) { if (l.Tracks.Any(x => x.Id == t.Id)) { Say($"Déjà dans « {l.Name} »"); return; } l.Tracks.Add(t.Mine()); St.Save(true); Say($"Ajouté à « {l.Name} »"); }
    public void RemoveFrom(Playlist l, int i, Track t) { if (i >= l.Tracks.Count || l.Tracks[i].Id != t.Id) return; l.Tracks.RemoveAt(i); St.Save(true); Say($"« {t.Title} » retiré", "Annuler", () => { l.Tracks.Insert(Math.Min(i, l.Tracks.Count), t); St.Save(true); }); }
    public void MoveIn(Playlist l, int from, int to) { if (from < 0 || from >= l.Tracks.Count) return; var t = l.Tracks[from]; l.Tracks.RemoveAt(from); l.Tracks.Insert(Math.Clamp(to, 0, l.Tracks.Count), t); St.Save(true); }
    public void DeleteList(Playlist l)
    {
        int i = St.M.Playlists.IndexOf(l); if (i < 0) return; bool synced = St.M.Synced.Remove(l.Id); St.M.Playlists.RemoveAt(i); if (_page?.Key == "pl:" + l.Id) { _page.Rebuild = null; if (!Back()) GoLibrary(); } var rest = _pages.Where(p => p.Key != "pl:" + l.Id).Reverse().ToList(); _pages.Clear(); foreach (var p in rest) _pages.Push(p); St.Save(true);
        Say($"« {l.Name} » supprimée", "Annuler", () => { St.M.Playlists.Insert(Math.Min(i, St.M.Playlists.Count), l); if (synced) St.M.Synced.Add(l.Id); St.Save(true); });
    }

    public void GoSettings() => Go("settings", () => new(Top("Réglages")) { new Any(() => new Reglages()) });
    public void GoIcons() => Go("icons", () => new(Top("Icône de l'appli")) { new Any(() => new ChoixIcone()) });
}
