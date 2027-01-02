using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Text.Json; using System.Threading.Tasks; using Hibiki.Audio; using Hibiki.Core;
/// <summary>Mode DJ sur de vrais fichiers : tests.exe dj DOSSIER [SORTIE]. Ne modifie pas DOSSIER.</summary>
static class DjTest
{
    public static TrackData Load(string f) { var b = File.ReadAllBytes(f); var d = new TrackData(Path.GetFileNameWithoutExtension(f), b.Length); b.CopyTo(d.Buffer, 0); d.Grow(b.Length); d.Analysis = File.Exists(f + ".json") ? JsonSerializer.Deserialize<Analysis>(File.ReadAllText(f + ".json")) : d.Analyse(); return d; }
    static float Gain(Analysis a) => (float)Math.Min(Math.Pow(10, Math.Clamp(-14 - a.Lufs, -14, 8) / 20), 1 / Math.Max(a.Peak, .05));
    public static int Run(string dir, string? sortie)
    {
        Keys(); if (Environment.GetEnvironmentVariable("DJKEYS") != null) return 0; Made(); var names = new Dictionary<string, string>(); var lib = Path.Combine(dir, "..", "bibliotheque.json");
        if (File.Exists(lib)) foreach (var t in JsonSerializer.Deserialize<Store.Model>(File.ReadAllText(lib))!.History) names[t.Id] = t.Title + " · " + t.Artist;
        var files = Directory.GetFiles(dir, "*.webm").Where(f => new FileInfo(f).Length < 9_000_000).OrderBy(f => f).Skip(int.Parse(Environment.GetEnvironmentVariable("DJS") ?? "0")).Take(sortie == null ? 80 : 160).ToList(); var w = Stopwatch.StartNew(); var info = new System.Collections.Concurrent.ConcurrentDictionary<string, DjInfo>();
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 6 }, f => { var kept = Environment.GetEnvironmentVariable("DJC"); var cf = kept == null ? null : Path.Combine(kept, Path.GetFileName(f) + ".dj" + DjInfo.Current); if (cf != null && File.Exists(cf)) { info[f] = JsonSerializer.Deserialize<DjInfo>(File.ReadAllText(cf))!; return; } var d = Load(f); if (d.Seconds is > 60 and < 600) { info[f] = Dj.Analyse(d, d.Analysis!); if (cf != null) File.WriteAllText(cf, JsonSerializer.Serialize(info[f])); } });
        Console.WriteLine($"{info.Count} morceaux analysés en {w.Elapsed.TotalSeconds:0.0} s ({w.Elapsed.TotalSeconds * 6 / info.Count:0.00} s de calcul chacun)"); string N(string f) => names.GetValueOrDefault(Path.GetFileNameWithoutExtension(f), Path.GetFileNameWithoutExtension(f));
        int agree = 0, both = 0, octave = 0; foreach (var i in info.Values) { if (i.Head.Trust < .3 || i.Tail.Trust < .3) continue; both++; double r = Math.Abs(i.Head.Bpm / i.Tail.Bpm); if (Math.Abs(r - 1) < .01) agree++; else if (Math.Abs(r - 2) < .03 || Math.Abs(r - .5) < .01) octave++; }
        Console.WriteLine($"rythme net au début et à la fin : {both}/{info.Count} ; même tempo aux deux bouts : {agree}, du simple au double : {octave}");
        foreach (var (f, i) in info.OrderBy(x => x.Key).Take(24)) Console.WriteLine($"  {i.Head.Bpm,6:0.00} ({i.Head.Trust:0.00})  {i.Tail.Bpm,6:0.00} ({i.Tail.Trust:0.00})  {N(f)}");
        bool sets = Environment.GetEnvironmentVariable("DJSETS") != null; w.Restart(); var all = (from a in info.Take(sets ? 10 : 9999) from b in info where a.Key != b.Key select (a, b)).AsParallel().WithDegreeOfParallelism(6).Select(p => (a: p.a.Key, b: p.b.Key, m: Dj.Places(p.a.Value, p.b.Value)[0])).ToList();
        Console.WriteLine($"{all.Count} paires en {w.Elapsed.TotalSeconds:0.0} s ; calées : {all.Count(x => x.m.Synced)}"); var s = all.Select(x => x.m.Score).OrderBy(x => x).ToList(); Console.WriteLine("notes aux déciles : " + string.Join(" ", Enumerable.Range(0, 11).Select(k => s[Math.Min(s.Count - 1, k * s.Count / 10)])));
        // Ce qu'aurait le DJ avec dix titres au choix.
        var rng = new Random(1); var pick = info.Keys.Take(sets ? 10 : 9999).Select(a => all.Where(x => x.a == a).OrderBy(_ => rng.Next()).Take(10).MaxBy(x => x.m.Score)).ToList(); Console.WriteLine($"meilleur sur dix : médiane {pick.Select(x => x.m.Score).OrderBy(x => x).ElementAt(pick.Count / 2)}, calés {pick.Count(x => x.m.Synced)}/{pick.Count}");
        string Title(string f) => Taste.TitleKey(N(f).Split(" · ")[0]);
        // Des files au hasard, comme dans le lecteur : on essaie les endroits du mieux au moins bien noté.
        foreach (int size in new[] { 5, 10 })
        {
            var r2 = new Random(7); var queues = info.Keys.OrderBy(_ => r2.Next()).Take(sortie == null ? 80 : 1).Select(q => (q, next: info.Keys.Where(k => k != q && Title(k) != Title(q)).OrderBy(_ => r2.Next()).Take(size).ToList())).ToList();
            var res = queues.AsParallel().WithDegreeOfParallelism(6).Select(z =>
            {
                var da = Load(z.q); int tries = 0;
                foreach (var c in z.next.Select(k => (k, p: Dj.Places(info[z.q], info[k]))).Where(c => c.p[0].Synced || c.p[0].Calm).OrderByDescending(c => c.p[0].Score).Take(8))
                {
                    tries++; var db = Load(c.k); (float[] x, float[] y, int n) h = default; Dj.Heard = (x, y, n) => h = ((float[])x.Clone(), (float[])y.Clone(), n); var j = Dj.Join(da, db, c.p, 1, 1); Dj.Heard = null;
                    if (j is { } g) return (kind: g.m.Calm ? 2 : 1, tries, g.m, j: Judge(h.x!, h.y!, h.n, g.m.Bass, 0), bad: g.m.Calm ? null : new[] { 40 * 48.0, g.m.Bass / 4, g.m.Bass / 3, g.m.Bass / 2 }.Select(s => Judge(h.x!, h.y!, h.n, g.m.Bass, (int)s).ok).ToArray(), name: N(z.q) + " → " + N(c.k));
                }
                return (kind: 0, tries, m: new Blend(0, false, 0, 0, 0, 1, 0, 0), j: (ok: false, a: 0.0, b: 0.0), bad: (bool[]?)null, name: N(z.q));
            }).ToList();
            var k = res.Where(x => x.kind == 1).ToList(); Console.WriteLine($"files de {size} : {k.Count} calés + {res.Count(x => x.kind == 2)} sans batterie / {res.Count}, essais {res.Average(x => x.tries):0.0}, note médiane {k.Select(x => x.m.Score).Order().ElementAtOrDefault(k.Count / 2)}, {k.Count(x => x.j.ok)}/{k.Count} confirmés par le contrôle ; décalages volontaires repérés : " + string.Join(" ", Enumerable.Range(0, 4).Select(q => $"{k.Count(x => !x.bad![q])}/{k.Count}")));
            foreach (var x in res.Where(x => x.kind == 0 || (x.kind == 1 && !x.j.ok))) Console.WriteLine($"   {(x.kind == 0 ? "RIEN" : $"DOUTE {x.j.a:0}/{x.j.b:0} ms, {x.m.Beats} temps, {x.m.Score} %")} {x.name}");
        }
        if (sortie == null) return 0; Directory.CreateDirectory(sortie); var clips = new Dictionary<Moves, (string a, string b, Blend m)>();
        // Des cas ordinaires, pas seulement les meilleurs.
        var good = pick.Where(x => (x.m.Synced || x.m.Calm) && Title(x.a) != Title(x.b)).OrderByDescending(x => x.m.Score).ToList();
        Console.WriteLine("tonalités : " + string.Join(", ", info.OrderBy(i => i.Key).Take(14).Select(i => $"{Title(i.Key)} {i.Value.Key.Code} {i.Value.Bpm:0}")));
        // Une soirée simulée : on enchaîne titre après titre, comme le lecteur, et on regarde la variété et les durées.
        foreach (int where in new[] { 0, 1, 2 })
        {
            var g = new Random(5); string cur = info.Keys.OrderBy(k => k).ElementAt(3); long entered = info[cur].Start; Moves l1 = 0, l2 = 0; var used = new Dictionary<Moves, int>(); var bars = new SortedDictionary<int, int>(); int loops = 0, echoes = 0; double harmony = 0; var played = new List<double>(); var entries = new List<double>(); var seen = new HashSet<string> { cur }; int none = 0; var clock = Stopwatch.StartNew(); int pairs = 0;
            for (int n = 0; n < 30 && seen.Count < info.Count; n++)
            {
                var plan = new Plan(where, Moves.All, entered, l1, l2); var next = info.Keys.OrderBy(k => k).Where(k => !seen.Contains(k) && Title(k) != Title(cur)).OrderBy(_ => g.Next()).Take(10).ToList();
                var c = next.AsParallel().AsOrdered().WithDegreeOfParallelism(6).Select(k => (k, p: Dj.Places(info[cur], info[k], plan))).OrderByDescending(x => x.p[0].Rank).ToList(); pairs += next.Count; (string k, Blend m, Bridge b)? got = null; var da = Load(cur);
                foreach (var x in c.Take(6)) if (Dj.Join(da, Load(x.k), x.p, 1, 1) is { } z) { got = (x.k, z.m, z.g); break; }
                if (next.Count == 0) break;
                if (got is not { } w2) { none++; cur = next[0]; entered = 0; seen.Add(cur); continue; }
                if (!w2.m.Hard) { bars[w2.m.Beats / 4] = bars.GetValueOrDefault(w2.m.Beats / 4) + 1; if (w2.m.Loop > 0) { loops++; if (where == 1) clips.TryAdd(Moves.All, (cur, w2.k, w2.m)); } if ((w2.m.Extra & Extra.Echo) != 0) echoes++; } harmony += info[cur].Key.With(info[w2.k].Key); used[w2.b.Style] = used.GetValueOrDefault(w2.b.Style) + 1; played.Add((w2.b.OutAt - entered) / 48000.0); entries.Add((w2.b.To - w2.b.Pcm.Length / 2 - info[w2.k].Start) / 48000.0); if (where == 1 && n < 30 && !clips.ContainsKey(w2.b.Style)) clips[w2.b.Style] = (cur, w2.k, w2.m);
                cur = w2.k; seen.Add(cur); entered = w2.b.From; l2 = l1; l1 = w2.b.Style;
            }
            if (played.Count == 0) { Console.WriteLine($"Aucun passage (Where={where})"); continue; }
            Console.WriteLine($"{new[] { "vers la fin", "partout", "courts extraits" }[where]} : " + string.Join(", ", used.OrderByDescending(u => u.Value).Select(u => $"{u.Key} {u.Value}")) + $", rien {none} ; écoute médiane {played.Order().ElementAt(played.Count / 2):0} s (de {played.Min():0} à {played.Max():0}), entrée médiane {entries.Order().ElementAt(entries.Count / 2):0} s (max {entries.Max():0}) ; {clock.ElapsedMilliseconds / Math.Max(1, pairs)} ms par paire ; mesures " + string.Join(", ", bars.Select(z => $"{z.Key}x{z.Value}")) + $" ; {loops} boucles, {echoes} échos ; accord {harmony / played.Count:0.00}");
        }
        foreach (var (m, x) in clips.OrderBy(c => c.Key))
        {
            var wav = Demo(Load(x.a), Load(x.b), x.m, out var rep); File.WriteAllBytes(Path.Combine(sortie, m + ".wav"), wav); Console.WriteLine($"{m} {x.m.Score} %  {N(x.a)} (à {x.m.From / 48000.0:0} s)  →  {N(x.b)} (à {x.m.To / 48000.0:0} s)\n     {rep}");
        }
        return 0;
    }
    /// <summary>Juge séparé du mélangeur : volume dans quatre bandes, tiers par tiers. Aucune étape commune avec Dj.</summary>
    internal static (bool ok, double a, double b) Judge(float[] x, float[] y, int n, double beat, int shift)
    {
        const int H = 144; int c = (n - Math.Abs(shift)) / H, r = (int)(beat * .6 / H); var bands = new[] { (30.0, 150.0), (150, 450), (450, 2200), (2200, 9000) };
        float[][] Env(float[] p, int from) => bands.Select(z =>
        {
            double g1 = 1 - Math.Exp(-2 * Math.PI * z.Item2 / 48000), g2 = 1 - Math.Exp(-2 * Math.PI * z.Item1 / 48000), l1 = 0, l2 = 0, l3 = 0, slow = 0; var e = new float[c];
            for (int f = 0; f < c; f++) { double q = 0; for (int k = 0; k < H; k++) { int i = (from + f * H + k) * 2; double v = p[i] + p[i + 1]; l1 += g1 * (v - l1); l2 += g1 * (l1 - l2); l3 += g2 * (l2 - l3); v = l2 - l3; q += v * v; } slow += .35 * (q - slow); e[f] = (float)Math.Log(1e-3 + slow); }
            var o = new float[c]; for (int f = 5; f < c; f++) o[f] = Math.Clamp(e[f] - e[f - 5], 0, 3); return o;
        }).ToArray();
        var u = Env(x, 0); var w = Env(y, shift); var at = new double[3]; bool ok = true; int weak = 0;
        for (int t = 0; t < 3; t++)
        {
            int a = c * t / 3, b = c * (t + 1) / 3; var s = new double[2 * r + 1];
            for (int q = 0; q < 4; q++) { double ma = 0, mb = 0, pa = 20, pb = 20; for (int i = a; i < b; i++) { ma += u[q][i]; mb += w[q][i]; } ma /= b - a; mb /= b - a; for (int i = a; i < b; i++) { pa += Math.Pow(u[q][i] - ma, 2); pb += Math.Pow(w[q][i] - mb, 2); } double g = (q == 0 ? 1.5 : 1) / Math.Sqrt(pa * pb); for (int d = -r; d <= r; d++) for (int i = a; i < b; i++) { int z = i + d; if (z >= 0 && z < c) s[d + r] += (u[q][i] - ma) * (w[q][z] - mb) * g; } }
            int m = r; for (int d = r - 20; d <= r + 20; d++) if (s[d] > s[m]) m = d; at[t] = (m - r) * 3; double part = s[m] / s.Max(); if (part < .8 || Math.Abs(at[t]) > 21) weak++; if (part < .6) ok = false;
        }
        return (ok && weak <= 1, at[0], at[2]);
    }

    /// <summary>Suites d'accords dans les 24 tonalités : le code trouvé doit être le bon, ou au moins un voisin.</summary>
    static void Keys()
    {
        int exact = 0, near = 0; string[] code = new string[24]; for (int pc = 0; pc < 12; pc++) { code[pc] = (8 + 7 * pc - 1) % 12 + 1 + "B"; code[12 + pc] = (8 + 7 * (pc + 3) - 1) % 12 + 1 + "A"; }
        var bad = new List<string>(); System.Threading.Tasks.Parallel.For(0, 24, new ParallelOptions { MaxDegreeOfParallelism = 6 }, k =>
        {
            int root = k % 12; bool minor = k >= 12; int n = 130 * 48000; var o = new float[n]; int[][] chords = minor ? new[] { new[] { 0, 3, 7 }, new[] { 8, 12, 15 }, new[] { 3, 7, 10 }, new[] { 7, 10, 14 } } : new[] { new[] { 0, 4, 7 }, new[] { 7, 11, 14 }, new[] { 9, 12, 16 }, new[] { 5, 9, 12 } };
            for (int i = 0; i < n; i++) { int b = i / 24000; var c = chords[b / 4 % 4]; double v = 0, t = i / 48000.0, e = Math.Exp(-(i % 24000) / 9000.0); foreach (int z in c) { double f = 261.63 * Math.Pow(2, (root + z - (root > 5 ? 12 : 0)) / 12.0); v += Math.Sin(2 * Math.PI * f * t) + .4 * Math.Sin(4 * Math.PI * f * t); } o[i] = (float)(v * .07 * (.4 + e)); int q = i % 24000; if (q < 6000) o[i] += .5f * (float)(Math.Sin(2 * Math.PI * (50 * q / 48000.0 + 1.5 * (1 - Math.Exp(-q / 900.0)))) * Math.Exp(-q / 2500.0)); }
            var got = Dj.AnalyseRaw(o).Key; var want = new Tone(int.Parse(code[k][..^1]), minor, "", 1); lock (bad) { if (got.Code == code[k]) exact++; else if (want.With(got with { Sure = 1 }) >= .7) near++; else bad.Add($"{code[k]} lu {got.Code}"); }
        });
        Console.WriteLine($"tonalités fabriquées : {exact} exactes, {near} voisines, {bad.Count} fausses {string.Join(", ", bad)}");
    }

    /// <summary>Morceaux fabriqués, dont le rythme exact est connu : le calage doit tomber juste à 12 ms près, du début à la fin.</summary>
    static void Made()
    {
        int good = 0, none = 0, wrong = 0, hard = 0, onBeat = 0, barA = 0, barB = 0, made = 0, madeOk = 0; var worst = 0.0; var gate = new object();
        System.Threading.Tasks.Parallel.For(0, 48, new ParallelOptions { MaxDegreeOfParallelism = 6 }, k =>
        {
            var rng = new Random(k); double bpm = 78 + rng.NextDouble() * 85, other = bpm * (1 + (rng.NextDouble() - .5) * .14); int style = k % 4;
            (float[] pcm, double first) Song(double tempo, int seed)
            {
                var g = new Random(seed); int n = 130 * 48000; var o = new float[n]; double beat = 48000 * 60 / tempo, first = 2000 + g.NextDouble() * beat; double tone = 110 * Math.Pow(2, g.Next(12) / 12.0);
                for (int i = 0; i < n; i++) o[i] = (float)(.05 * Math.Sin(2 * Math.PI * tone * i / 48000) + .04 * Math.Sin(2 * Math.PI * tone * 1.5 * i / 48000));
                void Kick(double at, float v) { double ph = 0; for (int i = 0; i < 9000 && at + i < n; i++) { ph += 2 * Math.PI * (48 + 90 * Math.Exp(-i / 900.0)) / 48000; if (at + i >= 0) o[(int)at + i] += v * (float)(Math.Sin(ph) * Math.Exp(-i / 3500.0)); } }
                void Snare(double at, float v, double len) { for (int i = 0; i < len * 4 && at + i < n; i++) if (at + i >= 0) o[(int)at + i] += v * (float)((g.NextDouble() - .5 + .6 * Math.Sin(2 * Math.PI * 260 * i / 48000)) * Math.Exp(-i / len)); }
                void Hat(double at, float v) { float last = 0; for (int i = 0; i < 1500 && at + i < n; i++) { float z = (float)(g.NextDouble() - .5); if (at + i >= 0) o[(int)at + i] += v * (z - last) * (float)Math.Exp(-i / 400.0); last = z; } }
                // Droit, demi-temps, dembow, syncopé ; charlestons plus forts à contretemps, coups manquants.
                double[] ks = style switch { 0 => new[] { 0.0, 1, 2, 3 }, 1 => new[] { 0.0, 1.5, 3.5 }, 2 => new[] { 0.0, 1, 2, 3 }, _ => new[] { 0.0, .75, 2.5 } }, ss = style switch { 0 => new[] { 1.0, 3 }, 1 => new[] { 2.0 }, 2 => new[] { .75, 1.5, 2.75, 3.5 }, _ => new[] { 1.0, 3 } };
                for (int bar = 0; first + bar * 4 * beat < n; bar++) { double z = first + bar * 4 * beat; foreach (var q in ks) if (g.NextDouble() > .06) Kick(z + q * beat, .55f); foreach (var q in ss) if (g.NextDouble() > .06) Snare(z + q * beat, .4f, 1600); for (int q = 0; q < 8; q++) Hat(z + q * beat / 2, (q & 1) == 1 ? .3f : .12f); }
                return (o, first);
            }
            var (pa, fa) = Song(bpm, k * 2 + 1); var (pb, fb) = Song(other, k * 2 + 2); var a = Dj.AnalyseRaw(pa); var b = Dj.AnalyseRaw(pb); var m = Dj.Places(a, b)[0]; lock (gate)
            {
                foreach (var h in Dj.Places(a, b, new Plan(1, Moves.Cut | Moves.Echo | Moves.Roll | Moves.Brake)).Concat(Dj.Now(a, b, new Plan(1, Moves.All), 20 * 48000)))
                {
                    if (!h.Hard) { Console.WriteLine("   geste absent"); continue; } double oa = (h.From + 576 - fa) / (48000 * 60 / bpm), ob = (h.To + 576 - fb) / (48000 * 60 / other), ea = Math.Abs(oa - Math.Round(oa)) * 60000 / bpm, eb = Math.Abs(ob - Math.Round(ob)) * 60000 / other;
                    hard++; if (Math.Max(ea, eb) <= 15) onBeat++; else if (k < 16 && h.Style == Moves.Cut) Console.WriteLine($"   style {style}, {bpm:0.0} → {other:0.0}, lu {a.Tail.Bpm:0.0} et {b.Head.Bpm:0.0} : sortie {(oa - Math.Floor(oa)):0.00}, entrée {(ob - Math.Floor(ob)):0.00} de battement"); if (((int)Math.Round(oa) & 3) == 0) barA++; if (((int)Math.Round(ob) & 3) == 0) barB++;
                }
                // Retouche à la main : où que l'on clique, le passage doit se recaler sur les mesures.
                foreach (var (u, v2, n2, st2, ex) in new[] { (31.3, 22.7, 16, Moves.Mix, Extra.Echo), (40.9, 17.2, 32, Moves.Mix, Extra.Loop), (25.1, 31.9, 64, Moves.Filter, Extra.None), (77.7, 41.4, 0, Moves.Cut, Extra.None), (128.8, 20, 64, Moves.Mix, Extra.Loop) })
                {
                    made++; var t2 = new Touch((long)(u * 48000), (long)(v2 * 48000), n2, st2, ex); if (Dj.Make(a, b, t2) is not { } h) { Console.WriteLine("   retouche impossible"); continue; } int shift = h.Hard ? 576 : 0; double oa = (h.From + shift - fa) / (48000 * 60 / bpm), ob = (h.To + shift - fb) / (48000 * 60 / other);
                    if (Math.Abs(oa - Math.Round(oa)) * 60000 / bpm <= 15 && Math.Abs(ob - Math.Round(ob)) * 60000 / other <= 15) madeOk++; if (u < 120 && Math.Abs(h.From - t2.From) > 2.2 * 48000 * 240 / 70) Console.WriteLine($"   retouche trop loin : {h.From / 48000.0:0.0} au lieu de {u}");
                }
                if (!m.Synced) { none++; return; } double ba = 48000 * 60 / bpm, bb = 48000 * 60 / other, bad = 0;
                // Chaque temps de A doit tomber sur un temps de B (au demi-temps près pour les rythmes lents).
                for (double t = 0; t <= m.Frames; t += m.Frames / 8) { double x = (m.From + t - fa) / ba, y = (m.To + t * m.Speed - fb) / bb, d = x - y; d -= Math.Round(d); bad = Math.Max(bad, Math.Abs(d) * ba / 48); }
                worst = Math.Max(worst, bad); if (bad <= 12) good++; else { wrong++; Console.WriteLine($"   faux : style {style}, {bpm:0.0} → {other:0.0}, {bad:0} ms"); }
            }
        });
        Console.WriteLine($"morceaux fabriqués : {good} justes, {wrong} faux, {none} sans calage trouvé (pire écart {worst:0} ms)"); Console.WriteLine($"gestes : {onBeat}/{hard} pile sur un battement ; premier temps de la mesure : sortie {barA}, entrée {barB}"); Console.WriteLine($"retouches : {madeOk}/{made} pile sur un battement");
    }
    static byte[] Demo(TrackData a, TrackData b, Blend m, out string report)
    {
        var c0 = Stopwatch.StartNew(); var g = Dj.Render(a, b, m, Gain(a.Analysis!), Gain(b.Analysis!)); var e = new Engine(true) { Volume = 1, Crossfade = 6 }; long took = c0.ElapsedMilliseconds; report = "";
        int adv = 0; e.Advanced += _ => adv++; e.Play(a, Math.Max(0, g.OutAt / 48000.0 - 12), 0).Wait(); e.SetNext(b, b, g); System.Threading.Thread.Sleep(60); int secs = (int)(12 + g.Pcm.Length / 96000.0 + 10); var pcm = new float[secs * 96000]; var buf = new float[960];
        for (int i = 0; i < secs * 100; i++) { int w = 0; while (e.Starving && w++ < 300) System.Threading.Thread.Sleep(1); e.Mix(buf); buf.CopyTo(pcm, i * 960); if (i % 4 == 0) System.Threading.Thread.Sleep(1); }
        // Aux deux raccords, le son doit être exactement celui des morceaux d'origine.
        double Off(TrackData d, long from, int at, int n) { using var r = new TrackData.Reader(d); r.Seek(from); var t = new float[11520]; double e = 0, q = 0; int i = 0, k; float gn = Gain(d.Analysis!); while (i < n && (k = r.Next(t)) > 0) for (int z = 0; z < k && i < n; z++, i++) { double v = t[z * 2] * gn, u = pcm[(at + i) * 2]; if (Math.Abs(v) > .88) continue; e += (u - v) * (u - v); q += v * v; } return Math.Sqrt(e / Math.Max(q, 1e-9)); }
        int seam = 12 * 48000, fin = seam + g.Pcm.Length / 2; double o1 = Off(a, g.OutAt, seam, 2400), o2 = Off(b, g.To, fin, 2400);
        double min = 9; for (int i = 48000; i + 24000 < pcm.Length / 2; i += 12000) { double q = 0; for (int z = 0; z < 24000; z++) q += pcm[(i + z) * 2] * pcm[(i + z) * 2]; min = Math.Min(min, Math.Sqrt(q / 24000)); }
        report = $"mélange préparé en {took} ms, enchaînements {adv}, écart aux raccords {o1:0.000} et {o2:0.000}, creux {20 * Math.Log10(min + 1e-9):0} dB, position finale {e.Position:0.0} s (attendue {g.To / 48000.0 + secs - 12 - g.Pcm.Length / 96000.0:0.0})"; e.Dispose();
        using var o = new MemoryStream(); using var wr = new BinaryWriter(o); wr.Write("RIFF"u8); wr.Write(36 + pcm.Length * 2); wr.Write("WAVEfmt "u8); wr.Write(16); wr.Write((short)1); wr.Write((short)2); wr.Write(48000); wr.Write(192000); wr.Write((short)4); wr.Write((short)16); wr.Write("data"u8); wr.Write(pcm.Length * 2); foreach (var v in pcm) wr.Write((short)(Math.Clamp(v, -1, 1) * 32767)); return o.ToArray();
    }
}
