using System.Collections.Generic;
using Hibiki.Audio;
using Button = System.Windows.Controls.Button;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Hibiki.Core;

namespace Hibiki.UI;

/// <summary>Vérification automatique : parcourt l'appli hors écran et sans son, et enregistre des images.</summary>
static class Capture
{
    public static async Task Run(MainWindow w, string dir, bool extras)
    {
        var p = w.Player; var log = new StringWriter(); void Line(string s) => log.WriteLine(s);
        // Sans sortie son, un faux périphérique consomme l'audio en temps réel.
        bool stop = false; var pump = new System.Threading.Thread(() => { var b = new float[960]; var c = Stopwatch.StartNew(); long n = 0; while (!stop) { while (n < c.ElapsedMilliseconds / 10) { p.Engine.Mix(b); p.Trial?.Mix(b); n++; } System.Threading.Thread.Sleep(5); } }) { IsBackground = true }; pump.Start();
        void Shot(string n, FrameworkElement? of = null) { of ??= w.Root; var r = new RenderTargetBitmap((int)of.ActualWidth, (int)of.ActualHeight, 96, 96, PixelFormats.Pbgra32); r.Render(of); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(r)); using var f = File.Create(Path.Combine(dir, n + ".png")); e.Save(f); }
        async Task<bool> Until(Func<bool> f, double s) { var c = Stopwatch.StartNew(); while (!f()) { if (c.Elapsed.TotalSeconds > s) return false; await Task.Delay(15); } return true; }
        void Click(System.Windows.Controls.Primitives.ButtonBase b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        void Menu(int i) => Click((System.Windows.Controls.Primitives.ButtonBase)w.Nav.Children[i]);
        void Check(string n, bool ok) => Line($"{n} {(ok ? "ok" : "ECHEC")}");
        try
        {
            if (extras) { await Extras(); stop = true; File.WriteAllText(Path.Combine(dir, "resultat.txt"), log.ToString()); w.Close(); return; }
            await Task.Delay(4500); Shot("1-accueil");
            w.Query("daft punk"); var sw = Stopwatch.StartNew(); await Until(() => Find<System.Windows.Controls.TextBlock>(w.Host, t => t.Text is "Titres" || t.Text.StartsWith("Trop")) != null, 20); Line($"recherche affichée en {sw.ElapsedMilliseconds} ms"); await Task.Delay(1500); Shot("2-recherche");
            var c = Stopwatch.StartNew(); var al = (await YtMusic.Open(new Card { Kind = CardKind.Artist, Title = "Daft Punk", Id = (await YtMusic.Radio("wU26xVT_vBU"))[0].ArtistId! })).Shelves.SelectMany(x => x.Cards).First(x => x.Kind == CardKind.Album && x.Title.StartsWith("Random Access")); w.OpenCard(al); await Task.Delay(2200);
            var album = await YtMusic.Open(al); c.Restart(); p.Play(album.Tracks, 0, false); await Until(() => !p.Loading && p.Engine.Position > .05, 12); Line($"premier son {c.ElapsedMilliseconds} ms"); p.Store.ToggleLike(album.Tracks[0]); p.Store.ToggleLike(album.Tracks[3]);
            await Task.Delay(3500); Shot("3-album"); w.ToggleQueue(); await Task.Delay(900); Shot("4-file");
            c.Restart(); p.Next(); await Until(() => !p.Loading && p.Engine.Position > .02, 12); Line($"suivant {c.ElapsedMilliseconds} ms, titre {p.Current!.Title}");
            await Until(() => p.Engine.Current?.Analysis != null, 10); await Task.Delay(4500);
            int i = p.Index; p.Seek(p.Duration - 11); await Task.Delay(300); bool ok = await Until(() => p.Index == i + 1, 14); Line($"fondu automatique {(ok ? "ok" : "ECHEC")}, position {p.Position:0.0}, maintenant {p.Current!.Title}");
            p.Seek(60); w.ToggleFull(); await Task.Delay(4200); Shot("5-lecture"); w.ToggleFull(); w.ToggleQueue(); await Task.Delay(500);
            p.Toggle(); double a = p.Position; await Task.Delay(500); double b = p.Position; await Task.Delay(400); Line($"pause {(Math.Abs(p.Position - b) < .001 ? "ok" : "ECHEC")} {a:0.0}"); p.Toggle();
            p.ToggleShuffle(); var before = p.Current; p.ToggleShuffle(); Line($"aléatoire aller-retour {(p.Current == before && p.Queue.Take(13).Select(t => t.Id).SequenceEqual(album.Tracks.Take(13).Select(t => t.Id)) ? "ok" : "ECHEC")}");
            p.PlayNext(album.Tracks[9]); Line($"lire ensuite {(p.Queue[p.Index + 1].Id == album.Tracks[9].Id ? "ok" : "ECHEC")}");
            foreach (var (k, n) in new[] { (4, "6-aimes"), (9, "7-reglages") }) { var r = k == 9 ? w.NavBottom.Children[1] : w.Nav.Children[k]; ((System.Windows.Controls.RadioButton)r).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); await Task.Delay(800); Shot(n); }
            var t1 = (await YtMusic.Radio("4NRXx6U8ABQ"))[1]; p.Play(new[] { t1 }, 0); await Until(() => p.Queue.Count > 5, 10); Line($"radio automatique {(p.Queue.Count > 5 ? "ok" : "ECHEC")} {p.Queue.Count}");
            var me = Process.GetCurrentProcess(); var set = p.Store.Settings;
            async Task Cost(string n) { await Task.Delay(1500); me.Refresh(); var cpu = me.TotalProcessorTime; await Task.Delay(4000); me.Refresh(); Line($"processeur {n} : {(me.TotalProcessorTime - cpu).TotalMilliseconds / 40 / Environment.ProcessorCount:0.0} % ({(me.TotalProcessorTime - cpu).TotalMilliseconds / 40:0} % d'un cœur)"); }
            await Cost("tout animé"); set.Graph = false; w.ApplyMotion(); await Cost("sans le réseau de points"); set.Motion = false; w.ApplyMotion(); await Cost("sans animation"); p.Toggle(); await Cost("en pause"); me.Refresh(); Line($"mémoire {me.PrivateMemorySize64 / 1e6:0} Mo privés");
        }
        catch (Exception e) { Line("ECHEC " + e); }
        stop = true; File.WriteAllText(Path.Combine(dir, "resultat.txt"), log.ToString()); w.Close();

        async Task Extras()
        {
            var st = p.Store; var o = w.Offline; await Task.Delay(3000); Shot("0-accueil"); Line($"bibliothèque chargée : {st.M.Playlists.Count} playlists, {st.M.Liked.Count} aimés, {st.M.History.Count} écoutes ; connexion {(o.Connected ? "ok" : "ECHEC")}"); if (Environment.GetCommandLineArgs().Contains("demarrage"))
            {
                // Recommandations sur la vraie lecture : ce qui est entendu, passé, puis prolongé.
                var tk = w.Taste; await tk.Refresh(); await Task.Delay(1200); Shot("0-accueil"); Line($"pour toi : {tk.M.Mix.Count} titres, {tk.M.MixNew} découvertes, {tk.M.Fetched} radios"); Menu(1); await Task.Delay(1500); Shot("p-pour-toi");
                foreach (var x in tk.M.Mix.Take(12)) Line($"   {(x.Fresh ? "nouveau" : "connu  ")} {x.Title} | {x.Artist}");
                var q = tk.M.Mix.Take(4).ToList(); double W(Track x) => tk.M.Songs.TryGetValue(tk.Key(x), out var g) ? g.Weight : 0; int Pl(Track x) => tk.M.Songs.TryGetValue(tk.Key(x), out var g) ? g.Plays.Count : 0;
                double w0 = W(q[0]); int n0 = Pl(q[0]); p.Play(q, 0, false); await Until(() => !p.Loading && p.Engine.Position > 3, 15); p.Next(); await Until(() => !p.Loading && p.Engine.Position > .5, 15); Check("titre passé après 3 s : signal négatif", W(q[0]) < w0 - 2 && tk.Resting(tk.Key(q[0])) && Pl(q[0]) == n0);
                double w1 = W(q[1]); int n1 = Pl(q[1]); p.Seek(p.Duration - 14); await Until(() => p.Index == 2, 25); await Task.Delay(300); Check("saut vers la fin : ne compte pas comme une écoute", p.Index == 2 && Math.Abs(W(q[1]) - w1) < .01 && Pl(q[1]) == n1);
                int n2 = Pl(q[2]); await Until(() => p.Engine.Position > 34, 40); p.Next(); await Task.Delay(300); Check("35 secondes entendues : comptées une fois", Pl(q[2]) == n2 + 1);
                Check("file prolongée par l'algorithme", await Until(() => p.Queue.Count > 4, 15) && p.Queue.Skip(4).All(x => x.Auto) && p.Queue.Select(tk.Key).Distinct().Count() == p.Queue.Count); Line("   suite : " + string.Join(" ; ", p.Queue.Skip(4).Select(x => x.Title + " | " + x.Artist)));
                p.Store.Settings.Autoplay = false; var solo = q[3].Mine(); int n3 = Pl(solo); p.Play(new[] { solo }, 0); await Until(() => !p.Loading, 15); p.Seek(p.Duration - 2); bool over = await Until(() => !p.WantPlay, 10); p.Toggle(); bool on = await Until(() => p.Engine.Position is > 32 and < 60, 40); Line($"   fin atteinte {over}, relancé {on}"); p.Close(Leave.Other); Check("titre fini puis relancé : la deuxième écoute compte", Pl(solo) == n3 + 1);
                p.Store.Settings.Autoplay = true; var clock = Stopwatch.StartNew(); p.PlayRadio(q[1].Mine()); bool r = await Until(() => p.Queue.Count >= 12, 10); Check($"lancer une radio : {p.Queue.Count} titres en {clock.ElapsedMilliseconds} ms", r);
                Check("historique sans marque de recommandation", p.Store.M.History.All(x => !x.Auto)); stop = true; return;
            }
            if (Environment.GetCommandLineArgs().Contains("dj-ligne"))
            {
                // En ligne, à partir d'un seul titre : la file se remplit, quelques titres sont téléchargés et comparés, un passage est prêt.
                st.Settings.Autoplay = true; st.Settings.Repeat = 0; st.Settings.Shuffle = false; st.Settings.Dj = false; var one = st.M.History.First(t => p.Cache.OnDisk(t.Id)); p.Play(new List<Track> { one }, 0, false); await Until(() => !p.Loading && p.Engine.Position > .5, 20);
                var c = Stopwatch.StartNew(); p.SetDj(true); await Until(() => p.BridgeAt != null, 75); Line($"{c.Elapsed.TotalSeconds:0} s, file de {p.Queue.Count} : " + string.Join(", ", p.Queue.Skip(1).Take(10).Select(t => $"{t.Title} {p.Fit(t)}")));
                Check("des titres sont comparés", p.Queue.Skip(1).Count(t => p.Fit(t) != null) >= 3); Check("passage préparé", p.BridgeAt != null); Check("la musique n'a pas été coupée", p.Current?.Id == one.Id && p.Engine.Position > 1); Shot("dj-ligne"); return;
            }
            if (Environment.GetCommandLineArgs().Contains("effets"))
            {
                // Effets à côté des boutons, puis la page d'import et un vrai petit fichier.
                var ok = st.M.History.Where(t => p.Cache.OnDisk(t.Id)).DistinctBy(t => t.Id).Take(3).ToList(); st.Settings.Autoplay = false; st.Settings.Dj = false; p.SetFx(0, 1, 0); p.Play(ok, 0, false); await Until(() => !p.Loading && p.Position > 1, 15);
                Button? B(string t, DependencyObject? o = null) => Find<Button>(o ?? w.Root, x => x.Content as string == t && x.IsVisible); double Rate() => p.Engine.Speed; w.Width = 1320; await Task.Delay(300); Shot("fx-repos"); bool Inside(FrameworkElement e) { var q = e.TranslatePoint(new(e.ActualWidth, 0), w.Fx.Right).X; return q <= w.Fx.Right.ActualWidth + 1; } Check("rien ne dépasse", Inside(Find<Button>(w.Fx.Right, x => x.ToolTip as string == "Régler les effets")!) && w.Ctl.DesiredSize.Width <= FxBar.Middle - 24 + 1); Check("les boutons sont dans la barre", new[] { "Basses", "Speed up", "Slowed", "Nightcore" }.All(t => B(t) != null));
                double mid = w.PlayButton.TranslatePoint(new(23, 0), w.Root).X, bar = w.Bar.TranslatePoint(new(w.Bar.ActualWidth / 2, 0), w.Root).X; Line($"lecture à {mid:0}, milieu {bar:0}"); Check("lecture toujours au centre", Math.Abs(mid - bar) < 12);
                Click(B("Nightcore")!); Check("nightcore", Rate() == 1.35 && p.FxName == "Nightcore"); await Task.Delay(400); var c = Stopwatch.StartNew(); double a0 = p.Position; await Task.Delay(3000); double r = (p.Position - a0) / c.Elapsed.TotalSeconds; Line($"avance {r:0.00}"); Check("la musique va plus vite", Math.Abs(r - 1.35) < .12);
                Click(B("Slowed")!); Check("slowed + reverb remplace nightcore", Rate() == .82 && p.Engine.Reverb == .55); await Task.Delay(350); Shot("fx-slowed"); Click(B("Slowed")!); Check("un second clic revient à la normale", Rate() == 1 && p.Engine.Reverb == 0); Click(B("Speed up")!); Check("speed up", Rate() == 1.2);
                Click(B("Basses")!); Check("basses allumées", p.Engine.Bass == 1); var sl = Find<System.Windows.Controls.Slider>(w.Fx.Left, _ => true)!; sl.Value = 3; Check("jauge à fond", p.Engine.Bass == 3); await Task.Delay(350); Shot("fx-a-fond"); sl.Value = .3; Check("jauge légère", Math.Abs(p.Engine.Bass - .3) < .001); Click(B("Basses")!); Check("basses coupées", p.Engine.Bass == 0); Click(B("Basses")!); Check("la jauge revient où elle était", Math.Abs(p.Engine.Bass - .3) < .001);
                Click(Find<Button>(w.Fx.Right, x => x.ToolTip as string == "Régler les effets")!); await Task.Delay(400); Check("panneau des effets", w.Fx.IsOpen); Shot("fx-panneau", w.Fx.Panel); var all = new List<System.Windows.Controls.Slider>(); void Each(DependencyObject o) { for (int k = 0; k < VisualTreeHelper.GetChildrenCount(o); k++) { var x = VisualTreeHelper.GetChild(o, k); if (x is System.Windows.Controls.Slider z) all.Add(z); else Each(x); } } Each(w.Fx.Panel); all[1].Value = 1.6; all[2].Value = .8; Check("vitesse et réverb à la main", Math.Abs(Rate() - 1.6) < .001 && Math.Abs(p.Engine.Reverb - .8) < .001 && p.FxName == null);
                var copy = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(st.Settings))!; Check("effets retenus", copy.Speed == st.Settings.Speed && copy.BassBoost == st.Settings.BassBoost && copy.Reverb == st.Settings.Reverb); Check("anciens réglages : vitesse normale", System.Text.Json.JsonSerializer.Deserialize<Settings>("{}")!.Speed == 1);
                int here0 = p.Index; p.Seek(p.Duration - 12); Check("enchaînement avec effets", await Until(() => p.Index == here0 + 1, 14)); Click(B("Tout remettre à zéro", w.Fx.Panel)!); Check("remise à zéro", Rate() == 1 && p.Engine.Bass == 0 && p.Engine.Reverb == 0);
                w.Width = 1000; await Task.Delay(400); Shot("fx-etroit"); Check("fenêtre étroite : un seul bouton", B("Effets") != null && B("Nightcore") == null); w.Width = 1320; w.GoImport(); await Task.Delay(900); Shot("import-page");
                var f = Path.Combine(dir, "Ma_playlist.csv"); File.WriteAllText(f, "Track Name,Artist Name(s),Duration (ms)\nOne More Time,Daft Punk,320000\n"); var g = Path.Combine(dir, "deux.csv"); File.WriteAllText(g, "Track Name,Artist Name(s),Duration (ms)\nBlinding Lights,The Weeknd,200000\nTitre qui n'existe pas zzqx,Personne zzqx,1000\n"); int had = st.M.Playlists.Count; bool net = !w.Offline.Active; st.Settings.Crossfade = 6;
                for (int k = 0; k < 3; k++) { p.Play(ok, 0, false); await Until(() => !p.Loading && p.Position > .3, 15); await Until(() => typeof(Engine).GetField("_next", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(p.Engine) != null, 6); p.SetSleep(-1); await Task.Delay(150); p.Seek(p.Duration - 1.5); await Until(() => !p.WantPlay, 8); await Task.Delay(500); Check($"arrêt à la fin du titre, essai {k + 1}", !p.WantPlay && !p.StopAfterTrack && p.Engine.Current?.Id == ok[0].Id && p.Index == 0); }
                var one = w.ImportFiles(new[] { g }); await Task.Delay(300); Check("import en cours", !net || w.Importing); var two = w.ImportFiles(new[] { f }); await Task.Delay(200); Shot("import-suite"); await Task.WhenAll(one, two);
                var got = st.M.Playlists.Take(2).ToList(); Check("deux fichiers, deux playlists", st.M.Playlists.Count == had + 2 && got[0].Name == "Ma playlist"); if (net) { Line("trouvés : " + string.Join(", ", got.SelectMany(l => l.Tracks).Select(t => t.Title + " · " + t.Artist)) + " ; manquants : " + string.Join(", ", got.SelectMany(l => l.Missing))); Check("les titres sont trouvés, l'une après l'autre", got[0].Tracks.Count == 1 && got[1].Tracks.Count == 1 && got[1].Missing.Count == 1 && !w.Importing); } else Check("en attente, sans réseau", got.Sum(l => l.Pending.Count) == 3);
                await Task.Delay(500); Shot("import-fini"); return;
            }
            if (Environment.GetCommandLineArgs().Contains("dj-vue"))
            {
                // La page « Enchaînement » : montrer, retoucher, écouter, garder, puis entendre la version gardée.
                var songs = st.M.History.Where(t => p.Cache.OnDisk(t.Id)).DistinctBy(t => t.Id).Take(14).ToList(); st.Settings.Autoplay = false; st.Settings.Repeat = 0; st.Settings.Shuffle = false; st.Settings.Dj = true; st.M.Touches.Clear();
                var all = new List<(Track t, DjInfo i)>(); foreach (var t in songs) if (await p.Cache.Edges(t) is { } e) all.Add((t, e)); Line("tonalités : " + string.Join(", ", all.Select(x => $"{x.t.Title} {x.i.Bpm:0} {x.i.Key.Code} {x.i.Key.Name}")));
                var (a, b) = (from x in all from y in all where x.t != y.t && Dj.CanMix(x.i, y.i, new(x.i.Start + 90L * 48000, y.i.Start + 15L * 48000, 64, Moves.Mix, Extra.None)) select (x, y)).First(); p.Play(new List<Track> { a.t, b.t }, 0, false); w.GoMix(); await Task.Delay(300); Shot("vue-attente");
                MixView V() => Find<MixView>(w.Host, _ => true)!; Button? Btn(string t) => Find<Button>(w.Host, x => x.Content as string == t || x.ToolTip as string == t); async Task Hit(string t) { await Until(() => Btn(t) is { IsEnabled: true, IsLoaded: true }, 8); await Task.Delay(60); if (Btn(t) is { } x) Click(x); else Line("bouton absent : " + t); } await Until(() => V()?.Now != null, 12); await Task.Delay(700); Line($"{a.t.Title} → {b.t.Title} : passage {p.BridgeAt}, fini {p.Settled}, note {p.Fit(b.t)}, montré {p.Shown != null}, page {V() != null}"); Check("la vue montre l'enchaînement prévu", V().Now is { } n0 && ReferenceEquals(n0.G, p.Shown!.G)); Shot("vue-prevue"); long was = V().Now!.G.OutAt;
                await Hit("Mélange calé"); await Until(() => !V().Busy, 20); await Hit("16 mesures"); await Until(() => !V().Busy, 20); if ((V().Draft!.Extra & Extra.Loop) == 0) { await Hit("Boucle longue"); await Until(() => !V().Busy, 20); } await Task.Delay(300); var m = V().Now!.G.Mix!; Check("16 mesures avec boucle", m.Beats == 64 && m.Loop == 16 && !m.Hard); Check("la lecture ne change pas avant « Garder »", p.Shown!.G.OutAt == was); Shot("vue-16-mesures");
                long f0 = m.From, t0 = m.To; double bar = m.Bass * 4; typeof(MixPicture).GetField("Dragged", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance); await Hit("Le premier titre s'arrête une mesure plus tôt"); await Until(() => !V().Busy, 20); var m2 = V().Now!.G.Mix!; Line($"arrêt déplacé de {(m2.From - f0) / bar:0.00} mesure, départ de {(m2.To - t0) / 48.0:0} ms"); Check("reculer l'arrêt d'une mesure", Math.Abs((m2.From - f0) / bar + 1) < .06 && Math.Abs(m2.To - t0) < 4800);
                double main = p.Position; await Hit("Écouter"); Check("l'écoute démarre, la musique attend", await Until(() => p.Trial != null && Player.Clock(p.Trial, V().Now!.G) > -5, 10) && !p.Engine.Playing); await Until(() => Player.Clock(p.Trial!, V().Now!.G) > 1, 15); double c0 = Player.Clock(p.Trial!, V().Now!.G) ?? -99; Shot("vue-ecoute"); await Task.Delay(3000); double c1 = Player.Clock(p.Trial!, V().Now!.G) ?? -99; Line($"ligne {c0:0.0} puis {c1:0.0}"); Check("la ligne avance avec le son", Math.Abs(c1 - c0 - 3) < .5);
                await Hit("Arrêter l'écoute"); await Task.Delay(700); Check("la musique reprend où elle était", p.Trial == null && p.Engine.Playing && p.Position - main is > -.5 and < 3);
                await Hit("Garder"); await Until(() => p.BridgeAt != null && p.Shown!.G.Mix!.Mine, 20); var k = p.Shown!.G.Mix!; Check("la version gardée sera jouée", k.Mine && Math.Abs(k.From - m2.From) < 480 && Math.Abs(k.To - m2.To) < 480 && k.Beats == 64); Check("enregistrée", st.M.Touches.Count == 1 && p.Kept(a.t, b.t) != null); await Task.Delay(500); Shot("vue-gardee"); Check("bouton pour revenir en arrière", Btn("Revenir au choix de Hibiki") != null);
                var json = System.Text.Json.JsonSerializer.Serialize(st.M); var back = System.Text.Json.JsonSerializer.Deserialize<Store.Model>(json)!; Check("relue à l'identique", back.Touches.Values.Single() == st.M.Touches.Values.Single());
                p.Seek(p.BridgeAt!.Value - 3); await Until(() => p.Index == 1, 15); await Task.Delay(4000); Check("la vue suit le passage en cours", p.Shown is { } live && live.A == a.t && V().Now?.A == a.t); Shot("vue-en-direct"); double q0 = Player.Clock(p.Engine, p.Shown!.G) ?? -9; await Task.Delay(2000); double q1 = Player.Clock(p.Engine, p.Shown!.G) ?? -9; Check("la ligne suit la musique", Math.Abs(q1 - q0 - 2) < .4);
                p.Play(new List<Track> { a.t, b.t }, 0, false); await Until(() => p.BridgeAt != null, 20); Check("toujours là la fois suivante", p.Shown?.G.Mix?.Mine == true); await Until(() => Btn("Revenir au choix de Hibiki") != null, 8); if (Btn("Revenir au choix de Hibiki") is { } undo) Click(undo); await Task.Delay(300); await Until(() => p.BridgeAt != null, 20); Check("retour au choix de Hibiki", st.M.Touches.Count == 0 && p.Shown?.G.Mix?.Mine == false); await Task.Delay(800);
                foreach (var g in new[] { "Coupe franche", "Écho", "Boucle", "Freinage", "Filtre" }) { await Hit(g); await Until(() => !V().Busy, 20); await Task.Delay(200); Check($"geste {g}", V().Now!.G.Pcm.Length > 0 && Player.Name(V().Now!.G.Style) == g); if (g is "Boucle" or "Filtre") Shot("vue-" + g); }
                await Hit("Annuler"); await Task.Delay(900); Check("annuler", !V().Dirty);
                foreach (var m0 in new[] { Moves.Cut, Moves.Echo, Moves.Roll, Moves.Brake, Moves.Filter, Moves.Mix }) p.SetDjMove(m0, false); await Until(() => p.Settled, 15); p.Play(new List<Track> { a.t, b.t }, 0, false); await Until(() => Btn("Créer un enchaînement")?.IsVisible == true, 20); await Task.Delay(300); bool offer = Btn("Créer un enchaînement")?.IsVisible == true; if (offer) await Hit("Créer un enchaînement"); await Until(() => V().Now != null, 15); Check("créer un enchaînement sans proposition", offer && V().Now != null && V().Dirty); st.Settings.DjMoves = 63; w.ToggleQueue(); await Task.Delay(900); Shot("vue-avec-file"); return;
            }
            if (Environment.GetCommandLineArgs().Contains("dj"))
            {
                // Hors ligne, avec les seuls titres du cache : la suite doit être choisie, calée, et reprendre la main à l'utilisateur.
                var songs = st.M.History.Where(t => p.Cache.OnDisk(t.Id)).DistinctBy(t => t.Id).Take(14).ToList(); st.Settings.Autoplay = false; st.Settings.Repeat = 0; st.Settings.Shuffle = false; Line($"{songs.Count} titres sur le disque"); // On part d'un titre qui a au moins un passage calé avec les suivants, sinon le test dépendrait du hasard.
                var ends = new List<(Track t, TrackData d, DjInfo i)>(); foreach (var t in songs) if (await p.Cache.Edges(t) is { } e) ends.Add((t, await p.Cache.Open(t), e));
                var start = await Task.Run(() => ends.Take(8).FirstOrDefault(a => ends.Any(b => b.t != a.t && Dj.Join(a.d, b.d, Dj.Places(a.i, b.i), 1, 1) != null))); Check("un passage possible existe", start.t != null); if (start.t != null) { songs.Remove(start.t); songs.Insert(0, start.t); }
                p.Play(songs, 0, false); w.ToggleQueue(); await Until(() => !p.Loading && p.Engine.Position > .5, 15);
                var first = p.Queue[1]; var c = Stopwatch.StartNew(); p.SetDj(true); await Until(() => p.Queue.Skip(1).Take(10).Count(t => p.Fit(t) != null) >= 8 && p.BridgeAt != null || c.Elapsed.TotalSeconds > 40, 45); await Task.Delay(1200); Line($"comparaison en {c.Elapsed.TotalSeconds:0.0} s : " + string.Join(", ", p.Queue.Skip(1).Take(10).Select(t => $"{t.Title} {p.Fit(t)}"))); Shot("dj-file");
                Check("le meilleur passe en premier", p.Queue.Skip(1).Take(10).Max(t => p.Fit(t) ?? 0) - (p.Fit(p.Queue[1]) ?? 0) <= 20); Check("passage préparé", p.BridgeAt != null);
                if (p.BridgeAt is { } cue) { var next = p.Queue[1]; p.Seek(cue - 6); await Task.Delay(2500); Check("le passage survit à un saut", p.BridgeAt == cue); await Until(() => p.Index == 1, 12); Check("enchaînement au bon moment, sur le bon titre", p.Current == next && p.Engine.Current?.Id == next.Id); double a = p.Position; await Task.Delay(3000); Line($"position {a:0.0} puis {p.Position:0.0}"); Check("le titre suivant avance normalement", Math.Abs(p.Position - a - 3) < .5); }
                await Until(() => p.BridgeAt != null, 20); Line($"geste suivant : {p.NextMove} à {p.BridgeAt:0}"); Check("le geste change", p.BridgeAt != null && (p.NextMove != p.LastMove)); int here = p.Index;
                p.SetDjWhere(2); await Until(() => p.BridgeAt != null, 15); Line($"passage court à {p.BridgeAt:0} sur {p.Duration:0} s"); if (p.BridgeAt is { } passed) { p.Seek(Math.Min(passed + 4, p.Duration - 50)); await Task.Delay(800); Check("avancer plus loin ne coupe pas le titre", p.Index == here); await Until(() => p.BridgeAt is { } z && z > p.Position, 20); Check("un nouveau passage est trouvé plus loin", p.BridgeAt is { } n && n > passed); } p.SetDjWhere(1); await Until(() => p.BridgeAt != null, 15);
                Shot("dj-lecture"); var wait = Stopwatch.StartNew(); var then = p.Queue[p.Index + 1]; p.MixNow(); Check("le bouton répond", p.Mixing); await Until(() => p.Index == here + 1, 15); Line($"enchaîné en {wait.Elapsed.TotalSeconds:0.0} s, geste {p.LastMove}"); Check("enchaîner maintenant", p.Index == here + 1 && p.Current == then && p.LastMove != Moves.None && !p.Mixing); double b0 = p.Position; await Task.Delay(2500); Check("la suite joue après le geste", Math.Abs(p.Position - b0 - 2.5) < .5);
                foreach (var one in new[] { Moves.Cut, Moves.Echo, Moves.Roll, Moves.Brake, Moves.Filter, Moves.Mix }) { foreach (var m in new[] { Moves.Cut, Moves.Echo, Moves.Roll, Moves.Brake, Moves.Filter, Moves.Mix }) p.SetDjMove(m, m == one); await Until(() => p.BridgeAt != null, 12); Line($"   seulement {one} : {p.NextMove}"); Check($"réglage {one} respecté", p.NextMove == one || p.NextMove == null && one is Moves.Mix or Moves.Filter); }
                foreach (var m in new[] { Moves.Cut, Moves.Echo, Moves.Roll, Moves.Brake, Moves.Filter }) p.SetDjMove(m, true); Click((System.Windows.Controls.Primitives.ButtonBase)w.NavBottom.Children[1]); await Task.Delay(900); Find<System.Windows.Controls.TextBlock>(w.Host, t => t.Text == "DJ : gestes")?.BringIntoView(new Rect(0, 0, 10, 260)); await Task.Delay(600); Shot("dj-reglages"); p.SetDjWhere(2); await Until(() => p.BridgeAt != null, 15); Line($"courts extraits : sortie à {p.BridgeAt:0} s"); Check("courts extraits", p.BridgeAt - p.Position is > 0 and < 170);
                await Task.Delay(1500); var mine = p.Queue[^1]; p.Move(p.Queue.Count - 1, p.Index + 1); await Task.Delay(4000); Check("un titre placé en tête par l'utilisateur y reste", p.Queue[p.Index + 1] == mine);
                p.SetDj(false); await Task.Delay(1500); Check("arrêt du mode : plus de notes ni de passage", p.BridgeAt == null && p.Queue.All(t => p.Fit(t) == null)); int i0 = p.Index; p.Seek(p.Duration - 9); await Until(() => p.Index == i0 + 1, 12); Check("fondu normal après l'arrêt", p.Index == i0 + 1); return;
            }
            if (Environment.GetCommandLineArgs().Contains("relecture"))
            {
                // Bugs trouvés en relecture, rejoués dans la vraie interface.
                var near = (await YtMusic.Radio("wU26xVT_vBU")).Take(8).ToList(); string? Page() => ((PageView?)typeof(MainWindow).GetField("_page", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(w))?.Key;
                w.PlayCard(new Card { Kind = CardKind.Playlist, Id = "VLPL4fGSI1pDJn6O1LS0XSdF3RyO0Rq_LDeI", Title = "lente" }); p.Play(near, 2, false); await Task.Delay(4000); Check("playlist lente : ne remplace pas un choix plus récent", p.Current?.Id == near[2].Id && p.Queue.Count == 8);
                await Until(() => !p.Loading, 15); var wave = w.Wave; var drag = typeof(WaveBar).GetField("_drag", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!; drag.SetValue(wave, 300.0); p.Next(); Check("changement de titre pendant un glissement sur la barre : geste annulé", !wave.Dragging);
                await Until(() => !p.Loading, 15); p.Seek(70); await Until(() => p.Position > 70, 15); p.Pause(); p.SaveQueue(); var again = new Player(st, new StreamCache(), new Hibiki.Audio.Engine(true), w.Dispatcher); again.Toggle(); bool load = again.Loading; again.SaveQueue(); Check($"fermer pendant la reprise : position gardée ({st.M.Position:0} s)", load && st.M.Position > 69); again.Pause(); await Until(() => !again.Loading, 15); again.Engine.Dispose(); p.Cache.InUse = id => p.Engine.Uses(id) || p.Current?.Id == id; p.SaveQueue();
                w.Query("vhs"); w.SearchText.Text = "vhs cassette"; await Task.Delay(100); Menu(3); await Task.Delay(1500); bool stay = Page() == "library"; w.BackBtn.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Check("quitter la recherche : elle ne revient pas toute seule", stay); Check("revenir à la recherche : les résultats s'affichent", Page() == "search" && await Until(() => Find<System.Windows.Controls.TextBlock>(w.Host, t => t.Text == "Titres") != null, 12));
                p.PlayRadio(near[6].Mine()); Check($"radio lancée à la main : au moins 12 titres", await Until(() => p.Queue.Count >= 12, 12)); Line($"   {p.Queue.Count} titres");
                st.Settings.Autoplay = false; p.Play(new[] { new Track { Id = "aaaaaaaaaaa", Title = "" }, near[0].Mine() }, 0, false); await Task.Delay(50); p.Pause(); await Until(() => p.Index == 1 && !p.Loading, 40); double still = p.Position; await Task.Delay(700); Check("titre indisponible pendant une pause : la pause tient", p.Index == 1 && !p.WantPlay && !p.Engine.Playing && p.Position == still); p.Resume(); Check("puis la lecture reprend", await Until(() => p.Position > still + .5, 5));
                var gone0 = new Track { Id = "4NRXx6U8ABQ", Title = "Blinding Lights", Artist = "The Weeknd", Seconds = 200 }; p.Enqueue(gone0); int far = p.Queue.FindIndex(x => x.Id == gone0.Id); await Until(() => p.Cache.OnDisk(p.Current!.Id), 15); p.Cache.Trim(0); var own = new Playlist { Name = "à supprimer", Tracks = near.Take(1).ToList() }; st.M.Playlists.Add(own); st.M.Synced.Add(own.Id); o.SetMode(true); var now0 = p.Current;
                p.JumpTo(far); Check("titre non téléchargé refusé depuis la file", p.Cache.OnDisk(gone0.Id) || p.Current == now0);
                Menu(0); await Task.Delay(500); bool shown = Find<CardView>(w.Host, c => c.DataContext is Card { Own: { } x } && x == own || (c.ActualWidth > 0 && Find<System.Windows.Controls.TextBlock>(c, t => t.Text == own.Name) != null)) != null; w.DeleteList(own); await Task.Delay(400); bool left = Find<System.Windows.Controls.TextBlock>(w.Host, t => t.Text == own.Name) != null; Check("accueil hors ligne : la playlist supprimée disparaît", shown && !left); o.SetMode(false);
                return;
            }
            var found = (await YtMusic.Radio("wU26xVT_vBU")).Take(8).ToList();
            var l = new Playlist { Name = "Soirée", Note = "Pour les vendredis soir", Tracks = found.ToList() }; st.M.Playlists.Add(l); st.Save(true);
            var other = new Playlist { Name = "Petite liste", Tracks = (await YtMusic.Radio("4NRXx6U8ABQ")).Where(t => t.Seconds < 260).Take(3).ToList() }; st.M.Playlists.Add(other); st.Save(true);
            p.Play(l.Tracks, 1, false); w.GoList(l); await Task.Delay(1600); Shot("a-playlist");
            var ids = l.Tracks.Select(t => t.Id).ToList(); w.MoveIn(l, 0, 3); Check("déplacer un titre", l.Tracks[3].Id == ids[0] && l.Tracks.Count == 8);
            var gone = l.Tracks[2]; w.RemoveFrom(l, gone, 2); bool less = l.Tracks.Count == 7; await Task.Delay(250); Shot("b-retrait"); Click(w.ToastBtn); Check("retirer puis annuler", less && l.Tracks[2].Id == gone.Id && l.Tracks.Count == 8);
            w.DeleteList(other); bool no = !st.M.Playlists.Contains(other); await Task.Delay(100); Click(w.ToastBtn); Check("supprimer une playlist puis annuler", no && st.M.Playlists.Contains(other));
            var filter = Find<System.Windows.Controls.TextBox>(w.Host, _ => true); w.GoList(l); await Task.Delay(400); filter = Find<System.Windows.Controls.TextBox>(w.Host, _ => true); if (filter != null) { filter.Text = found[2].Title.Split(' ')[0]; await Task.Delay(500); Shot("c-filtre"); } Check("champ de filtre présent", filter != null);
            w.EditList(l); await Task.Delay(700); Shot("d-modifier"); w.Modal.Children.Clear(); w.Modal.Visibility = Visibility.Collapsed;
            o.ToggleList(other.Id); await Task.Delay(300); Menu(5); await Task.Delay(700); Shot("e-telechargement");
            bool done = await Until(() => !o.Working, 40); Check($"téléchargement de {other.Tracks.Count} titres", done && other.Tracks.All(t => o.Of(t.Id) == Saved.Yes && p.Cache.OnDisk(t.Id))); await Task.Delay(500); Shot("f-telecharges");
            Check("toujours là après redémarrage", other.Tracks.All(t => new Offline(st, new StreamCache(), w.Dispatcher).Of(t.Id) == Saved.Yes));
            p.Cache.Trim(0); o.SetMode(true); await Task.Delay(900); Shot("g-accueil-hors-ligne");
            p.Play(l.Tracks, 3, false); await Task.Delay(300); Check("titre absent refusé hors ligne", p.Current?.Id != l.Tracks[3].Id || p.Cache.OnDisk(l.Tracks[3].Id));
            p.Play(other.Tracks, 0, false); Check("lecture hors ligne", await Until(() => !p.Loading && p.Engine.Position > .05, 5) && p.Current!.Id == other.Tracks[0].Id);
            p.Next(); Check("suivant hors ligne", await Until(() => !p.Loading && p.Current!.Id == other.Tracks[1].Id && p.Engine.Position > .05, 5)); w.GoList(l); await Task.Delay(600); Shot("h-playlist-hors-ligne");
            w.Query(other.Tracks[1].Title); await Task.Delay(900); Shot("i-recherche-hors-ligne"); o.SetMode(false);
            await w.Import("https://open.spotify.com/album/4m2880jivSbbyEGAKfITCa"); var im = st.M.Playlists[0]; Check($"import Spotify « {im.Name} » {im.Tracks.Count} titres", im.Tracks.Count >= 11); await Task.Delay(900); Shot("j-import");
            Menu(2); await Task.Delay(3500); Shot("k-explorer"); w.GoMood("Gaming", "gaming music"); await Task.Delay(2800); Shot("l-ambiance");
            w.Query("vhs"); var sw = Stopwatch.StartNew(); bool seen = await Until(() => Find<System.Windows.Controls.TextBlock>(w.Host, t => t.Text == "Titres") != null, 15); Check($"recherche en {sw.ElapsedMilliseconds} ms", seen); await Task.Delay(3000); Shot("o-recherche");
            Menu(3); await Task.Delay(1100); var card = Find<CardView>(w.Host, c => c.ActualWidth > 0); card?.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseEnterEvent }); await Task.Delay(600); Shot("m-bibliotheque");
            p.SetSleep(.03); bool armed = p.SleepAt != null; await Task.Delay(2600); Check("minuterie", armed && !p.WantPlay && p.SleepAt == null); p.Toggle(); await Task.Delay(300);
            p.SetSleep(-1); int at = p.Index; var cur = p.Current; p.Seek(p.Duration - 2); await Until(() => !p.WantPlay, 8); Check("arrêt à la fin du titre", !p.WantPlay && p.Current == cur && !p.StopAfterTrack); p.Toggle();
            w.OpenMini(); await Task.Delay(1200); var mini = w.MiniWindow; Check("mini-lecteur", mini != null && !w.IsVisible); if (mini != null) { Shot("n-mini", mini.Root); mini.Close(); } await Task.Delay(300); Check("retour du mini-lecteur", w.IsVisible && w.MiniWindow == null);
            o.ToggleList(other.Id); await Task.Delay(300); Check("suppression des téléchargements", other.Tracks.All(t => o.Of(t.Id) == Saved.No) && !Directory.EnumerateFiles(p.Cache.OfflineDir, "*.webm").Any());
        }
    }

    static T? Find<T>(DependencyObject o, Func<T, bool> ok) where T : DependencyObject
    {
        for (int i = VisualTreeHelper.GetChildrenCount(o) - 1; i >= 0; i--) { var c = VisualTreeHelper.GetChild(o, i); if (c is T t && ok(t)) return t; if (Find(c, ok) is { } r) return r; }
        return null;
    }
}
