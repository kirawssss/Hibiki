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
        Kinds(song); Steady(song); Files(); Queue(); Console.WriteLine(bad == 0 ? "EFFETS ET IMPORT : TOUT EST BON" : bad + " ECHEC(S)"); return bad;
    }

    /// <summary>Styles de basses : chacun a son caractère, aucun ne dépasse le maximum ni ne claque quand on en change.</summary>
    static void Kinds(string? song)
    {
        var seen = new System.Collections.Generic.List<double[]>(); for (int k = 0; k < Fx.Styles.Count; k++)
        {
            double top = 0, dc = 0; var at = new double[4]; foreach (var x in new[] { .25, 1, 3 })
            {
                using var e = new Engine(true) { BassStyle = k }; e.SetFx(x, 1, 0); var s = Tone(2, (40, .08), (90, .08), (2000, .05)); Of(e, "Boost")(s); top = Math.Max(top, s.Max(Math.Abs)); dc = Math.Max(dc, Math.Abs(s.Skip(96000).Where((_, i) => i % 2 == 0).Average())); double G(double hz, double amp) => 20 * Math.Log10(Amp(s, 48000, hz) / amp);
                double lo = G(40, .08), hi = G(90, .08), mid = G(2000, .05); Console.WriteLine($"      {Fx.Styles[k].name} {x * 100:0} % : 40 Hz {lo:+0.0;-0.0} dB, 90 Hz {hi:+0.0;-0.0} dB, voix {mid:+0.0;-0.0} dB"); if (x == 1) { at[0] = lo; at[1] = hi; at[2] = mid; Ok(Math.Max(lo, hi) > mid + 4 || k == 4, $"{Fx.Styles[k].name} : du grave en plus"); }
            }
            seen.Add(at); Ok(top <= 1.0001 && dc < .02, $"{Fx.Styles[k].name} : crête {top:0.000}, décalage {dc:0.0000}");
        }
        Ok(seen[5][2] > seen[0][2] + 1, $"Remix : la voix reste plus claire que Classique ({seen[5][2]:0.0} contre {seen[0][2]:0.0} dB)");
        Ok(seen[1][0] - seen[1][1] > seen[0][0] - seen[0][1] + 2, "Sub descend plus bas que Classique");
        {
            // Punch : l'attaque ressort plus que la tenue. 808 : plus d'harmoniques paires.
            double Hit(int k) { using var e = new Engine(true) { BassStyle = k }; e.SetFx(.5, 1, 0); var s = new float[48000 * 2 * 2]; for (int i = 0; i < 96000; i++) { double t = i % 24000 / 48000.0; s[i * 2] = s[i * 2 + 1] = (float)(Math.Sin(2 * Math.PI * 60 * t) * (.03 + .1 * Math.Exp(-t * 18))); } Of(e, "Boost")(s); double E(int a, int b) => Math.Sqrt(Enumerable.Range(a, b - a).Average(i => (double)s[i * 2] * s[i * 2])); return E(72000, 75200) / E(88000, 95900); }
            double h0 = Hit(0), h2 = Hit(2); Ok(h2 > h0 * 1.15, $"Punch : attaque {h2:0.00} contre {h0:0.00}");
            double Even(int k) { using var e = new Engine(true) { BassStyle = k }; e.SetFx(1, 1, 0); var s = Tone(2, (50, .15)); Of(e, "Boost")(s); return Amp(s, 48000, 100) / Amp(s, 48000, 50); } double e0 = Even(0), e3 = Even(3); Ok(e3 > e0 + .03, $"808 : harmonique chaude {e3 * 100:0.0} % contre {e0 * 100:0.0} %");
        }
        {
            using var e = new Engine(true); e.SetFx(1, 1, 0); var s = Tone(4, (55, .12)); var boost = Of(e, "Boost"); float worst = 0, last = 0, calm = 0; for (int b = 0; b < 400; b++) { if (b >= 100 && b % 15 == 0) e.BassStyle = b / 15 % Fx.Styles.Count; var part = s.AsSpan(b * 960, 960); boost(part); for (int i = 0; i < 960; i += 2) { float d = Math.Abs(part[i] - last); last = part[i]; if (b > 20 && b < 100) calm = Math.Max(calm, d); else if (b >= 100) worst = Math.Max(worst, d); } } Ok(worst < calm * 4 + .03, $"changer de style sans claquement ({worst:0.000} contre {calm:0.000})");
            long m = GC.GetAllocatedBytesForCurrentThread(); var one = new float[960]; for (int i = 0; i < 50; i++) { e.BassStyle = i % Fx.Styles.Count; boost(one); } Ok(GC.GetAllocatedBytesForCurrentThread() - m < 8000, "sans rien allouer"); Ok(one.All(float.IsFinite), "silence après silence");
        }
        if (song == null) return; var d0 = DjTest.Load(song); for (int k = 0; k < Fx.Styles.Count; k++) { using var e = new Engine(true) { Volume = 1, Crossfade = 0, BassStyle = k }; e.Play(d0, 30, 0).Wait(); e.SetFx(3, 1, 0); var s = new float[960]; double sum = 0, top = 0; for (int i = 0; i < 1000; i++) { while (e.Starving) Thread.Sleep(1); e.Mix(s); foreach (var v in s) { sum += v * v; top = Math.Max(top, Math.Abs(v)); } } Ok(top <= 1 && double.IsFinite(sum), $"{Fx.Styles[k].name} à 300 % sur un vrai morceau : crête {top:0.00}, niveau {10 * Math.Log10(sum / 960000):0.0} dB"); }
    }

    static T Get<T>(Engine e, string n) => (T)typeof(Engine).GetField(n, In)!.GetValue(e)!;
    /// <summary>Défauts trouvés à la relecture de la 2.6.0.</summary>
    static void Steady(string? song)
    {
        {
            using var e = Fake(1000, 3); var s = new float[960]; e.SetFx(0, 1.35, 0); for (int i = 0; i < 40; i++) e.Mix(s); e.SetFx(0, 1, 0); for (int i = 0; i < 120; i++) e.Mix(s);
            double at = Get<double>(e, "_at"); Ok(at == Math.Floor(at) && Get<double>(e, "_stepNow") == 1, "après nightcore, retour au son d'origine exact");
        }
        {
            using var e = Fake(15000, 3); var s = new float[960]; e.SetFx(0, 2, 0); for (int i = 0; i < 40; i++) e.Mix(s); e.SetFx(0, 1, 0); var all = new float[960 * 3]; for (int i = 0; i < 3; i++) { e.Mix(s); s.CopyTo(all, i * 960); } // Au-dessus de ×1,85, un repliement tomberait sous 20 kHz, donc audible : rien ne doit passer. Ensuite il est inaudible, puis les 15 kHz reviennent normalement.
            float top = all.AsSpan(0, 860).ToArray().Max(Math.Abs), later = all.AsSpan(860).ToArray().Max(Math.Abs); Ok(top < .02, $"pas de sifflement pendant le ralentissement ({top:0.000}, puis {later:0.000} ensuite)");
        }
        {
            using var e = Fake(200, 3); var s = new float[7680]; e.SetFx(0, 2, 0); for (int i = 0; i < 6; i++) e.Mix(s); e.SetFx(0, .5, 0); double p0 = e.Position; e.Mix(s); double read = (e.Position - p0) * 48000; Ok(read < 5100, $"lecture en avance maîtrisée ({read:0} au lieu de 7680)");
        }
        {
            using var e = new Engine(true); e.SetFx(0, 1, 1); var s = Tone(1, (440, .3)); Of(e, "Room")(s); var room = Of(e, "Room"); room(s); long m = GC.GetAllocatedBytesForCurrentThread(); room(s); m = GC.GetAllocatedBytesForCurrentThread() - m; Ok(m == 0 && typeof(Engine).GetField("_combs", In)!.GetValue(e) != null, $"réverb prête avant le fil audio ({m} octets réservés)");
            typeof(Engine).GetMethod("Quiet", In)!.Invoke(e, null); s = new float[96000]; Of(e, "Room")(s); Ok(s.Max(Math.Abs) < 1e-6, "la résonance de l'ancien titre ne revient pas après une pause");
        }
        {
            // 11 kHz : coupé à ×2, il doit revenir vite et sans marche quand on repasse à la normale.
            using var e = Fake(11000, 5); var s = new float[960]; e.SetFx(0, 2, 0); for (int i = 0; i < 40; i++) e.Mix(s); e.SetFx(0, 1, 0); var lv = new System.Collections.Generic.List<double>(); for (int i = 0; i < 40; i++) { e.Mix(s); lv.Add(Math.Sqrt(s.Average(q => (double)q * q)) * Math.Sqrt(2) / .3); } Ok(lv[20] > .97, $"les aigus reviennent vite après un ralentissement ({lv[10]:0.00} à 0,1 s, {lv[20]:0.00} à 0,2 s)");
        }
        if (song == null) return;
        {
            var d = DjTest.Load(song); using var e = new Engine(true) { Crossfade = 4, Volume = 0 }; e.SetFx(0, 2, 0); e.Play(d, (d.Analysis?.End / 48000.0 ?? d.Seconds) - 12, 0).Wait(); e.SetNext(d, "b"); var outs = Get<System.Collections.IList>(e, "_out"); var s = new float[960]; Thread.Sleep(200); int began = -1, over = -1; for (int n = 0; n < 3600 && over < 0; n++) { e.Mix(s); if (n % 8 == 0) Thread.Sleep(1); if (began < 0 && outs.Count > 0) began = n; else if (began >= 0 && outs.Count == 0) over = n; if (began >= 0 && n == began + 100) e.SetFx(0, .5, 0); } Ok(over > 0 && Math.Abs((over - began) * .01 - 4) < .3, $"ralentir pendant un fondu ne l'allonge pas : {(over - began) * .01:0.00} s");
        }
        foreach (var v in new[] { .5, 1, 2 })
        {
            var d = DjTest.Load(song); using var e = new Engine(true) { Crossfade = 4, Volume = 0 }; e.SetFx(0, v, 0); e.Play(d, (d.Analysis?.End / 48000.0 ?? d.Seconds) - 12, 0).Wait(); e.SetNext(d, "b"); var outs = Get<System.Collections.IList>(e, "_out"); var s = new float[960]; Thread.Sleep(200); int n = 0, began = -1, over = -1; for (; n < 3600 && over < 0; n++) { e.Mix(s); if (n % 8 == 0) Thread.Sleep(1); if (began < 0 && outs.Count > 0) began = n; else if (began >= 0 && outs.Count == 0) over = n; }
            Ok(over > 0 && Math.Abs((over - began) * .01 - 4) < .15, $"fondu de 4 s à ×{v} : {(over - began) * .01:0.00} s (titre de {d.Seconds:0} s)"); if (v == 1) Ok(Get<float>(e, "_volNow") == 0, "volume à zéro : vraiment zéro");
        }
    }

    static void Queue()
    {
        var was = Store.Dir; Store.Dir = Path.Combine(Path.GetTempPath(), "hibiki-file-" + Guid.NewGuid().ToString("N")); var pace = Importer.Pace; Importer.Pace = TimeSpan.Zero;
        try
        {
            var st = new Store(); Playlist L(string n, int k) { var l = new Playlist { Name = n }; for (int i = 0; i < k; i++) l.Pending.Add(new(n + i, "x", 0)); return l; } int live = 0, most = 0; var order = new System.Collections.Generic.List<string>();
            var q = new ImportQueue(st) { Find = async (w, _) => { most = Math.Max(most, Interlocked.Increment(ref live)); await System.Threading.Tasks.Task.Delay(15); Interlocked.Decrement(ref live); lock (order) order.Add(w.Title); if (w.Title == "A2") throw new ArgumentException("titre abîmé"); return new Track { Id = w.Title, Title = w.Title }; } };
            var a = L("A", 5); var b = L("B", 4); st.M.Playlists.Add(a); var run = q.Run(a); Thread.Sleep(20); st.M.Playlists.Insert(0, b); q.Run(b).Wait(); q.Run(a).Wait(); Ok(!run.IsCompleted, "un deuxième import n'arrête pas le premier"); run.Wait();
            Ok(most == 1 && a.Tracks.Count == 4 && a.Missing.Count == 1 && b.Tracks.Count == 4 && order.Distinct().Count() == 9 && order.Count == 9 && !q.Busy, $"deux imports à la suite, aucun titre perdu ({a.Tracks.Count + a.Missing.Count + b.Tracks.Count} sur 9)");
            order.Clear(); var x1 = L("X", 3); var x2 = L("Y", 3); var x3 = L("Z", 3); st.M.Playlists.Insert(0, x1); var r0 = q.Add(new[] { x1 }); st.M.Playlists.Insert(0, x2); q.Add(new[] { x2 }).Wait(); st.M.Playlists.Insert(0, x3); q.Add(new[] { x3 }).Wait(); r0.Wait(); Ok(string.Concat(order.Select(t => t[0])) == "XXXYYYZZZ", "imports traités dans l'ordre d'arrivée");
            int left = 3; q.Find = (w, _) => left-- > 0 ? System.Threading.Tasks.Task.FromResult<Track?>(new Track { Id = w.Title, Title = w.Title }) : throw new IOException("coupure"); var c = L("C", 5); var d = L("D", 2); st.M.Playlists.AddRange(new[] { c, d }); q.Run(c).Wait(); Ok(c.Pending.Count == 2 && d.Pending.Count == 2 && !q.Busy, "coupure : le reste est gardé"); left = 99; q.Run(c).Wait(); Ok(c.Tracks.Count == 5 && d.Tracks.Count == 2, "une reprise termine toutes les playlists en attente"); Thread.Sleep(900); st.Flush();
        }
        finally { Importer.Pace = pace; try { Directory.Delete(Store.Dir, true); } catch { } Store.Dir = was; }
        Ok(Importer.Links("https://a\n https://b  https://a\r\nhttps://c").Count == 3, "plusieurs liens collés");
        var many = string.Join(",", Enumerable.Range(0, 1200).Select(i => "{\"name\":\"v\",\"items\":[]}")); Ok(ImportFile.Read("p.json", new MemoryStream(Encoding.UTF8.GetBytes("{\"playlists\":[" + many + ",{\"name\":\"ok\",\"items\":[{\"track\":{\"trackName\":\"T\",\"artistName\":\"A\"}}]}]}"))).Count == 1, "les playlists vides ne comptent pas");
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
        var odd = ImportFile.Read("o.csv", M("Track Name,Artist Name,Duration (ms)\rA,X,1e309\r" + new string('a', 199) + "😀,X,-5\r")).Single(); Ok(odd.Pending.Count == 2 && odd.Pending[0].Seconds == 0 && System.Text.Json.JsonSerializer.Serialize(odd).Length > 0, "durée impossible ignorée, vieux retours à la ligne"); Importer.Plain(odd.Pending[1].Title); Ok(odd.Pending[1].Title.Length == 199, "emoji jamais coupé en deux");
        using var y = new MemoryStream(); using (var a = new ZipArchive(y, ZipArchiveMode.Create, true)) foreach (var (n, t) in new[] { ("a.csv", csv), ("b.json", "{cassé"), ("c.csv", "Track Name,Artist Name\n\"A,B\nC,D") }) { using var w = new StreamWriter(a.CreateEntry(n).Open()); w.Write(t); }
        y.Position = 0; Ok(ImportFile.Read("z.zip", y, out int bad2).Count == 1 && bad2 == 2, "archive en partie abîmée : c'est signalé"); var bomb = new StringBuilder("Track Name,Artist Name,Playlist Name\n"); for (int i = 0; i < 300000; i++) bomb.Append($"a,b,{i}\n"); long mem = GC.GetTotalMemory(true); try { ImportFile.Read("b.csv", M(bomb.ToString())); Ok(false, "fichier piégé accepté"); } catch (FormatException) { Ok(true, "fichier piégé refusé"); } try { ImportFile.Read("q.csv", M("Track Name,Artist Name\nA,B\n\"C,D\nE,F")); Ok(false, "guillemet ouvert accepté"); } catch (FormatException e) { Ok(e.Message.Contains("ligne 3"), e.Message); }
        var big = new StringBuilder("Track Name,Artist Name\n"); for (int i = 0; i < 3000; i++) big.Append($"T{i},A{i}\n"); Ok(ImportFile.Read("gros.csv", M(big.ToString())).Single().Pending.Count == 3000, "3000 titres, sans limite");
        foreach (var (n, t) in new[] { ("a.csv", ""), ("a.csv", "x,y\n1,2"), ("a.json", "{pas du json"), ("a.json", "[1]"), ("a.zip", "pas un zip"), ("a.json", "{\"playlists\":[{\"name\":3,\"items\":{}}]}") }) try { ImportFile.Read(n, M(t)); Ok(false, "mauvais fichier accepté : " + t); } catch (FormatException) { Ok(true, "mauvais fichier refusé"); }
    }
}
