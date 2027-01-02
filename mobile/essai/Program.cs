// Parcours de l'appli mobile sur PC, sans écran ni son : captures et vérifications. essai.exe DOSSIER [dj]
using System; using System.Diagnostics; using System.IO; using System.Linq; using System.Threading; using System.Threading.Tasks;
using Avalonia; using Avalonia.Controls; using Avalonia.Headless; using Avalonia.Input; using Avalonia.Threading; using Avalonia.VisualTree;
using Hibiki; using Hibiki.Core; using Hibiki.UI;

var dir = Path.GetFullPath(args[0]); int bad = 0; void Ok(string n, bool c) { if (!c) bad++; Console.WriteLine((c ? "ok    " : "ECHEC ") + n); }
var ses = HeadlessUnitTestSession.StartNew(typeof(Boot));
await ses.Dispatch(async () =>
{
    Device.It = new Faux(); Hub.Start(Path.Combine(dir, "donnees")); var sh = new Shell(); var w = new Window { Width = 412, Height = 892, Content = sh }; w.Show();
    async Task Wait(double s) { var c = Stopwatch.StartNew(); while (c.Elapsed.TotalSeconds < s) { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); await Task.Delay(12); } }
    async Task<bool> Until(Func<bool> f, double s) { var c = Stopwatch.StartNew(); while (!f()) { if (c.Elapsed.TotalSeconds > s) return false; AvaloniaHeadlessPlatform.ForceRenderTimerTick(); await Task.Delay(12); } return true; }
    async Task Shot(string n) { await Wait(.7); w.CaptureRenderedFrame()?.Save(Path.Combine(dir, n + ".png")); }
    Control? Named(string n) => sh.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(c) == n).LastOrDefault();
    Point Mid(Control c) => c.TranslatePoint(new(c.Bounds.Width / 2, c.Bounds.Height / 2), w) ?? default;
    async Task Tap(string n) { if (Named(n) is not { } c) { Ok("toucher « " + n + " » : introuvable", false); return; } var p = Mid(c); w.MouseDown(p, MouseButton.Left); await Wait(.05); w.MouseUp(p, MouseButton.Left); await Wait(.35); }
    async Task Drag(Point a, Point b) { w.MouseDown(a, MouseButton.Left); for (int i = 1; i <= 10; i++) { w.MouseMove(a + (b - a) * (i / 10.0)); await Wait(.015); } w.MouseUp(b, MouseButton.Left); await Wait(.5); }
    var p = Hub.Player;
    try
    {
        if (args.Length > 1 && args[1] == "dj")
        {
            // Mode DJ : d'abord économe (un seul titre préparé), puis en Wi-Fi.
            var faux = (Faux)Device.It; var st = Hub.Store; st.Settings.Autoplay = false; st.Settings.Shuffle = false; st.Settings.Repeat = 0; st.Settings.DjWhere = 0; st.Settings.DjMoves = 63; p.SetDj(false); await Wait(3);
            sh.Query("daft punk one more time"); await Until(() => sh.GetVisualDescendants().OfType<RowView>().Any(), 12); var seed = (await YtMusic.Radio("FGBhQbmPwH8")).DistinctBy(t => t.Id).Take(9).ToList(); var order = seed.Select(t => t.Id).ToList(); var known = order.Where(Hub.Cache.Compared).ToHashSet();
            faux.Limite = true; p.Play(seed, 0, false); await Until(() => !p.Loading && p.Position > .5, 25); sh.Full.Open(); await Wait(.8); int before = Directory.GetFiles(Hub.Cache.Dir, "*.webm").Length; bool barHidden = !sh.Full.GetVisualDescendants().OfType<DjBar>().Any(b => b.IsEffectivelyVisible);
            await Tap("Mode DJ"); await Wait(.6); await Shot("20-dj-arret"); var flip = sh.GetVisualDescendants().OfType<ToggleSwitch>().Last(); await Tap("Mode DJ"); Ok("un bouton allume le mode DJ", st.Settings.Dj && barHidden); await Until(() => p.Settled, 60); await Shot("21-dj-econome"); int after = Directory.GetFiles(Hub.Cache.Dir, "*.webm").Length;
            Ok($"en données mobiles, pas de titre en plus ({after - before})", after - before <= 1); Ok("la file ne bouge que pour un titre déjà connu", p.Queue.Select(t => t.Id).SequenceEqual(order) || known.Contains(p.Coming!.Id)); Ok("passage préparé quand même : " + p.DjLine, p.BridgeAt != null);
            faux.Limite = false; p.SetDjWhere(1); var c0 = Stopwatch.StartNew(); await Wait(1); await Until(() => p.Settled, 90); await Shot("22-dj-reglages"); int got = Directory.GetFiles(Hub.Cache.Dir, "*.webm").Length - after; Ok($"en Wi-Fi, trois titres d'avance au plus ({got}) : {p.DjLine}, {c0.Elapsed.TotalSeconds:0} s", got <= 3 && p.BridgeAt != null); sh.Sheet.Close(); await Wait(.5); await Shot("23-dj-lecture"); Ok("le titre suivant est annoncé", sh.Full.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == "Ensuite : " + p.Coming!.Title));
            p.Seek(50); await Wait(1.5); await Until(() => p.Settled, 30); var cur = p.Current; var next = p.Coming; await Tap("Enchaîner maintenant"); Ok("enchaîner : " + p.DjLine, p.Mixing); var c1 = Stopwatch.StartNew(); Ok("le titre annoncé arrive", await Until(() => p.Current != cur, 25) && p.Current!.Id == next!.Id); Ok($"sans coupure ({c1.Elapsed.TotalSeconds:0.0} s, {Player.Name(p.LastMove)})", p.LastMove != Hibiki.Audio.Moves.None && !p.Loading);
            await Until(() => p.Settled, 60); await Tap("File d'attente"); await Wait(.6); await Shot("24-dj-file"); Ok("compatibilité dans la file", sh.Full.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.EndsWith(" %") == true && t.Text.Contains('•')));
            w.Width = 360; w.Height = 640; await Wait(.6); await Tap("File d'attente"); await Shot("25-dj-petit"); p.SetDj(false); await Wait(.3); Ok("arrêt", p.BridgeAt == null); Hub.Flush(); w.Close(); return 0;
        }
        await Wait(5); await Shot("01-accueil");
        await Tap("Recherche"); await Shot("02-recherche"); sh.Query("daft punk"); await Until(() => sh.GetVisualDescendants().OfType<RowView>().Any(), 12); await Wait(3); await Shot("03-resultats"); Ok("recherche", sh.GetVisualDescendants().OfType<RowView>().Count() > 3);
        var row = sh.GetVisualDescendants().OfType<RowView>().First(); var at = Mid(row) - new Point(80, 0); w.MouseDown(at, MouseButton.Left); await Wait(.05); w.MouseUp(at, MouseButton.Left); Ok("toucher un titre lance la lecture", await Until(() => !p.Loading && p.Position > .3, 25)); await Shot("04-mini");
        sh.Full.Open(); await Wait(1.2); await Until(() => Hub.Engine.Current?.Analysis != null, 20); await Shot("05-lecture"); Ok("lecture en grand", sh.Full.IsOpen);
        await Tap("Nightcore"); Ok("nightcore", Hub.Engine.Speed == 1.35); await Shot("05b-nightcore"); await Tap("Slowed"); Ok("slowed + reverb", Hub.Engine.Speed == .82 && Hub.Engine.Reverb > .5); await Tap("Effets"); await Shot("05c-effets"); p.SetFx(bass: 3); await Shot("05d-basses"); await Tap("Tout remettre à zéro"); Ok("remise à zéro", Hub.Engine.Speed == 1 && Hub.Engine.Bass == 0 && Hub.Engine.Reverb == 0); sh.Sheet.Close(); await Wait(.4);
        await Tap("Paroles"); await Wait(2.5); p.Seek(70); await Wait(2); await Shot("06-paroles"); await Tap("File d'attente"); await Until(() => p.Queue.Count > 4, 15); await Shot("07-file"); int n = p.Queue.Count; var second = p.Queue[p.Index + 2].Id; if (n > p.Index + 3) { p.Move(p.Index + 2, p.Index + 1); Ok("déplacer dans la file", p.Queue[p.Index + 1].Id == second); }
        await Tap("File d'attente"); var was = p.Current; await Drag(new(330, 260), new(90, 265)); Ok("glisser la pochette change de titre", await Until(() => p.Current != was, 3)); await Drag(new(200, 200), new(205, 560)); Ok("glisser vers le bas ferme la lecture", !sh.Full.IsOpen); await Wait(.4);
        var mini = Mid(sh.Mini) + new Point(-40, 8); await Drag(mini, mini - new Point(0, 190)); Ok("glisser le mini-lecteur vers le haut l'ouvre", sh.Full.IsOpen); Ok("retour ferme la lecture", sh.Back() && !sh.Full.IsOpen); await Wait(.4);
        Sheets.Track(p.Current!); await Shot("08-options"); sh.Sheet.Close(); await Wait(.4); await Tap("Pour toi"); await Wait(4); await Shot("09-pour-toi");
        foreach (var x in (await YtMusic.Radio(p.Current!.Id)).Take(4)) if (!Hub.Store.IsLiked(x.Id)) Hub.Store.ToggleLike(x); await Hub.Taste.Refresh(true); await Wait(.5); foreach (var k in new[] { Choice.Never, Choice.Surprise }) { var nk = k == Choice.Never ? "Jamais écoutés" : "Surprends-moi"; Named(nk)?.BringIntoView(); await Wait(.3); await Tap(nk); await Wait(1.5); Ok("pour toi : " + k, Hub.Taste.M.Others.TryGetValue(k, out var sel) && sel.Tracks.Count >= 8); if (k == Choice.Never) await Shot("09b-jamais"); else await Shot("09e-surprise"); }
        p.ResetFx(); p.SetStyle(5); p.SetFx(1.5, .85, .4); Sheets.Effects(); await Wait(.5); await Shot("09c-effets"); await Tap("Punch"); Ok("style de basses", Hub.Engine.BassStyle == 2); p.SavePreset("Ma nuit"); await Wait(.2); Ok("effet enregistré affiché", Named("Ma nuit") != null); p.ResetFx(); await Wait(.3); await Tap("Ma nuit"); Ok("effet remis d'un toucher", Hub.Engine.Bass == 1.5 && Hub.Engine.BassStyle == 2 && Hub.Engine.Speed == .85); await Shot("09d-effets-perso"); sh.Sheet.Close(); await Wait(.4); p.ResetFx();
        var l = new Playlist { Name = "Soirée", Tracks = Hub.Taste.M.Mix.Take(6).Select(t => t.Mine()).ToList() }; Hub.Store.M.Playlists.Add(l); Hub.Store.Save(true); await Tap("Bibliothèque"); await Shot("10-bibliotheque"); sh.GoList(l); await Wait(.6); await Shot("11-playlist");
        sh.OpenCard(new Card { Kind = CardKind.Album, Id = "MPREb_K8qWMWVqXGi", Title = "Random Access Memories" }); await Wait(3.5); await Shot("12-album"); sh.Back(); sh.Back();
        sh.GoSettings(); await Shot("13-reglages"); sh.GoIcons(); await Shot("14-icones"); await Tap("Icône Rouge"); Ok("choisir l'icône rouge", Device.It.Icon == "rouge"); await Shot("15-icone-rouge"); sh.Back(); sh.Back(); Sheets.NewList(); await Shot("16-ajouter"); sh.Sheet.Close();
        // Recherche dans sa bibliothèque, puis transfert.
        sh.GoSearch(); await Wait(.4); var box = sh.GetVisualDescendants().OfType<TextBox>().First(); var some = Hub.Store.M.History[0]; box.Text = "soiree"; await Wait(.08); Ok("la bibliothèque répond à la frappe, sans accent", sh.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Dans ta bibliothèque") && sh.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Soirée")); await Shot("16b-recherche-locale");
        using (var f = new MemoryStream()) { Transfer.Export(Hub.Store, Hub.Taste, f); Hub.Store.M.Playlists.Remove(l); Hub.Store.M.Liked.Clear(); Hub.Store.Save(true); int lists = Hub.Store.M.Playlists.Count; for (int k = 0; k < 2; k++) { f.Position = 0; await sh.ImportFrom("x.hibiki", f); await Wait(.5); if (k == 0) await Shot("16c-transfert"); await Tap("Reprendre"); await Wait(.3); } Ok("bibliothèque reprise, sans doublon", Hub.Store.M.Playlists.Count == lists + 1 && Hub.Store.M.Playlists.Any(x => x.Id == l.Id)); }
        Hub.Offline.SetMode(true); await Wait(.5); await Tap("Accueil"); await Shot("17-hors-ligne"); Hub.Offline.SetMode(false);
        w.Width = 892; w.Height = 412; await Wait(.5); sh.Full.Open(); await Wait(.6); await Shot("18-paysage"); sh.Full.Close(); await Wait(.4); w.Width = 360; w.Height = 640; await Wait(.5); sh.Full.Open(); await Wait(.5); await Shot("19-petit");
    }
    catch (Exception e) { Ok(e.ToString(), false); }
    Hub.Flush(); w.Close(); return 0;
}, CancellationToken.None);
Console.WriteLine(bad == 0 ? "TOUT EST BON" : bad + " ECHEC(S)"); Environment.Exit(bad);

static class Boot { public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Appli>().UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }); }

/// <summary>Faux téléphone : consomme le son en temps réel sans le jouer.</summary>
sealed class Faux : Device
{
    public bool Limite; public override bool Metered => Limite;
    string _icon = Icons.Default; public override string Icon => _icon; public override Task<bool> SetIcon(string key) { _icon = key; return Task.FromResult(true); }
    public override IDisposable OpenSound(Hibiki.Audio.Engine e) => new Sortie(e);
    sealed class Sortie : IDisposable { bool _stop; public Sortie(Hibiki.Audio.Engine e) => new Thread(() => { var b = new float[960]; var c = Stopwatch.StartNew(); long n = 0; while (!_stop) { while (n < c.ElapsedMilliseconds / 10) { e.Mix(b); n++; } Thread.Sleep(4); } }) { IsBackground = true }.Start(); public void Dispose() => _stop = true; }
}
