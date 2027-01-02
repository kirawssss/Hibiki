using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Threading; using System.Threading.Tasks;
using Hibiki.Core; using Hibiki.Audio;
Store.Dir = Path.Combine(Path.GetTempPath(), "hibiki-tests-" + Environment.ProcessId); if (Directory.Exists(Store.Dir)) Directory.Delete(Store.Dir, true); Directory.CreateDirectory(Store.Dir);
Console.OutputEncoding = System.Text.Encoding.UTF8;
int bad = 0; void Ok(bool c, string m) { if (!c) bad++; Console.WriteLine((c ? "ok    " : "ECHEC ") + m); }
string Show(Track t) => $"{t.Title} | {t.Artist} | {t.Album} | {t.Seconds}s";

if (args.Length > 1 && args[0] == "dj") return DjTest.Run(args[1], args.Length > 2 ? args[2] : null);
if (args.Length > 1 && args[0] == "sections") return SectionsTest.Run(args[1]);
if (args.Contains("effets")) return FxTest.Run(args.Length > 1 ? args[1] : null);
if (args.Contains("biblio")) return SearchTest.Run() + TransferTest.Run();
if (args.Contains("gouts")) return await Gouts.Run();
if (args.Length > 1 && args[0] == "relecture") return await Relecture.Run(args[1]);
var catalog = Task.Run(async () =>
{
    var s = YtMusic.Search("daft punk one more time", YtMusic.Songs); var al = YtMusic.Search("daft punk", YtMusic.Albums); var ar = YtMusic.Search("daft punk", YtMusic.Artists); var pl = YtMusic.Search("daft punk", YtMusic.Playlists); var top = YtMusic.Search("daft punk", null);
    var home = YtMusic.Home(); var charts = YtMusic.Charts(); var radio = YtMusic.Radio("wU26xVT_vBU"); var sug = YtMusic.Suggest("daft p", default);
    var ly = Lyrics.Get(new Track { Id = "x", Title = "One More Time", Artist = "Daft Punk", Seconds = 320 }, default);
    await Task.WhenAll(s, al, ar, pl, top, home, charts, radio, sug);
    Ok(s.Result.tracks.Count > 10 && s.Result.tracks.All(t => t.Artist != "" && t.Seconds > 0), "titres : " + s.Result.tracks.Count + "  " + Show(s.Result.tracks[0]));
    Ok(al.Result.cards.Count(c => c.Kind == CardKind.Album) > 5, "albums : " + al.Result.cards.Count + "  " + al.Result.cards.FirstOrDefault()?.Title + " / " + al.Result.cards.FirstOrDefault()?.Subtitle);
    Ok(ar.Result.cards.Count(c => c.Kind == CardKind.Artist) > 3, "artistes : " + ar.Result.cards.Count); Ok(pl.Result.cards.Count > 5, "playlists : " + pl.Result.cards.Count);
    Ok(top.Result.cards.Count == 1, "meilleur résultat : " + top.Result.cards.FirstOrDefault()?.Title);
    Ok(home.Result.Count >= 3, "accueil : " + string.Join(", ", home.Result.Select(x => $"{x.Title} ({x.Cards.Count})"))); Ok(charts.Result.Count >= 1, "classements : " + string.Join(", ", charts.Result.Select(x => $"{x.Title} ({x.Cards.Count} {x.Cards[0].Kind})")));
    Ok(radio.Result.Count > 30 && radio.Result.All(t => t.Artist != "" && t.Seconds > 0), "radio : " + radio.Result.Count + "  " + Show(radio.Result[1])); Ok(sug.Result.Count > 3, "suggestions : " + string.Join(", ", sug.Result));
    var artist = YtMusic.Open(top.Result.cards[0]); var album = YtMusic.Open(al.Result.cards[0]); var list = YtMusic.Open(new Card { Kind = CardKind.Playlist, Id = "VLPL4fGSI1pDJn6O1LS0XSdF3RyO0Rq_LDeI" }); var mix = YtMusic.Open(pl.Result.cards[0]);
    await Task.WhenAll(artist, album, list, mix);
    Ok(artist.Result.Tracks.Count >= 5 && artist.Result.Shelves.Count > 3, $"artiste : {artist.Result.Title}, {artist.Result.Subtitle}, {artist.Result.Tracks.Count} titres, rangées {string.Join(", ", artist.Result.Shelves.Select(x => x.Title))}");
    Ok(album.Result.Tracks.Count > 0 && album.Result.Tracks.All(t => t.Artist != "" && t.Seconds > 0 && t.Thumb != null), $"album : {album.Result.Title} / {album.Result.Subtitle}, {album.Result.Tracks.Count} titres, {Show(album.Result.Tracks[0])}");
    Ok(list.Result.Tracks.Count > 30, $"playlist : {list.Result.Title}, {list.Result.Tracks.Count}"); Ok(mix.Result.Tracks.Count > 5, $"playlist utilisateur : {mix.Result.Title} / {mix.Result.Subtitle}, {mix.Result.Tracks.Count} titres");
    try { var l = await ly; Ok(l is { Synced: true }, "paroles synchronisées : " + l?.Lines.Count); } catch (Exception e) { Ok(false, "paroles " + e.Message); }
});

var audio = Task.Run(async () =>
{
    var cache = new StreamCache(); var w = Stopwatch.StartNew();
    Track T(string id) => new() { Id = id };
    var a = await cache.Open(T("wU26xVT_vBU")); Ok(true, $"premier son prêt en {w.ElapsedMilliseconds} ms (à froid)");
    w.Restart(); cache.Hint(T("dQw4w9WgXcQ")); await Task.Delay(2500); w.Restart(); var b = await cache.Open(T("dQw4w9WgXcQ")); Ok(w.ElapsedMilliseconds < 600, $"avec préparation au survol : {w.ElapsedMilliseconds} ms");
    w.Restart(); while (a.Analysis == null || b.Analysis == null) { await Task.Delay(20); if (w.ElapsedMilliseconds > 40000) break; }
    Ok(a.Analysis != null && b.Analysis != null, $"analyses après {w.ElapsedMilliseconds} ms : {a.Analysis?.Lufs:0.0} LUFS crête {a.Analysis?.Peak:0.00} début {a.Analysis?.Start / 48000.0:0.00}s fin {a.Analysis?.End / 48000.0:0.00}/{a.Seconds:0.00}s ; {b.Analysis?.Lufs:0.0} LUFS début {b.Analysis?.Start / 48000.0:0.00}s fin {b.Analysis?.End / 48000.0:0.00}/{b.Seconds:0.00}s");
    w.Restart(); var hit = await new StreamCache().Open(T("dQw4w9WgXcQ")); Ok(w.ElapsedMilliseconds < 150, $"depuis le disque : {w.ElapsedMilliseconds} ms");
    w.Restart(); a.Analyse(); Console.WriteLine($"      décodage complet de {a.Seconds:0} s en {w.ElapsedMilliseconds} ms");

    foreach (double fade in new[] { 6.0, 0.0 })
    {
        var e = new Engine(true) { Crossfade = fade, Volume = 1 }; int adv = 0, end = 0; e.Advanced += o => { if ((string?)o == "B") adv++; }; e.Ended += () => end++;
        var buf = new float[960]; var rms = new List<double>(); float jump = 0, lastL = 0;
        void Run(double s) { for (int i = 0; i < s * 100; i++) { int g = 0; while (e.Starving && g++ < 200) Thread.Sleep(1); e.Mix(buf); Thread.Sleep(i % 8 == 0 ? 1 : 0); double q = 0; for (int k = 0; k < 960; k += 2) { q += buf[k] * buf[k]; jump = Math.Max(jump, Math.Abs(buf[k] - lastL)); lastL = buf[k]; } rms.Add(Math.Sqrt(q / 480)); } }
        await e.Play(a, a.Seconds - 20, 0); e.SetNext(b, "B"); Thread.Sleep(50); Run(30); Thread.Sleep(50);
        Ok(adv == 1, $"fondu {fade}s : enchaînement fait une fois");
        int zero = 0, worst = 0; foreach (var r in rms) { zero = r < 1e-5 ? zero + 1 : 0; worst = Math.Max(worst, zero); }
        Console.WriteLine($"      plus long silence {worst * 10} ms, niveaux " + string.Join(" ", rms.Chunk(100).Select(c => c.Average().ToString("0.000"))));
        if (fade > 0) Ok(worst < 20, "aucun trou pendant le fondu");
        Ok(Math.Abs(e.Position - (30 - 20 + (fade > 0 ? fade : 0))) < 5, $"position après enchaînement {e.Position:0.00}s");
        var ok = await e.Seek(100); Run(1); Ok(ok && Math.Abs(e.Position - 101) < 0.05, $"saut à 100 s : {e.Position:0.000}s");
        e.Pause(); Run(0.5); var p0 = e.Position; Run(0.5); Ok(e.Position == p0 && rms[^1] == 0, "pause : position figée et silence");
        await e.Seek(b.Seconds - 1); e.Resume(); Run(3); Thread.Sleep(50); Ok(end == 1, $"fin signalée {end} fois"); Ok(rms.All(r => r < 1), "pas de saturation"); e.Dispose();
    }
    // Téléchargement interrompu : le fichier se lit octet par octet sans erreur.
    var raw = a.Buffer; var slow = new TrackData("lent", raw.Length); raw.CopyTo(slow.Buffer, 0); for (int i = 0; i < raw.Length; i += 7919) slow.Grow(i); slow.Grow(raw.Length);
    Ok(slow.Error == null && slow.Frames == a.Frames, "lecture du fichier par petits morceaux identique"); var junk = new TrackData("x", 5000); junk.Grow(5000); Ok(junk.Error != null, "fichier abîmé détecté : " + junk.Error?.Message);
    try { await cache.Open(T("aaaaaaaaaaa")); Ok(false, "titre inexistant"); } catch (Exception e) { Ok(true, "titre inexistant refusé : " + e.GetType().Name); }
});
var extra = Task.Run(async () =>
{
    var c = new StreamCache(); var t = new Track { Id = "4NRXx6U8ABQ", Title = "Blinding Lights", Artist = "The Weeknd", Seconds = 200 };
    await c.Keep(t); Ok(File.Exists(Path.Combine(c.OfflineDir, t.Id + ".webm")) && File.Exists(Path.Combine(c.OfflineDir, t.Id + ".webm.json")) && !File.Exists(Path.Combine(c.Dir, t.Id + ".webm")), "titre gardé hors ligne avec son analyse");
    c.Trim(0); Ok(c.OnDisk(t.Id), "le nettoyage du cache ne touche pas au hors ligne"); var d = await new StreamCache().Open(t); Ok(d.Complete && d.Error == null, "lecture du fichier hors ligne"); c.Release(t.Id); Ok(!File.Exists(Path.Combine(c.OfflineDir, t.Id + ".webm")) && c.OnDisk(t.Id), "retrait : le fichier retourne au cache");
    int last = 0; var w = Stopwatch.StartNew(); var r = await Importer.Read("https://open.spotify.com/playlist/37i9dQZF1DXcBWIGoYBM5M?si=abc"); int total = r.Pending.Count; Ok(total >= 30, $"liste Spotify « {r.Name} » : {total} titres lus");
    r.Pending = r.Pending.Take(12).ToList(); // un échantillon, pour ne pas surcharger YouTube
    await Importer.Fill(r, () => last++); Ok(r.Tracks.Count >= 10 && last == 12 && r.Pending.Count == 0, $"recherche des titres : {r.Tracks.Count}/12 en {w.ElapsedMilliseconds} ms, manquants : {string.Join(" ; ", r.Missing)}");
    try { await Importer.Read("https://exemple.fr/x"); Ok(false, "mauvais lien"); } catch (FormatException e) { Ok(true, "mauvais lien refusé : " + e.Message); }
    try { var bad = await c.Open(new Track { Id = "8mPQkkYn7Wg" }); Console.WriteLine("      8mPQkkYn7Wg lisible aujourd'hui"); } catch (Exception e) { Console.WriteLine("      8mPQkkYn7Wg seul : " + e.GetType().Name); }
    var alt = await c.Open(new Track { Id = "aaaaaaaaaab", Title = "Blinding Lights", Artist = "The Weeknd", Seconds = 200 }); Ok(Math.Abs(alt.Seconds - 200) < 5, $"vidéo illisible remplacée par le même morceau ({alt.Seconds:0} s)");
    // Égaliseur : un son pur à 1 kHz doit monter de 6 dB (moins la marge de 70 %), les graves non.
    var e2 = new Engine(true) { Crossfade = 0 }; double Level(double[] g) { e2.SetEq(g); var s = new float[9600]; var m = typeof(Engine).GetMethod("Equalize", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!; for (int i = 0; i < 4800; i++) s[i * 2] = s[i * 2 + 1] = .1f * MathF.Sin(2 * MathF.PI * 1000 * i / 48000); var del = (EqCall)Delegate.CreateDelegate(typeof(EqCall), e2, m); del(s); return 20 * Math.Log10(s.Skip(4800).Max() / .1); }
    var up = new double[10]; up[5] = 6; var lowBand = new double[10]; lowBand[0] = 6; double x1 = Level(up), x2 = Level(lowBand); Ok(Math.Abs(x1 - 1.8) < .3 && Math.Abs(x2 + 4.2) < .3, $"égaliseur : {x1:0.0} dB et {x2:0.0} dB"); e2.Dispose();
});
await Task.WhenAll(catalog, audio, extra);
Console.WriteLine(bad == 0 ? "TOUT EST BON" : bad + " ECHEC(S)"); return bad;

delegate void EqCall(Span<float> s);
