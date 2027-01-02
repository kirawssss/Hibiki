using System; using System.Diagnostics; using System.IO; using System.IO.Compression; using System.Linq; using System.Reflection; using System.Text; using System.Threading;
using Hibiki.Audio; using Hibiki.Core;

/// <summary>Effets (basses, vitesse, réverbération) mesurés sur des sons purs, et lecture des fichiers d'import.</summary>
static class FxTest
{
    const BindingFlags In = BindingFlags.NonPublic | BindingFlags.Instance; delegate void Pass(Span<float> s); static int bad;
    static void Ok(bool c, string m) { if (!c) bad++; Console.WriteLine((c ? "ok    " : "ECHEC ") + m); }
    static Pass Of(Engine e, string n) => (Pass)Delegate.CreateDelegate(typeof(Pass), e, typeof(Engine).GetMethod(n, In)!);
    static double Amp(float[] s, int from, double hz) { double a = 0, b = 0; int n = s.Length / 2 - from; for (int i = 0; i < n; i++) { double w = .5 - .5 * Math.Cos(2 * Math.PI * i / n), t = 2 * Math.PI * hz * i / 48000; a += s[(from + i) * 2] * w * Math.Cos(t); b += s[(from + i) * 2] * w * Math.Sin(t); } return 4 * Math.Sqrt(a * a + b * b) / n; }
    static float[] Tone(double sec, params (double hz, double amp)[] l) { var s = new float[(int)(sec * 48000) * 2]; for (int i = 0; i < s.Length / 2; i++) { double v = 0; foreach (var (h, a) in l) v += a * Math.Sin(2 * Math.PI * h * i / 48000); s[i * 2] = s[i * 2 + 1] = (float)v; } return s; }

    /// <summary>Un moteur qui joue un son pur à la place d'un morceau.</summary>
    static Engine Fake(double hz, double sec)
    {
        var e = new Engine(true) { Crossfade = 0, Volume = 1 }; var t = typeof(Engine).GetNestedType("Deck", BindingFlags.NonPublic)!; var d = Activator.CreateInstance(t, new TrackData("x", 10), null)!; var buf = (float[])t.GetField("Buf")!.GetValue(d)!; int n = Math.Min((int)(sec * 48000), buf.Length / 2);
        for (int i = 0; i < n; i++) buf[i * 2] = buf[i * 2 + 1] = (float)(.5 * Math.Sin(2 * Math.PI * hz * i / 48000)); t.GetField("Count")!.SetValue(d, n); typeof(Engine).GetField("_volNow", In)!.SetValue(e, 1f); typeof(Engine).GetField("_cur", In)!.SetValue(e, d); e.Resume(); return e;
    }

    public static int Run(string? song)
    {
        double before = 0, peak = 0; foreach (var x in new[] { .1, .25, .5, 1, 1.5, 2, 3 })
        {
            using var e = new Engine(true); e.SetFx(x, 1, 0); var s = Tone(2, (55, .1), (2000, .05)); Of(e, "Boost")(s); double low = 20 * Math.Log10(Amp(s, 48000, 55) / .1), mid = 20 * Math.Log10(Amp(s, 48000, 2000) / .05), third = Amp(s, 48000, 165) / Amp(s, 48000, 55); float top = s.Max(Math.Abs); peak = Math.Max(peak, top);
            Console.WriteLine($"      basses {x * 100:0} % : graves {low:+0.0;-0.0} dB, voix {mid:+0.0;-0.0} dB, distorsion {third * 100:0.0} %, crête {top:0.00}"); if (x <= 1) Ok(low - mid > before, "les graves montent"); before = low - mid; if (x <= .5) Ok(third < .03, "propre à faible dose"); if (x == 3) Ok(third > .25, "saturation franche à l'extrême");
        }
        Ok(peak <= 1.0001, $"jamais au-dessus du maximum ({peak:0.000})");
        { using var e = new Engine(true); var s = Tone(.5, (55, .1)); var was = (float[])s.Clone(); Of(e, "Boost")(s); Of(e, "Room")(s); Ok(s.SequenceEqual(was), "tout coupé : le son ne change pas du tout"); e.SetFx(3, 1, 1); s = Tone(1, (55, .2)); Of(e, "Boost")(s); Of(e, "Room")(s); e.SetFx(0, 1, 0); for (int i = 0; i < 4; i++) { s = Tone(1, (55, .2)); Of(e, "Boost")(s); Of(e, "Room")(s); } Ok(s.SequenceEqual(Tone(1, (55, .2))), "et revient exactement à l'original"); }
        foreach (var v in new[] { .5, .82, 1, 1.2, 1.35, 2 })
        {
            using var e = Fake(1000, 2); e.SetFx(0, v, 0); var warm = new float[960]; for (int i = 0; i < 40; i++) e.Mix(warm); double p0 = e.Position; var s = new float[9600 * 2]; e.Mix(s); double ran = (e.Position - p0) / .2, good = Amp(s, 0, 1000 * v); double all = Math.Sqrt(s.Where((_, i) => i % 2 == 0).Average(q => (double)q * q) * 2);
            Ok(Math.Abs(ran - v) < .01, $"vitesse ×{v} : avance de {ran:0.000}"); Ok(Math.Abs(good / .3 - 1) < .03 && Math.Abs(all / .3 - 1) < .02, $"   hauteur ×{v}, niveau {good / .3:0.000}, total {all / .3:0.000}");
        }
        { using var e = Fake(15000, 2); e.SetFx(0, 2, 0); var s = new float[960]; for (int i = 0; i < 40; i++) e.Mix(s); s = new float[9600]; e.Mix(s); Ok(s.Max(Math.Abs) < .01, $"en accéléré, pas de sifflement ajouté ({s.Max(Math.Abs):0.0000})"); }
        { using var e = new Engine(true); e.SetFx(0, 1, .55); var noise = new Random(1); var s = new float[48000 * 2 * 4]; for (int i = 0; i < 48000 * 2; i++) { double a = .35 * (noise.NextDouble() - .5) + .1 * Math.Sin(2 * Math.PI * 440 * i / 48000); s[i * 2] = s[i * 2 + 1] = (float)a; } Of(e, "Room")(s); double R(double t) => Math.Sqrt(s.Skip((int)(t * 96000)).Take(9600).Average(q => (double)q * q)); double r1 = R(1.5), r2 = R(2.1), r3 = R(3.8); Console.WriteLine($"      réverb : pendant {r1:0.000}, juste après {r2:0.0000}, 1,8 s après {r3:0.00000}"); Ok(r2 > r1 * .05 && r2 < r1 && r3 < r2 * .5 && r1 is > .08 and < .25, "la réverbération résonne puis s'éteint"); }
        if (song != null)
        {
            var d = DjTest.Load(song); using var e = new Engine(true) { Volume = 1, Crossfade = 0 }; e.Play(d, 30, 0).Wait(); e.SetFx(3, 1.35, 1); var s = new float[960]; var c = Stopwatch.StartNew(); double cpu = 0; float top = 0; int nan = 0, dry = 0; for (int i = 0; i < 3000; i++) { c.Restart(); e.Mix(s); cpu += c.Elapsed.TotalMilliseconds; foreach (var x in s) { top = Math.Max(top, Math.Abs(x)); if (!float.IsFinite(x)) nan++; } if (e.Starving) dry++; if (i % 6 == 0) Thread.Sleep(1); } Ok(nan == 0 && top <= 1, $"vrai titre, tout à fond : crête {top:0.00}, {cpu / 300:0.0} % d'un cœur, trous {dry}");
            // Les curseurs bougés pendant la lecture ne doivent pas faire craquer le son pur.
            using var g = Fake(200, 2); float worst = 0, last = 0; var rng = new Random(4); for (int i = 0; i < 80; i++) { g.SetFx(0, .8 + rng.NextDouble() * .5, 0); g.Mix(s); for (int k = 0; k < s.Length; k += 2) { if (i > 20) worst = Math.Max(worst, Math.Abs(s[k] - last)); last = s[k]; } } Ok(worst < .3 * 2 * Math.PI * 200 * 1.35 / 48000 * 1.05, $"changer de vitesse ne craque pas ({worst:0.0000})");
        }
        Files(); Console.WriteLine(bad == 0 ? "EFFETS ET IMPORT : TOUT EST BON" : bad + " ECHEC(S)"); return bad;
    }

    static void Files()
    {
        static MemoryStream M(string s, bool bom = false) => new((bom ? new byte[] { 0xEF, 0xBB, 0xBF } : Array.Empty<byte>()).Concat(Encoding.UTF8.GetBytes(s)).ToArray());
        string csv = "\"Track URI\",\"Track Name\",\"Album Name\",\"Artist Name(s)\",\"Duration (ms)\"\r\n\"spotify:track:1\",\"Dis, \"\"moi\"\"\",\"Al\nbum\",\"Indila;Autre\",\"213000\"\r\n\"spotify:track:2\",\"Été\",\"B\",\"Tyler, The Creator,Kali Uchis\",\"60500\"\r\n";
        var l = ImportFile.Read("Ma_soirée.csv", M(csv, true)); var p = l.Single(); Ok(p.Name == "Ma soirée" && p.Pending.Count == 2 && p.Pending[0] is { Title: "Dis, \"moi\"", Artist: "Indila, Autre", Seconds: 213 } && p.Pending[1] is { Title: "Été", Artist: "Tyler, The Creator, Kali Uchis", Seconds: 60.5 }, "CSV : guillemets, virgules, accents, durée");
        l = ImportFile.Read("x.csv", M("Track name;Artist name;Playlist name\nA;B;Un\nC;D;Deux\nE;F;Un")); Ok(l.Count == 2 && l[0].Name == "Un" && l[0].Pending.Count == 2, "CSV avec plusieurs playlists");
        string json = "{\"playlists\":[{\"name\":\"Été\",\"items\":[{\"track\":{\"trackName\":\"T\",\"artistName\":\"A\",\"albumName\":\"B\"},\"episode\":null},{\"track\":null,\"episode\":{\"episodeName\":\"pod\"}}]},{\"name\":\"Vide\",\"items\":[]}]}", lib = "{\"tracks\":[{\"artist\":\"A\",\"album\":\"B\",\"track\":\"T1\",\"uri\":\"u\"},{\"artist\":\"A\",\"track\":\"T2\"}],\"albums\":[]}";
        l = ImportFile.Read("Playlist1.json", M(json)); Ok(l.Count == 1 && l[0].Name == "Été" && l[0].Pending.Single().Title == "T", "données Spotify : playlists, sans les podcasts ni les vides");
        using var z = new MemoryStream(); using (var a = new ZipArchive(z, ZipArchiveMode.Create, true)) foreach (var (n, t) in new[] { ("Spotify Account Data/Playlist1.json", json), ("Spotify Account Data/YourLibrary.json", lib), ("Spotify Account Data/Userdata.json", "{\"username\":\"x\"}"), ("lisez.pdf", "rien"), ("liked.csv", csv) }) { using var w = new StreamWriter(a.CreateEntry(n).Open()); w.Write(t); }
        z.Position = 0; l = ImportFile.Read("my_spotify_data.zip", z); Ok(l.Count == 3 && l[1].Name == "Titres aimés Spotify" && l[1].Pending.Count == 2, "ZIP complet : " + string.Join(", ", l.Select(x => x.Name + " " + x.Pending.Count)));
        var big = new StringBuilder("Track Name,Artist Name\n"); for (int i = 0; i < 3000; i++) big.Append($"T{i},A{i}\n"); Ok(ImportFile.Read("gros.csv", M(big.ToString())).Single().Pending.Count == 3000, "3000 titres, sans limite");
        foreach (var (n, t) in new[] { ("a.csv", ""), ("a.csv", "x,y\n1,2"), ("a.json", "{pas du json"), ("a.json", "[1]"), ("a.zip", "pas un zip"), ("a.json", "{\"playlists\":[{\"name\":3,\"items\":{}}]}") }) try { ImportFile.Read(n, M(t)); Ok(false, "mauvais fichier accepté : " + t); } catch (FormatException) { Ok(true, "mauvais fichier refusé"); }
    }
}
