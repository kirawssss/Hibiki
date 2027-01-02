using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Hibiki.Audio;

static class SectionsTest
{
    const int R = TrackData.Rate;
    static readonly Part[] Form = { Part.Intro, Part.Verse, Part.Chorus, Part.Verse, Part.Chorus, Part.Break, Part.Drop, Part.Outro };
    static readonly int[] Bars = { 0, 8, 20, 28, 40, 48, 56, 64, 72 };

    static float[] Song(int beat, bool sing)
    {
        var pcm = new float[Bars[^1] * 4 * beat]; var rng = new Random(12);
        double wave = 0;
        for (int j = 0; j < Form.Length; j++)
        {
            var part = Form[j]; bool chorus = part == Part.Chorus, quiet = part is Part.Intro or Part.Outro or Part.Break;
            int[] notes = chorus ? new[] { 7, 3, 10, 5 } : part == Part.Drop ? new[] { 0, 0, 3, 7 } : new[] { 0, 5, 3, 0 };
            for (int b = Bars[j] * 4; b < Bars[j + 1] * 4; b++)
            {
                double hz = 220 * Math.Pow(2, notes[(b / 4) % 4] / 12.0);
                for (int i = 0; i < beat; i++)
                {
                    double t = i / (double)R, u = t * Math.Tau, q = i / (double)beat;
                    double v = (quiet ? .022 : chorus ? .11 : .05) * (Math.Sin(hz * u) + .6 * Math.Sin(1.5 * hz * u));
                    if (part != Part.Break) v += (quiet ? .08 : .38) * Math.Exp(-t * 15) * Math.Sin(54 * u + 8 * (1 - Math.Exp(-t * 60)));
                    if (!quiet)
                    {
                        v += (part == Part.Drop ? .48 : chorus ? .25 : .1) * Math.Sin(hz * u / 4);
                        v += (rng.NextDouble() - .5) * ((b % 2 == 1 ? .35 : .08) * Math.Exp(-t * 35) + .1 * Math.Exp(-q % .5 * 40));
                    }
                    if (sing && (chorus || part == Part.Verse))
                    {
                        wave += Math.Tau * hz * .75 * (1 + .014 * Math.Sin(u * 5)) / R;
                        v += .105 * Math.Pow(Math.Sin(Math.Tau * q), 2) * (Math.Sin(wave) + Math.Sin(2 * wave) + .85 * Math.Sin(3 * wave) + .7 * Math.Sin(5 * wave) + .4 * Math.Sin(8 * wave));
                    }
                    pcm[b * beat + i] = (float)v;
                }
            }
        }
        return pcm;
    }

    static string Table(DjInfo d) => string.Join("  ", d.Sections.Select(s => $"{s.From / (double)R:0.0} {s.Kind} {s.Sure:P0}/{s.Vocal:P0}"));
    static int Synthetic()
    {
        int errors = 0;
        foreach (bool sing in new[] { true, false })
        {
            int beat = sing ? 24000 : 20000; var d = Dj.AnalyseRaw(Song(beat, sing));
            Console.WriteLine($"Voix={sing} {d.Bpm:0} bpm  {Table(d)}");
            if (d.Sections.Count != Form.Length || d.Sections.Any(s => s.Kind is Part.Drop or Part.Chorus && s.Sure < .7f)) errors++;
            if (d.Sections.Where(s => s.Kind is Part.Verse or Part.Chorus).Any(s => sing ? s.Vocal < .45 : s.Vocal > .35)) errors++;
            for (int j = 0; j < Form.Length; j++)
                if (!d.Sections.Any(s => s.Kind == Form[j] && Math.Abs(s.From - Bars[j] * 4 * beat) <= 4 * beat && Math.Abs(s.To - Bars[j + 1] * 4 * beat) <= 4 * beat))
                { Console.WriteLine($"ÉCHEC {Form[j]} mesure {Bars[j]}"); errors++; }
        }
        var pcm = new float[40 * R]; var rng = new Random(8);
        foreach (bool noise in new[] { false, true })
        {
            for (int i = 0; i < pcm.Length; i++) pcm[i] = (float)(.2 * (noise ? rng.NextDouble() - .5 : Math.Sin(440 * Math.Tau * i / R)));
            var d = Dj.AnalyseRaw(pcm); Console.WriteLine($"{(noise ? "Bruit" : "Son continu")}  {Table(d)}");
            if (d.Sections.Any(s => s.Sure > .3 || s.Vocal > .4)) errors++;
        }
        return errors + Decisions();
    }

    static int Decisions()
    {
        int errors = 0;
        void Check(bool ok, string description) { if (!ok) { Console.WriteLine("ÉCHEC " + description); errors++; } }
        var old = new byte[22 * 16]; old[22] = 123; old[21] = 42;
        var legacy = JsonSerializer.Deserialize<DjInfo>(JsonSerializer.Serialize(new { Head = new { Beats = old }, Version = 3 }))!;
        Check(legacy.Head.Count == 16 && legacy.Head.Beats[Edge.Size] == 123 && legacy.Sections.Count == 0, "cache v3");

        // Deux grilles identiques. Les calages se valent, seuls les rôles et les voix les départagent.
        const int offset = R / 10;
        long At(int seconds) => offset + seconds * R;
        var grid = new Edge { First = offset, Period = R / 2, Bpm = 120, Trust = 1,
            Beats = Enumerable.Repeat((byte)160, 260 * Edge.Size).ToArray(),
            Kicks = Enumerable.Range(0, 260).Select(k => offset + k * R / 2).ToArray(), KickW = Enumerable.Repeat((byte)255, 260).ToArray() };
        DjInfo Track() => new() { Start = 0, End = At(130), Head = grid, Tail = grid };
        var a = Track(); var b = Track(); var plan = new Plan(1);
        var manual = new Touch(At(76), At(12), 16, Moves.Mix, Extra.None);
        var made = Dj.Make(a, b, manual); var basic = Dj.Places(a, b, plan);
        a.Sections.Add(new(At(64), At(96), Part.Chorus, 1, 1, .1f));
        b.Sections.Add(new(At(32), At(48), Part.Drop, 1, 1, .1f));
        Check(basic.SequenceEqual(Dj.Places(a, b, plan)), "faible confiance");
        a.Sections[0] = a.Sections[0] with { Sure = 1 }; b.Sections[0] = b.Sections[0] with { Sure = 1 };
        var chosen = Dj.Places(a, b, plan)[0];
        Check(chosen.Synced && Math.Abs(chosen.From - At(96)) < R / 8 && Math.Abs(chosen.To + chosen.Frames * chosen.Speed - At(32)) < R / 8, "sortie de refrain et drop entrant");
        Check(made is { Mine: true } && made == Dj.Make(a, b, manual), "retouche au milieu du refrain");
        var now = Dj.Now(a, b, new Plan(1, Moves.Cut), At(92));
        Check(now.Count > 0 && now.All(m => m.Style == Moves.Cut && m.From >= At(96) - R / 8), "coupe immédiate");
        Check(!Dj.Now(a, b, plan, At(92)).Any(m => m.Hard), "geste interdit");
        var mid = Dj.Now(a, b, new Plan(1, Moves.Cut), At(70)); Check(mid.Count > 0 && mid.All(m => m.From < At(80)), "maintenant, en plein refrain");
        a.Sections.Clear(); b.Sections.Clear();
        foreach (var d in new[] { a, b }) d.Sections.Add(new(0, d.End, Part.Verse, .7f, 1, .9f));
        var shortMix = Dj.Places(a, b, new Plan(2, Moves.Filter, At(5), After: At(60)))[0];
        Check(shortMix.Style == Moves.Filter && shortMix.From >= At(60) && shortMix.Beats is > 0 and <= 8, "deux voix, filtre court");
        Check(Dj.Places(a, b, new Plan(1, Moves.All))[0].Hard, "deux voix, geste net");
        return errors;
    }

    // Même grille et mêmes observations pour les deux sélections. Sur les vrais titres il s'agit
    // d'indices, sans annotation de référence. Une paire est ordonnée et compte une seule fois.
    static int Pairs(DjInfo[] data, string[] files)
    {
        var old = data.Select(d => new DjInfo { Start = d.Start, End = d.End, Lufs = d.Lufs, Head = d.Head, Tail = d.Tail, Middle = d.Middle }).ToArray();
        int errors = 0;
        var audio = files.Select(f => new Lazy<TrackData>(() => DjTest.Load(f))).ToArray();
        bool render = Environment.GetEnvironmentVariable("DJRENDER") != null;
        foreach (var plan in new[] { new Plan(), new Plan(1), new Plan(2), new Plan(1, Moves.All) })
        {
            var pairs = (from i in Enumerable.Range(0, data.Length) from j in Enumerable.Range(0, data.Length) where i != j select (i, j)).ToArray();
            var rows = new (bool ready, bool synced, bool middle, bool drop, bool mix, bool clash, bool longMix, bool valid, bool shortMix)[2, pairs.Length];
            var spent = new long[2];
            var heard = new (bool test, bool tight, bool ok, bool joined, bool confirmed)[2, pairs.Length];
            Parallel.For(0, pairs.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, k =>
            {
                var (i, j) = pairs[k]; var a = data[i]; var b = data[j];
                for (int pass = 0; pass <= 1; pass++)
                {
                    var src = pass == 0 ? old : data;
                    var t0 = Stopwatch.GetTimestamp(); var list = Dj.Places(src[i], src[j], plan); System.Threading.Interlocked.Add(ref spent[pass], Stopwatch.GetTimestamp() - t0); var m = list[0];
                    bool Inside(double at, Part kind) => a.Sections.Any(s => s.Sure >= .7f && s.Kind == kind && at > s.From + R * .12 && at < s.To - R * .12);
                    bool Safe(double at) => !Inside(at, Part.Chorus) && !Inside(at, Part.Drop);
                    bool mix = m.Ready && !m.Hard;
                    int both = 0, count = 0;
                    if (mix) for (double t = .25 * R; t < m.Frames; t += .5 * R)
                    {
                        double pos = m.Loop > 0 ? t % (m.Loop * m.Bass) : t;
                        if (a.VocalAt(m.From + (long)pos) >= .6 && b.VocalAt(m.To + (long)(t * m.Speed)) >= .6) both++;
                        count++;
                    }
                    bool valid = list.All(x => !x.Ready || ((x.Style & plan.Allowed) != 0 && Safe(x.From) && (x.Hard || (Safe(x.From + x.Frames) && Safe(x.From + x.Loop * x.Bass)))));
                    rows[pass, k] = (m.Ready, m.Synced, m.Ready && Inside(m.From, Part.Chorus), m.Ready && Inside(m.From, Part.Drop), mix, both > 0 && both * 4 >= count, mix && m.Beats >= 16, valid, m.Synced && m.Beats == 4);
                    if (render && m.Synced && plan.Allowed == Moves.Mix)
                    {
                        bool ok = false; double beat = m.Bass;
                        Dj.Heard = (x, y, n) => ok = DjTest.Judge(x, y, n, beat, 0).ok;
                        try
                        {
                            var x = audio[i].Value; var y = audio[j].Value;
                            bool tight = Dj.Render(x, y, m, 1, 1).Tight, first = ok;
                            bool joined = tight;
                            // Comme Join, essayer les autres choix seulement en cas de rejet.
                            for (int h = 1; h < list.Count && !joined; h++)
                            {
                                beat = list[h].Bass;
                                joined = Dj.Render(x, y, list[h], 1, 1).Tight;
                            }
                            heard[pass, k] = (true, tight, first, joined, joined && ok);
                        }
                        finally { Dj.Heard = null; }
                    }
                }
            });
            Console.WriteLine($"Where={plan.Where}, {plan.Allowed}, {pairs.Length} paires. Sure ≥ 70 %, deux voix ≥ 60 % pendant ≥ 25 % du mélange.");
            Console.WriteLine($"Choix des endroits : {spent[0] * 1000.0 / Stopwatch.Frequency / pairs.Length:0} → {spent[1] * 1000.0 / Stopwatch.Frequency / pairs.Length:0} ms par paire");
            for (int pass = 0; pass <= 1; pass++)
            {
                var r = Enumerable.Range(0, pairs.Length).Select(i => rows[pass, i]).ToArray();
                string Share(int x, int n) => n == 0 ? "—" : $"{x}/{n} ({(double)x / n:P1})";
                Console.WriteLine($"{(pass == 0 ? "avant" : "après")}  calés {r.Count(x => x.synced)} (dont {r.Count(x => x.shortMix)} de 4 temps)  milieu refrain {Share(r.Count(x => x.middle), r.Count(x => x.ready))}  milieu drop {r.Count(x => x.drop)}  deux voix {Share(r.Count(x => x.clash), r.Count(x => x.mix))}  dont ≥16 temps {Share(r.Count(x => x.clash && x.longMix), r.Count(x => x.longMix))}");
                if (pass == 1) errors += r.Count(x => !x.valid);
                var h = Enumerable.Range(0, pairs.Length).Select(i => heard[pass, i]).Where(x => x.test).ToArray();
                if (h.Length > 0) Console.WriteLine($"  Premier rendu {h.Count(x => x.tight)}/{h.Length} acceptés, {h.Count(x => x.ok)} confirmés par le juge indépendant. Avec les autres choix {h.Count(x => x.joined)} acceptés, {h.Count(x => x.confirmed)} confirmés.");
            }
        }
        return errors;
    }

    public static int Run(string folder)
    {
        int errors = Synthetic();
        var files = Directory.GetFiles(folder, "*.webm").Order().ToArray();
        var data = new DjInfo[files.Length];
        double before = 0, after = 0;
        Console.WriteLine("Titre       avant/après (ms)   début (s) rôle confiance/voix");
        for (int k = 0; k < files.Length; k++)
        {
            var f = files[k]; string? cache = Environment.GetEnvironmentVariable("DJC") is { } dir ? Path.Combine(dir, Path.GetFileName(f) + ".dj" + DjInfo.Current) : null;
            if (Environment.GetEnvironmentVariable("DJREAD") != null && File.Exists(cache))
            {
                data[k] = JsonSerializer.Deserialize<DjInfo>(File.ReadAllText(cache))!;
                Console.WriteLine($"{Path.GetFileNameWithoutExtension(f)}  cache  {Table(data[k])}"); continue;
            }
            var d = DjTest.Load(f); var w = new Stopwatch();
            DjInfo Measure(bool sections, out double ms)
            {
                w.Restart(); var r = Dj.AnalyseCore(d, d.Analysis!, sections); w.Stop(); ms = w.Elapsed.TotalMilliseconds; return r;
            }
            double a, b;
            if (k % 2 == 0) { Measure(false, out a); data[k] = Measure(true, out b); }
            else { data[k] = Measure(true, out b); Measure(false, out a); }
            before += a; after += b;
            Console.WriteLine($"{d.Id} {a,5:0}/{b,5:0}  {Table(data[k])}");
            if (cache != null) File.WriteAllText(cache, JsonSerializer.Serialize(data[k]));
        }
        if (before > 0) Console.WriteLine($"Analyse DJ {before:0} → {after:0} ms ({after / before - 1:P1})");
        if (data.Length > 0)
        {
            int saved = data.Sum(d => d.All().Sum(e => e.Count)), added = data.Sum(d => 96 + 48 * d.Sections.Count + 8 * d.Sections.Capacity + d.Voice.Length);
            Console.WriteLine($"Mémoire durable estimée x64 (hors arrondis) : -{saved} octets de battements, +{added} octets de structure");
            errors += Pairs(data, files);
        }
        Console.WriteLine($"{errors} échec(s)"); return errors;
    }
}
