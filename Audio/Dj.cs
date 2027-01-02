using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Hibiki.Audio;

/// <summary>Un bord de morceau (début ou fin) vu battement par battement.</summary>
public sealed class Edge
{
    public const int Size = 21; // 12 notes, 8 bandes, volume. L'accent grave ne sert qu'à trouver Down.
    public double Bpm { get; set; }
    /// <summary>0 = pas de rythme net, 1 = métronome.</summary>
    public double Trust { get; set; }
    public double First { get; set; }
    public double Period { get; set; }
    /// <summary>Place du premier temps de la mesure, de 0 à 3.</summary>
    public int Down { get; set; }
    public byte[] Beats { get; set; } = Array.Empty<byte>();
    /// <summary>Coups de grosse caisse et de caisse claire : instant (images depuis le début du morceau) et force.</summary>
    public int[] Kicks { get; set; } = Array.Empty<int>(); public byte[] KickW { get; set; } = Array.Empty<byte>();
    public int[] Snares { get; set; } = Array.Empty<int>(); public byte[] SnareW { get; set; } = Array.Empty<byte>();
    public int Count => Beats.Length / Size;
    public double At(int beat) => First + beat * Period;
}

/// <summary>Ce que le mode DJ retient d'un morceau.</summary>
public sealed class DjInfo : System.Text.Json.Serialization.IJsonOnDeserialized
{
    public const int Current = 4;
    public int Version { get; set; }
    public long End { get; set; }
    public long Start { get; set; }
    public double Lufs { get; set; }
    public Edge Head { get; set; } = new();
    public Edge Tail { get; set; } = new();
    /// <summary>Le reste du morceau, par fenêtres qui se recouvrent : un DJ peut entrer et sortir partout.</summary>
    public List<Edge> Middle { get; set; } = new();
    public List<Section> Sections { get; set; } = new();
    /// <summary>Probabilité de voix toutes les deux secondes depuis Start, deux valeurs 0..15 par octet, poids faible d'abord.</summary>
    public byte[] Voice { get; set; } = Array.Empty<byte>();
    public float VocalAt(long at)
    {
        if (at < Start || at >= End) return 0;
        long i = (at - Start) / (2 * TrackData.Rate);
        if (i / 2 < Voice.Length) return ((Voice[i / 2] >> ((int)(i & 1) * 4)) & 15) / 15f;
        foreach (var s in Sections) if (at >= s.From && at < s.To) return s.Vocal;
        return 0;
    }
    void System.Text.Json.Serialization.IJsonOnDeserialized.OnDeserialized()
    {
        Sections.TrimExcess();
        // V3 : retirer l'ancien accent après lecture de Version, quel que soit l'ordre des champs JSON.
        if (Version != 3) return;
        foreach (var e in Middle.Prepend(Head).Append(Tail))
        {
            var old = e.Beats; var data = new byte[old.Length / 22 * Edge.Size];
            for (int i = 0; i < data.Length; i += Edge.Size) Array.Copy(old, i / Edge.Size * 22, data, i, Edge.Size);
            e.Beats = data;
        }
        Version = Current;
    }
    public IEnumerable<Edge> All() => new[] { Head }.Concat(Middle).Append(Tail).Where(e => e.Count >= 16);

    Tone? _key;
    /// <summary>Tonalité du morceau entier.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public Tone Key => _key ??= Tone.Of(All());
    /// <summary>Tempo du morceau, ou 0 si son rythme n'est pas net.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public double Bpm { get { var l = All().Where(e => e.Bpm > 0).Select(e => e.Bpm).Order().ToList(); return l.Count == 0 ? 0 : l[l.Count / 2]; } }
}

/// <summary>Une tonalité, avec son code de DJ (1 à 12, A mineur, B majeur) : deux codes voisins vont bien ensemble.</summary>
public sealed record Tone(int Number, bool Minor, string Name, double Sure)
{
    public string Code => Number == 0 ? "" : Number + (Minor ? "A" : "B");
    static readonly double[] Major = { 6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88 }, Small = { 6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17 };
    static readonly string[] Notes = { "Do", "Do♯", "Ré", "Mi♭", "Mi", "Fa", "Fa♯", "Sol", "La♭", "La", "Si♭", "Si" };

    public static Tone Of(IEnumerable<Edge> all)
    {
        // Les notes sont rangées à partir du la.
        var c = new double[12]; foreach (var e in all) for (int i = 0; i < e.Count; i++) for (int k = 0; k < 12; k++) c[k] += e.Beats[i * Edge.Size + k]; if (c.Sum() <= 0) return new(0, false, "", 0);
        double Like(double[] p, int root) { double mc = c.Average(), mp = p.Average(), xy = 0, xx = 1e-9, yy = 1e-9; for (int k = 0; k < 12; k++) { double u = c[(root + k) % 12] - mc, v = p[k] - mp; xy += u * v; xx += u * u; yy += v * v; } return xy / Math.Sqrt(xx * yy); }
        var l = Enumerable.Range(0, 24).Select(i => (i, v: Like(i < 12 ? Major : Small, i % 12))).OrderByDescending(x => x.v).ToList(); int best = l[0].i, pc = (best + 9) % 12; bool minor = best >= 12;
        return new((8 + 7 * (minor ? pc + 3 : pc) - 1) % 12 + 1, minor, Notes[pc] + (minor ? " mineur" : " majeur"), Math.Clamp((l[0].v - l[1].v) / .06, .2, 1) * Math.Clamp(l[0].v * 1.5, 0, 1));
    }

    /// <summary>De -1 (ça jure) à 1 (même tonalité), d'autant plus près de 0 que les tonalités sont incertaines.</summary>
    public double With(Tone o)
    {
        if (Number == 0 || o.Number == 0) return 0; int d = Math.Abs(Number - o.Number); d = Math.Min(d, 12 - d); bool same = Minor == o.Minor;
        return (d == 0 && same ? 1 : d == 0 || (d == 1 && same) ? .7 : d == 1 || (d == 2 && same) ? 0 : -1) * Math.Min(Sure, o.Sure);
    }
}

/// <summary>Ce qui s'ajoute à un mélange.</summary>
[Flags] public enum Extra { None = 0, Loop = 1, Echo = 2 }

/// <summary>Volume, graves et ouverture du filtre de chaque titre à un instant du passage.</summary>
public readonly record struct Levels(double VolA, double BassA, double AirA, double VolB, double BassB);

/// <summary>Un passage retouché à la main pour deux titres précis.</summary>
public sealed record Touch(long From, long To, int Beats, Moves Style, Extra Extra);

/// <summary>Les gestes du DJ.</summary>
[Flags] public enum Moves { None = 0, Mix = 1, Filter = 2, Cut = 4, Echo = 8, Roll = 16, Brake = 32, All = 63 }

/// <summary>Ce que l'utilisateur permet. Where : 0 vers la fin des titres, 1 partout, 2 courts extraits.</summary>
public sealed record Plan(int Where = 0, Moves Allowed = Moves.Mix, long Entered = 0, Moves Last = Moves.None, Moves Before = Moves.None, long After = 0);

/// <summary>Comment passer de A à B. <see cref="Synced"/> faux : un fondu simple suffit.</summary>
public sealed record Blend(int Score, bool Synced, long From, long To, double Frames, double Speed, double Bass, int Beats, bool Calm = false, Moves Style = Moves.Mix, double Rank = 0, Extra Extra = Extra.None, bool Mine = false)
{
    public double Seconds => Frames / TrackData.Rate;
    /// <summary>Un geste net : les deux titres ne jouent pas ensemble, leurs rythmes n'ont pas à coller.</summary>
    public bool Hard => Style is Moves.Cut or Moves.Echo or Moves.Roll or Moves.Brake;
    public bool Ready => Synced || Calm || Hard || Mine;
    /// <summary>Longueur de la boucle, en battements.</summary>
    public int Loop => (Extra & Extra.Loop) == 0 ? 0 : Beats >= 32 ? 16 : Beats >= 16 ? 8 : 4;

    /// <summary>Les courbes du passage ; <paramref name="u"/> va de 0 (début) à 1 (fin).</summary>
    public Levels At(double u)
    {
        if (u < 0) return new(1, 1, 1, 0, 0);
        if (Hard)
        {
            if (u >= 1 || Style == Moves.Cut) return new(0, 0, 0, 1, 1);
            return Style switch { Moves.Echo => new(.75 * (1 - u), .3 * (1 - u), .6, 0, 0), Moves.Roll => new(1 - .25 * u, 1 - u, 1 - .6 * u, 0, 0), _ => new(Math.Pow(1 - u, 1.4), Math.Pow(1 - u, 1.4), 1 - u, 0, 0) };
        }
        if (u >= 1) return new(0, 0, 0, 1, 1); bool echo = (Extra & Extra.Echo) != 0;
        // Avec un écho, A tient presque jusqu'au bout, puis s'arrête net et rebondit.
        double ha = echo ? 1 - .3 * Math.Clamp((u - .6) / .4, 0, 1) : Math.Cos(Math.Clamp((u - .3) / .7, 0, 1) * Math.PI / 2), hb = Math.Sin(Math.Clamp(u / .7, 0, 1) * Math.PI / 2), even = Math.Min(1, 1 / Math.Sqrt(ha * ha + hb * hb));
        double s = Math.Clamp((u - .5) * Frames / (Math.Min(Bass, TrackData.Rate) / 2), 0, 1) * Math.PI / 2;
        return new(ha * even, Math.Cos(s), Style == Moves.Filter ? 1 - Math.Clamp(u / .85, 0, 1) : 1, hb * even, Math.Sin(s));
    }
}

/// <summary>Le passage déjà mélangé, prêt à être joué entre les deux morceaux.</summary>
public sealed class Bridge
{
    public string A { get; init; } = ""; public string B { get; init; } = "";
    public float[] Pcm { get; init; } = Array.Empty<float>();
    /// <summary>Instant de A où le passage commence, puis la portion de B qu'il couvre.</summary>
    public long OutAt { get; init; } public long From { get; init; } public long To { get; init; }
    public double Overlap { get; init; } public Moves Style { get; init; } = Moves.Mix;
    /// <summary>Faux si les battements des deux sons ne tombent pas ensemble à cet endroit : mieux vaut un fondu, ou un autre titre.</summary>
    public bool Tight { get; init; } = true;
    public Blend? Mix { get; init; }
    /// <summary>Dans <see cref="Pcm"/> : où commence vraiment le passage, et combien il dure.</summary>
    public int Lead { get; init; } public int Length { get; init; }
}

public static class Dj
{
    const int Rate = TrackData.Rate, Hop = 256, Win = 1024, Big = 8192, BigHop = 2048;
    const double HeadSeconds = 70, TailSeconds = 60;

    static float[] Read(TrackData d, long from, int frames)
    {
        using var r = new TrackData.Reader(d); var o = new float[frames * 2]; var tmp = new float[5760 * 2]; int n = 0, k; if (!r.Seek(from)) return o;
        while (n < frames && (k = r.Next(tmp)) > 0) { int c = Math.Min(k, frames - n); Array.Copy(tmp, 0, o, n * 2, c * 2); n += c; }
        return o;
    }

    // ---- analyse ----

    public static DjInfo Analyse(TrackData d, Analysis a, CancellationToken ct = default) => AnalyseCore(d, a, true, ct);

    internal static DjInfo AnalyseCore(TrackData d, Analysis a, bool sections, CancellationToken ct = default)
        => Scan(a.Start, a.End, a.Lufs, (at, n) => Read(d, at, n), sections, ct);

    static DjInfo Scan(long start, long end, double lufs, Func<long, int, float[]> read, bool sections, CancellationToken ct)
    {
        long len = end - start; int h = (int)Math.Min(len, HeadSeconds * Rate), t = (int)Math.Min(len, TailSeconds * Rate);
        var i = new DjInfo { Version = DjInfo.Current, Start = start, End = end, Lufs = lufs }; if (len < Rate * 20) return i;
        var form = sections ? new Structure(i) : null;
        Edge Window(long at, int n) { ct.ThrowIfCancellationRequested(); return Look(read(at, n), at, lufs, form); }
        i.Head = Window(start, h); i.Tail = Window(end - t, t);
        for (long at = start + 45 * Rate; at + 80L * Rate < end; at += 42 * Rate) { var e = Window(at, 60 * Rate); if (e.Count >= 16) i.Middle.Add(e); }
        ct.ThrowIfCancellationRequested(); form?.Finish();
        return i;
    }

    internal static DjInfo AnalyseRaw(float[] mono)
    {
        float[] ReadMono(long at, int n) { var s = new float[n * 2]; for (int i = 0; i < n; i++) s[i * 2] = s[i * 2 + 1] = mono[at + i]; return s; }
        return Scan(0, mono.Length, -14, ReadMono, true, default);
    }

    static Edge Look(float[] pcm, long from, double lufs, Structure? form)
    {
        int frames = pcm.Length / 2, n = (frames - Win) / Hop; if (n < 400) return new();
        var mono = new float[frames]; for (int i = 0; i < frames; i++) mono[i] = (pcm[i * 2] + pcm[i * 2 + 1]) * .5f;
        // Attaques : hausse d'énergie, bande par bande, en échelle logarithmique.
        var edges = new int[25]; for (int b = 0; b < edges.Length; b++) edges[b] = Math.Max(b + 1, (int)(40 * Math.Pow(14000 / 40.0, b / 24.0) * Win / Rate));
        var w = new float[Win]; for (int i = 0; i < Win; i++) w[i] = .5f - .5f * MathF.Cos(2 * MathF.PI * i / Win);
        float[] re = new float[Win], im = new float[Win], prev = new float[24], on = new float[n], low = new float[n], pow = new float[n]; var bands = new float[n * 8];
        for (int f = 0; f < n; f++)
        {
            for (int i = 0; i < Win; i++) { re[i] = mono[f * Hop + i] * w[i]; im[i] = 0; } Engine.Fft(re, im);
            for (int b = 0; b < 24; b++)
            {
                float e = 0; for (int i = edges[b]; i < Math.Max(edges[b] + 1, edges[b + 1]); i++) e += re[i] * re[i] + im[i] * im[i];
                bands[f * 8 + b / 3] += e; pow[f] += e; float l = MathF.Log(1 + e * 30), up = f == 0 ? 0 : Math.Max(0, l - prev[b]); prev[b] = l; on[f] += up; if (b < 5) low[f] += up;
            }
        }
        // On retire le niveau moyen local : il reste les attaques, même pendant un fondu.
        var env = new float[n]; double run = 0; const int Half = 47; var sum = new double[n + 1]; for (int i = 0; i < n; i++) sum[i + 1] = sum[i] + on[i];
        for (int i = 0; i < n; i++) { int p = Math.Max(0, i - Half), q = Math.Min(n, i + Half + 1); double m = (sum[q] - sum[p]) / (q - p); env[i] = (float)Math.Max(0, on[i] - m) / (float)(m + .5); run += env[i]; }
        double mean = run / n; if (mean <= 1e-6) return new();

        // Tempo : répétition de ces attaques, entre 70 et 180 battements par minute.
        const double Fps = Rate / (double)Hop; int lo = (int)(Fps * 60 / 180), hi = (int)(Fps * 60 / 70); var ac = new double[hi * 4 + 2];
        for (int l = lo / 2; l < ac.Length && l < n; l++) { double s = 0; for (int i = 0; i + l < n; i++) s += env[i] * env[i + l]; ac[l] = s / (n - l); }
        double Ac(double x) { int i = (int)x; double k = x - i; return i + 1 < ac.Length ? ac[i] * (1 - k) + ac[i + 1] * k : 0; }
        double best = 0, lag = 0;
        for (double l = lo; l <= hi; l += .25) { double bpm = Fps * 60 / l, s = (Ac(l) + .5 * Ac(2 * l) + .25 * Ac(3 * l) + .25 * Ac(4 * l)) * Math.Exp(-.5 * Math.Pow(Math.Log2(bpm / 115) / .9, 2)); if (s > best) { best = s; lag = l; } }
        if (lag == 0) return new();
        double Comb(double p, double ph, int a, int b) { double s = 0; int c = 0; for (double x = ph + Math.Ceiling((a - ph) / p) * p; x < b - 1; x += p) { int i = (int)x; double k = x - i; s += env[i] * (1 - k) + env[i + 1] * k; c++; } return c == 0 ? 0 : s / c; }
        (double v, double p, double ph) top = default;
        for (double p = lag * .985; p <= lag * 1.015; p += lag * .0004) for (double ph = 0; ph < p; ph += .5) { double v = Comb(p, ph, 0, n); if (v > top.v) top = (v, p, ph); }
        for (int z = 0; z < 3; z++) { double sp = lag * .0002 / (z + 1), sh = .25 / (z + 1); var c = top; for (int i = -2; i <= 2; i++) for (int j = -2; j <= 2; j++) { double v = Comb(c.p + i * sp, c.ph + j * sh, 0, n); if (v > top.v) top = (v, c.p + i * sp, c.ph + j * sh); } }
        double period = top.p, phase = (top.ph % period + period) % period;
        // Confiance : les battements tombent sur des attaques, et au même endroit dans chaque tiers du passage.
        var offs = new double[3]; for (int k = 0; k < 3; k++) { double bv = 0, bo = 0; for (double o = -.5; o < .5; o += .03) { double v = Comb(period, phase + o * period, n * k / 3, n * (k + 1) / 3); if (v > bv) { bv = v; bo = o; } } offs[k] = bo; }
        // Un décalage d'un demi-battement ne compte pas : c'est le contretemps, la grille reste la même.
        static double Gap(double a, double b) { double x = Math.Abs(a - b) % .5; return Math.Min(x, .5 - x); }
        double spread = Math.Min(Gap(offs[0], offs[1]), Math.Min(Gap(offs[1], offs[2]), Gap(offs[0], offs[2]))); double trust = Math.Clamp((top.v / mean - 1.6) / 2.4, 0, 1) * Math.Clamp(1.5 - spread * 8, 0, 1);

        // Place du battement : là où tombent les coups, pas les charlestons.
        var (ka, kw) = Hits(mono, true); var (sa, sw) = Hits(mono, false); double per = period * Hop;
        double On(double ph, int[] at, byte[] w) { double v = 0; for (int i = 0; i < at.Length; i++) { double x = (at[i] - ph) / per; x = (x - Math.Round(x)) * per / (.018 * Rate); if (Math.Abs(x) < 3) v += w[i] * Math.Exp(-.5 * x * x); } return v; }
        if (ka.Length + sa.Length > 12) { double bv = 0, bp = phase * Hop + Win / 2; for (double ph = 0; ph < per; ph += Rate / 250.0) { double v = On(ph, ka, kw) + .7 * On(ph, sa, sw); if (v > bv) { bv = v; bp = ph; } } phase = (bp - Win / 2) / Hop; if (phase < 0) phase += period; }

        // Le coup le plus fréquent n'est pas toujours le temps : on compare la mesure, en seizièmes, aux rythmes connus.
        var turnBy = new double[4]; if (ka.Length + sa.Length > 12)
        {
            double p0 = phase * Hop + Win / 2; double[] K = new double[16], Sn = new double[16];
            void Slot(int[] at, byte[] w, double[] into) { for (int i = 0; i < at.Length; i++) { double x = (at[i] - p0) / per * 4; int q = (int)Math.Round(x); if (Math.Abs(x - q) * per / 4 < .03 * Rate) into[((q % 16) + 16) % 16] += w[i]; } }
            // Une charleston posée sur la grosse caisse ressemble à une caisse claire : elle compte moins.
            var clean = (byte[])sw.Clone(); for (int i = 0; i < sa.Length; i++) { int k = First(ka, sa[i] - .025 * Rate); if (k < ka.Length && ka[k] < sa[i] + .025 * Rate) clean[i] = (byte)(clean[i] * .35); }
            Slot(ka, kw, K); Slot(sa, clean, Sn);
            // Les charlestons reviennent partout pareil : ce fond régulier est retiré, il reste la vraie caisse claire.
            for (int odd = 0; odd < 2; odd++) { double floor = Enumerable.Range(0, 8).Select(i => Sn[i * 2 + odd]).Order().ElementAt(4); for (int i = 0; i < 8; i++) Sn[i * 2 + odd] = Math.Max(0, Sn[i * 2 + odd] - floor); } double kt = K.Sum() + 300, st = Sn.Sum() + 300; var fit = new double[16];
            for (int o = 0; o < 16; o++)
            {
                double k(int i) => K[(o + i) & 15] / kt; double s(int i) => Sn[(o + i) & 15] / st;
                double back = 2 * Math.Min(s(4) + s(12), 3 * Math.Min(s(4), s(12))), slow = 2 * s(8), dembow = 1.7 * Math.Min(s(3) + s(11), s(6) + s(14));
                fit[o] = .5 * k(0) + .6 * (k(0) + k(4) + k(8) + k(12)) + .5 * Math.Max(back, Math.Max(slow, dembow)) - .5 * s(0);
            }
            int step = 0; double bv = double.MinValue; for (int z = 0; z < 4; z++) { double v = Math.Max(Math.Max(fit[z], fit[z + 4]), Math.Max(fit[z + 8], fit[z + 12])) + (z == 0 ? .03 : 0); if (v > bv) { bv = v; step = z; } }
            phase += step * period / 4; bool wrap = phase >= period; if (wrap) phase -= period; for (int q = 0; q < 4; q++) turnBy[wrap ? (q + 1) & 3 : q] = fit[step + 4 * q];
        }

        int beats = (int)((n - 1 - phase) / period); if (beats < 16) return new();
        // Notes : une analyse plus fine en fréquence.
        int m2 = (frames - Big) / BigHop; var chroma = new float[Math.Max(1, m2) * 12]; var w2 = new float[Big]; for (int i = 0; i < Big; i++) w2[i] = .5f - .5f * MathF.Cos(2 * MathF.PI * i / Big);
        var pc = new int[Big / 2]; for (int i = 1; i < pc.Length; i++) { double hz = i * (double)Rate / Big; pc[i] = hz is < 60 or > 2000 ? -1 : ((int)Math.Round(12 * Math.Log2(hz / 440)) % 12 + 12) % 12; } pc[0] = -1;
        re = new float[Big]; im = new float[Big];
        for (int f = 0; f < m2; f++)
        {
            for (int i = 0; i < Big; i++) { re[i] = mono[f * BigHop + i] * w2[i]; im[i] = 0; }
            Engine.Fft(re, im);
            for (int i = 1; i < pc.Length && i < 400; i++) if (pc[i] >= 0) chroma[f * 12 + pc[i]] += MathF.Sqrt(MathF.Sqrt(re[i] * re[i] + im[i] * im[i]));
            if ((f & 1) == 0) form?.Voicing(from, f * BigHop + Big / 2, pcm, re, im);
        }

        var feat = new byte[beats * Edge.Size]; var acc = new double[4]; double lowMean = 1e-6; for (int i = 0; i < n; i++) lowMean += low[i] / n;
        Span<double> c12 = stackalloc double[12];
        for (int b = 0; b < beats; b++)
        {
            double x0 = phase + b * period, x1 = x0 + period; c12.Clear(); int o = b * Edge.Size;
            for (int f = Math.Max(0, (int)((x0 * Hop - Big / 4) / BigHop)); f <= (x1 * Hop - Big / 2) / BigHop && f < m2; f++) for (int k = 0; k < 12; k++) c12[k] += chroma[f * 12 + k];
            double mn = double.MaxValue, mx = 0; for (int k = 0; k < 12; k++) { mn = Math.Min(mn, c12[k]); mx = Math.Max(mx, c12[k]); }
            for (int k = 0; k < 12; k++) feat[o + k] = (byte)(mx - mn < 1e-9 ? 0 : 255 * (c12[k] - mn) / (mx - mn));
            int i0 = (int)x0, i1 = Math.Min(n, (int)x1); double tot = 0;
            for (int k = 0; k < 8; k++) { double e = 0; for (int i = i0; i < i1; i++) e += bands[i * 8 + k]; e /= Math.Max(1, i1 - i0); tot += e; feat[o + 12 + k] = Db(e, lufs); }
            feat[o + 20] = Db(tot, lufs); double hit = 0; for (int i = Math.Max(0, i0 - 2); i < Math.Min(n, i0 + 5); i++) hit = Math.Max(hit, low[i]); byte accent = (byte)Math.Min(255, hit / lowMean * 20);
            double turn = 0; if (b > 0) for (int k = 0; k < 12; k++) turn += Math.Abs(feat[o + k] - feat[o - Edge.Size + k]) / 255.0; acc[b & 3] += accent / 60.0 + turn * .6;
        }
        int down = 0; for (int k = 1; k < 4; k++) if (acc[k] > acc[down]) down = k;
        // Premier temps : le rythme d'abord ; s'il hésite, le changement de notes et de graves.
        double most = acc.Max() + 1e-9, lead = double.MinValue; for (int k = 0; k < 4; k++) { double v = turnBy[k] + .4 * acc[k] / most; if (v > lead) { lead = v; down = k; } }
        for (int i = 0; i < ka.Length; i++) ka[i] += (int)from; for (int i = 0; i < sa.Length; i++) sa[i] += (int)from;
        return new Edge { Kicks = ka, KickW = kw, Snares = sa, SnareW = sw, Bpm = Fps * 60 / period, Trust = trust, First = from + phase * Hop + Win / 2, Period = period * Hop, Down = down, Beats = feat };
    }

    /// <summary>Coups de grosse caisse (graves) ou de caisse claire (corps et claquement ensemble), à la milliseconde.</summary>
    internal static (int[] at, byte[] w) Hits(float[] mono, bool kick)
    {
        const int H = Rate / 1000; int n = mono.Length / H; if (n < 200) return (Array.Empty<int>(), Array.Empty<byte>());
        float[] Env(double lo, double hi, int smooth)
        {
            var v = (float[])mono.Clone(); Cut(v, lo, true); Cut(v, hi, false); Cut(v, hi, false); var e = new double[n + 1]; for (int i = 0; i < n; i++) { double q = 0; for (int k = 0; k < H; k++) q += v[i * H + k] * v[i * H + k]; e[i + 1] = e[i] + q / H; }
            var o = new float[n]; for (int i = 0; i < n; i++) { int p = Math.Max(0, i - smooth), q = Math.Min(n, i + smooth + 1); o[i] = (float)((e[q] - e[p]) / (q - p)); } return o;
        }
        float[][] env = kick ? new[] { Env(38, 120, 9) } : new[] { Env(190, 600, 4), Env(2000, 7000, 3) }; int d = kick ? 9 : 5; var rise = new float[n]; Array.Fill(rise, 9f); var size = new float[n]; Array.Fill(size, 1f);
        foreach (var e in env)
        {
            var sorted = (float[])e.Clone(); Array.Sort(sorted); float top = Math.Max(sorted[(int)(n * .95)], 1e-7f), low = top * .003f;
            for (int i = 0; i < n; i++) { float up = i < d || i + d >= n ? 0 : MathF.Log((e[i + d] + low) / (e[i - d] + low)); rise[i] = Math.Min(rise[i], up); float m = 0; for (int k = i; k < Math.Min(n, i + 30); k += 3) m = Math.Max(m, e[k]); size[i] = Math.Min(size[i], MathF.Min(1, MathF.Sqrt(m / top))); }
        }
        var at = new List<int>(); var w = new List<byte>(); const int Gap = 55;
        for (int i = d; i < n - d; i++)
        {
            if (rise[i] < .7f) continue; bool max = true; for (int k = Math.Max(0, i - Gap); k <= Math.Min(n - 1, i + Gap) && max; k++) if (rise[k] * size[k] > rise[i] * size[i] || (rise[k] * size[k] == rise[i] * size[i] && k < i)) max = false;
            float s = Math.Min(1, rise[i] / 2.5f) * size[i]; if (!max || s < .15f) continue; at.Add(i * H); w.Add((byte)(s * 255));
        }
        return (at.ToArray(), w.ToArray());
    }

    static void Cut(float[] v, double hz, bool high)
    {
        double w = 2 * Math.PI * hz / Rate, al = Math.Sin(w) / Math.Sqrt(2), cs = Math.Cos(w), a0 = 1 + al, b0 = (high ? 1 + cs : 1 - cs) / 2 / a0, b1 = (high ? -(1 + cs) : 1 - cs) / a0, a1 = -2 * cs / a0, a2 = (1 - al) / a0, z1 = 0, z2 = 0;
        for (int i = 0; i < v.Length; i++) { double x = v[i], y = b0 * x + z1; z1 = b1 * x - a1 * y + z2; z2 = b0 * x - a2 * y; v[i] = (float)y; }
    }

    /// <summary>Niveau rapporté au volume moyen du morceau : deux titres masterisés différemment restent comparables.</summary>
    static byte Db(double e, double lufs) => (byte)Math.Clamp((10 * Math.Log10(e / (Win * Win / 8.0) + 1e-12) - lufs + 50) * 3.2, 0, 255);

    // ---- compatibilité ----

    // Marge pour l'attaque réelle et le recalage de Fit. Un refrain certain reste entier,
    // même si Join doit essayer le deuxième ou le troisième choix.
    static double Exit(DjInfo d, double at)
    {
        double bonus = 0;
        foreach (var s in d.Sections)
        {
            if (s.Kind is not (Part.Chorus or Part.Drop) || s.Sure <= .4) continue;
            double w = Math.Clamp((s.Sure - .4) * 2, 0, 1);
            if (at > s.From + .12 * Rate && at < s.To - .12 * Rate)
                return s.Sure >= .7f ? double.NegativeInfinity : -.23 * w;
            if (at >= s.To - .12 * Rate) bonus = Math.Max(bonus, .19 * w * Math.Clamp(1 - (at - s.To) / (4 * Rate), 0, 1));
        }
        return bonus;
    }

    static double Entry(DjInfo d, double at, double length)
    {
        double bonus = 0;
        foreach (var s in d.Sections)
        {
            if (s.Sure <= .4) continue;
            double w = Math.Clamp((s.Sure - .4) * 2, 0, 1);
            if (s.Kind == Part.Intro && at < s.To) bonus = Math.Max(bonus, .09 * w);
            if (s.Kind is not (Part.Chorus or Part.Drop) || at > s.From + .12 * Rate) continue;
            double gap = (s.From - at - length) / Rate;
            bonus = Math.Max(bonus, w * (s.Kind == Part.Drop ? .23 : .16) * Math.Max(0, 1 - Math.Abs(gap) / (gap < 0 ? 1 : 5)));
        }
        return bonus;
    }

    static double VoiceRisk(DjInfo d, long at)
    {
        foreach (var s in d.Sections)
            if (at >= s.From && at < s.To) return Math.Clamp((s.Sure - .3) * 4, 0, 1) * Math.Clamp((d.VocalAt(at) - .4) * 4, 0, 1);
        return 0;
    }

    static double Music(DjInfo a, DjInfo b, long from, long to, double frames, double speed, int beats, double loop = 0, bool synced = false)
    {
        double score = Exit(a, from) + Entry(b, to, frames * speed);
        if (double.IsNegativeInfinity(Exit(a, from + frames)) || (loop > 0 && double.IsNegativeInfinity(Exit(a, from + loop)))) return double.NegativeInfinity;
        if (double.IsNegativeInfinity(score) || a.Sections.Count == 0 || b.Sections.Count == 0) return score;
        // Échantillonner le chevauchement réellement entendu, boucle et vitesse comprises.
        double clash = 0;
        for (int i = 0; i < beats; i++)
        {
            double t = (i + .5) * frames / beats;
            clash += Math.Min(VoiceRisk(a, from + (long)(loop > 0 ? t % loop : t)), VoiceRisk(b, to + (long)(t * speed)));
        }
        if (synced && clash < beats * .2)
        {
            // Quand les voix se laissent de la place, garder l'avantage du calage sur une coupe.
            double trust = 0;
            foreach (var s in a.Sections) if (s.From <= from && from < s.To) trust = s.Sure;
            foreach (var s in b.Sections) if (s.From <= to && to < s.To) score += .14 * Math.Clamp((Math.Min(s.Sure, trust) - .35) * 4, 0, 1) * (1 - 5 * clash / beats);
        }
        return score - Math.Min(.5, clash / beats * (beats >= 16 ? .95 : beats >= 12 ? .65 : .35));
    }

    static long EntryLimit(DjInfo b, int where)
    {
        long length = b.End - b.Start;
        double skip = where == 0 ? 40 * Rate : where == 1 ? Math.Min(length * .45, length - 80 * Rate) : Math.Min(length * .65, length - 60 * Rate);
        return b.Start + (skip < 0 ? 1 : (long)skip);
    }

    /// <summary>Les passages possibles, du plus au moins convaincant. À défaut, un fondu. Jamais vide.</summary>
    public static List<Blend> Places(DjInfo a, DjInfo b, Plan? how = null)
    {
        var p = how ?? new Plan(); var found = new List<(double pick, Blend m)>();
        if (!a.All().Any() || !b.All().Any()) return new() { new(0, false, 0, 0, 0, 1, 0, 0, Style: Moves.None) };
        // D'où l'on peut sortir de A, et jusqu'où l'on peut entrer dans B.
        long leave = p.Where == 0 ? 0 : p.Entered + (long)(p.Where == 1 ? Math.Max(60 * Rate, (a.End - p.Entered) * .5) : 45 * Rate); leave = Math.Max(leave, p.After);
        long enter = EntryLimit(b, p.Where);
        double tone = a.Key.With(b.Key);
        // Le geste précédent ne revient pas tout de suite : un DJ varie.
        double Vary(Moves m) => (p.Last == m ? -.12 : 0) + (p.Before == m ? -.05 : 0);
        double Where(double exit, double entry) => p.Where == 0 ? 0 : -(entry - b.Start) / Rate * (p.Where == 1 ? .0008 : 0) - (p.Where == 2 ? Math.Max(0, exit - p.Entered - 80 * Rate) / Rate * .0025 : 0);
        if ((p.Allowed & (Moves.Mix | Moves.Filter)) != 0)
        {
            if (p.Where == 0) Pairs(a.Tail, b.Head, a, b, leave, a.End, b.Start, enter, false, found);
            else foreach (var x in a.All()) { if (x.At(x.Count) < leave) continue; foreach (var y in b.All()) if (y.First < enter) Pairs(x, y, a, b, leave, a.End, b.Start, enter, true, found); }
            // Un bon passage de 4 mesures peut s'étirer : A tourne en boucle pendant que B monte, sur 8 ou 16 mesures.
            if ((p.Allowed & Moves.Roll) != 0)
                foreach (var (pick, m) in found.Where(f => f.m.Beats == 16).OrderByDescending(f => f.pick).Take(6).ToList())
                    foreach (int len in new[] { 32, 64 }) { double frames = m.Frames * len / 16; if (frames > 45.0 * Rate || m.To + frames * m.Speed > b.End - 60.0 * Rate) continue; found.Add((pick + (len == 64 ? tone > .05 ? .06 : .035 : .045), m with { Beats = len, Frames = frames, Extra = Extra.Loop })); }
            for (int i = 0; i < found.Count; i++)
            {
                // Le filtre cache les notes qui jurent ; le mélange les laisse entendre.
                var (pick, m) = found[i]; bool mix = (p.Allowed & Moves.Mix) != 0, filter = (p.Allowed & Moves.Filter) != 0; double vm = mix ? Vary(Moves.Mix) : -9, vf = filter && m.Beats >= 16 ? Vary(Moves.Filter) - .02 : -9; if (!mix && vf < -8) vf = -.05;
                var extra = m.Extra; if ((p.Allowed & Moves.Roll) == 0) extra &= ~Extra.Loop;
                // Sur un mélange court, A s'arrête net en écho : c'est plus franc qu'un fondu.
                if (m.Beats <= 16 && vm >= vf && (p.Allowed & Moves.Echo) != 0 && p.Last != Moves.Echo && a.End - m.From - m.Frames > 4 * Rate) extra |= Extra.Echo;
                m = m with { Style = vf > vm ? Moves.Filter : Moves.Mix, Extra = extra, Score = Math.Clamp(m.Score + (int)Math.Round(tone * 6), 0, 100) };
                found[i] = (pick + Math.Max(vm, vf) + Where(m.From + m.Frames, m.To) + tone * .09 + Music(a, b, m.From, m.To, m.Frames, m.Speed, m.Beats, m.Loop * m.Bass, true), m);
            }
        }
        found.RemoveAll(f => double.IsNegativeInfinity(f.pick));
        Gestures(a, b, p, leave, enter, Vary, Where, found);
        var keep = new List<Blend>(); foreach (var (pick, m) in found.OrderByDescending(f => f.pick)) { if (keep.Any(k => k.Hard == m.Hard && Math.Abs(k.From - m.From) < Rate / 4 && Math.Abs(k.To - m.To) < Rate / 4)) continue; if (keep.Count(k => k.Hard == m.Hard) >= 5) continue; keep.Add(m with { Rank = pick * 100 }); if (keep.Count == 10) break; }
        if (keep.Count > 0) return keep;
        if ((p.Allowed & (Moves.Mix | Moves.Filter)) == 0) return new() { new(0, false, 0, 0, 0, 1, 0, 0, Style: Moves.None) };
        var soft = Soft(a, b, leave, enter); return new() { soft with { Rank = soft.Score, Style = (p.Allowed & Moves.Mix) != 0 ? Moves.Mix : Moves.Filter } };
    }

    /// <summary>Un instant où l'on peut entrer ou sortir net : un premier temps, avec la force du changement à cet endroit.</summary>
    readonly record struct Cue(long At, double Force, Edge E, int Beat);

    static double Loud(Edge e, int from, int to) { from = Math.Max(0, from); to = Math.Min(e.Count, to); if (to <= from) return 0; double v = 0; for (int i = from; i < to; i++) v += e.Beats[i * Edge.Size + 20]; return v / (to - from) / 3.2; }
    static double[] Notes(Edge e, int from, int to) { var c = new double[12]; from = Math.Max(0, from); to = Math.Min(e.Count, to); for (int i = from; i < to; i++) for (int k = 0; k < 12; k++) c[k] += e.Beats[i * Edge.Size + k]; double m = c.Average(), n = 1e-9; for (int k = 0; k < 12; k++) { c[k] -= m; n += c[k] * c[k]; } n = Math.Sqrt(n); for (int k = 0; k < 12; k++) c[k] /= n; return c; }
    static double Key(double[] u, double[] v) { double s = 0; for (int k = 0; k < 12; k++) s += u[k] * v[k]; return s; }

    static List<Cue> Cues(DjInfo d, bool entry, long lo, long hi, bool any = false)
    {
        var l = new List<Cue>();
        foreach (var e in d.All())
            for (int i = e.Down; i < e.Count; i += 4)
            {
                double at = e.At(i); if (at < lo || at > hi) continue; bool open = ReferenceEquals(e, d.Head) && i < 8; if (!open && i < 8) continue; if (i > e.Count - (entry ? 8 : 1)) continue;
                double before = Loud(e, i - 8, i), after = Loud(e, i, i + 8), turn = 1 - Key(Notes(e, i - 8, i), Notes(e, i, i + 8)); int kick = -1; double near = .06 * Rate; for (int k = First(e.Kicks, at - near); k < e.Kicks.Length && e.Kicks[k] <= at + near; k++) if (kick < 0 || e.KickW[k] > e.KickW[kick]) kick = k;
                double f = entry ? (open ? .3 : .55 * Math.Clamp((after - before) / 8, 0, 1)) + .25 * Math.Clamp((after - 40) / 9, 0, 1) + (kick >= 0 ? .2 * e.KickW[kick] / 255 : 0) : .45 * Math.Clamp(Math.Abs(after - before) / 8 + turn * .8, 0, 1) + .35 * Math.Clamp((before - 40) / 9, 0, 1) + (kick >= 0 ? .2 : .05);
                // L'attaque commence un peu avant son point le plus raide.
                long cue = (long)(kick >= 0 ? e.Kicks[kick] : at) - 12 * Rate / 1000;
                double bonus = entry ? Entry(d, cue, 0) : Exit(d, cue);
                if (cue >= lo && cue <= hi && double.IsFinite(bonus)) l.Add(new(cue, f + bonus / .38, e, i));
            }
        if (any) return l.OrderBy(c => c.At).ToList();
        var keep = new List<Cue>(); foreach (var c in l.OrderByDescending(c => c.Force)) { if (c.At < 0 || keep.Any(k => Math.Abs(k.At - c.At) < 2 * Rate)) continue; keep.Add(c); if (keep.Count == 8) break; } return keep;
    }

    static void Gestures(DjInfo a, DjInfo b, Plan p, long leave, long enter, Func<Moves, double> vary, Func<double, double, double> where, List<(double pick, Blend m)> found, bool now = false)
    {
        if ((p.Allowed & ~(Moves.Mix | Moves.Filter)) == 0) return; double tone = a.Key.With(b.Key); var outs = Cues(a, false, p.Where == 0 && !now ? Math.Max(p.After, a.End - 30L * Rate) : leave, now ? leave + 9L * Rate : a.End, now); var ins = Cues(b, true, b.Start - Rate / 10, enter); if (now) outs = outs.Take(3).ToList();
        foreach (var o in outs) foreach (var i in ins)
        {
            double off = new[] { .5, 1, 2 }.Min(k => Math.Abs(i.E.Period * k / o.E.Period - 1)), key = Math.Clamp(Key(Notes(o.E, o.Beat - 8, o.Beat), Notes(i.E, i.Beat, i.Beat + 8)), 0, 1), jump = Loud(i.E, i.Beat, i.Beat + 8) - Loud(o.E, o.Beat - 8, o.Beat), calm = Math.Clamp((-jump - 4) / 8, 0, 1), basis = .36 * o.Force + .38 * i.Force + .12 * key - .12 * calm;
            void Add(Moves m, double s, int beats) { if ((p.Allowed & m) == 0) return; double late = p.Where == 0 && !now ? (a.End - o.At) / (double)Rate * .004 + (i.At - b.Start) / (double)Rate * .004 : 0; double note = 36 + 56 * Math.Clamp(s, 0, 1); found.Add((note / 100 - (now ? 0 : .07) + tone * .05 + vary(m) + where(o.At, i.At) - late, new((int)Math.Round(note), false, o.At, Math.Max(0, i.At), beats * o.E.Period, 1, o.E.Period, beats, false, m))); }
            Add(Moves.Cut, basis + .05 + .1 * Math.Clamp(1 - off / .08, 0, 1), 0);
            Add(Moves.Echo, basis + .07 + (off > .06 ? .03 : 0), off > .05 ? 2 : 0);
            Add(Moves.Roll, basis + .13 * Math.Clamp(i.Force * 1.6 - .5, 0, 1), 4);
            Add(Moves.Brake, basis + .03 + (off > .08 ? .06 : 0), 2);
        }
    }

    /// <summary>Enchaîner tout de suite : les prochains premiers temps de A, à partir de <paramref name="from"/>.</summary>
    public static List<Blend> Now(DjInfo a, DjInfo b, Plan p, long from)
    {
        var found = new List<(double pick, Blend m)>(); long enter = EntryLimit(b, p.Where);
        double Vary(Moves m) => p.Last == m ? -.12 : 0; void Look(DjInfo x) => Gestures(x, b, p, Math.Max(from, p.After), enter, Vary, (exit, _) => -(exit - from) / Rate * .02, found, true); Look(a);
        // On attend la fin du refrain si elle est toute proche. Sinon « maintenant » l'emporte : on sort en plein refrain.
        if (found.Count == 0 || found.Min(f => f.m.From) > from + 5L * Rate) { found.Clear(); Look(new DjInfo { Start = a.Start, End = a.End, Lufs = a.Lufs, Head = a.Head, Tail = a.Tail, Middle = a.Middle }); }
        return found.OrderByDescending(f => f.pick).Select(f => f.m).Take(5).ToList();
    }

    /// <summary>Vrai si le début du passage, répété en boucle, accompagne mieux B que la suite réelle de A.</summary>
    static bool Steady(Edge x, int i, int sa, Edge y, int j, int sb, int len)
    {
        var late = Notes(y, j + len * sb / 2, j + len * sb); double loop = Key(Notes(x, i, i + 16 * sa), late), real = Key(Notes(x, i + len * sa / 2, i + len * sa), late), drop = Loud(x, i, i + 16 * sa) - Loud(x, i + len * sa / 2, i + len * sa);
        return loop > real + .06 || drop > 2.5;
    }

    /// <summary>Cherche où les coups des deux morceaux tombent ensemble.</summary>
    static void Pairs(Edge x, Edge y, DjInfo a, DjInfo b, long outLo, long outHi, long inLo, long inHi, bool bars, List<(double pick, Blend m)> found)
    {
        if (x.Count < 16 || y.Count < 16) return; double inTop = Math.Min(inHi, y.At(y.Count)), low = Math.Max(inLo, y.First - y.Period);
        if (inTop <= low) return; const double Reach = .12; const int Bin = Rate / 200; var votes = new float[(int)((inTop - low) / Rate * 1.15 * 200) + 60]; var near = new float[votes.Length];
        bool structure = a.Sections.Any(s => s.Sure >= .55) || b.Sections.Any(s => s.Sure >= .55);
        foreach (var (sa, sb) in new[] { (1, 1), (2, 1), (1, 2) })
        {
            double speed = y.Period * sb / (x.Period * sa), off = Math.Abs(speed - 1); if (off > Reach) continue; double tempo = 1 - off / Reach * .7 - (sa + sb - 2) * .15;
            // Une seule mesure est une sortie de secours pour deux parties chantées.
            // Il peut aussi ne rester que trois mesures avant la prochaine frontière.
            foreach (int len in structure ? new[] { 64, 32, 16, 12, 8, 4 } : new[] { 64, 32, 16, 8 })
                for (int i = x.Count - len * sa; i >= 0; i--)
                {
                    double at = x.At(i), frames = len * sa * x.Period, cut = (a.End - at - frames) / Rate; if (bars ? at + frames < outLo : cut > 22) break; if (cut < -.1 || at < outLo || (bars && ((i - x.Down) & 3) != 0)) continue;
                    if (double.IsNegativeInfinity(Exit(a, at)) || double.IsNegativeInfinity(Exit(a, at + frames))) continue;
                    // Chaque paire de coups du même genre vote pour un décalage ; les vrais calages ressortent.
                    Array.Clear(votes); double zero = low / speed - 20 * Bin;
                    void Vote(int[] p, byte[] pw, int[] q, byte[] qw) { for (int k = First(p, at); k < p.Length && p[k] < at + frames; k++) for (int l = 0; l < q.Length; l++) { int v = (int)((q[l] / speed - (p[k] - at) - zero) / Bin); if (v < 0) continue; if (v >= votes.Length) break; votes[v] += Math.Min(pw[k], qw[l]); } }
                    Vote(x.Kicks, x.KickW, y.Kicks, y.KickW); Vote(x.Snares, x.SnareW, y.Snares, y.SnareW);
                    for (int v = 2; v < near.Length - 2; v++) near[v] = votes[v] + .8f * (votes[v - 1] + votes[v + 1]) + .4f * (votes[v - 2] + votes[v + 2]);
                    // Davantage d'options quand le phrasé peut écarter un très bon calage.
                    // Même contrôle des coups, y compris pour un départ visant précisément le drop.
                    int tries = !structure ? 5 : bars ? 8 : 14;
                    for (int go = 0; go < tries + (structure ? b.Sections.Count : 0); go++)
                    {
                        double start;
                        if (go < tries)
                        {
                            int top = 2; for (int v = 3; v < near.Length - 2; v++) if (near[v] > near[top]) top = v;
                            if (near[top] < 300) { go = tries - 1; continue; }
                            for (int v = Math.Max(0, top - 12); v < Math.Min(near.Length, top + 13); v++) near[v] = 0;
                            start = zero + (top + .5) * Bin;
                        }
                        else
                        {
                            var cue = b.Sections[go - tries]; if (cue.Kind is not (Part.Drop or Part.Chorus) || cue.Sure < .6) continue;
                            start = cue.From / speed - frames; if (start * speed < low || start * speed > inTop) continue;
                        }
                        if (Fit(x, y, at, frames, start, speed, len, len == 4) is not { } f) continue; double to = f.to, skip = (to - b.Start) / Rate; if (to < 0 || to < low - .05 * Rate || to > inTop) continue;
                        int j = (int)Math.Round((to - y.First) / y.Period); if (j < 0 || j + len * sb > y.Count) continue;
                        var (notes, sound, level) = Alike(x, i, sa, y, j, sb, len); bool same = (((i - x.Down) - (j - y.Down)) & 3) == 0, bar = same && ((i - x.Down) & 3) == 0; if (level < .15) continue;
                        double s = .4 * f.beat + .22 * notes + .12 * sound + .14 * level + .12 * tempo, note = 50 + 50 * Math.Clamp((s - .35) / .5, 0, 1), pick = note / 100 - (bars ? 0 : cut * .006 + skip * .006) + (bar ? .05 : same ? .03 : 0) + (len == 16 ? .04 : len == 32 ? .06 : len == 64 ? .07 : 0);
                        if (len == 4) { if (f.beat < .6) continue; pick -= .1; }
                        found.Add((pick, new((int)Math.Round(note), true, (long)at, (long)to, frames, f.speed, x.Period * sa, len, Extra: len >= 32 && Steady(x, i, sa, y, j, sb, len) ? Extra.Loop : Extra.None)));
                    }
                }
        }
    }

    static int First(int[] at, double from) { int i = Array.BinarySearch(at, (int)from); return i < 0 ? ~i : i; }

    /// <summary>Compare les coups un à un pour un calage donné, l'affine, et le refuse s'il dérive ou ne tient pas du début à la fin.</summary>
    static (double to, double speed, double beat)? Fit(Edge x, Edge y, double from, double frames, double start, double speed, int len, bool shortMix = false)
    {
        const double Wide = .03 * Rate; double shift = 0, slope = 0; var err = new List<(double t, double e, double w)>(); Span<double> hit = stackalloc double[4], all = stackalloc double[4];
        for (int pass = 0; pass < 3; pass++)
        {
            err.Clear(); hit.Clear(); all.Clear(); double tol = pass == 0 ? Wide : .02 * Rate; double[] both = new double[2], sum = new double[2];
            for (int kind = 0; kind < 2; kind++)
            {
                var (p, pw, q, qw) = kind == 0 ? (x.Kicks, x.KickW, y.Kicks, y.KickW) : (x.Snares, x.SnareW, y.Snares, y.SnareW); double v = speed * (1 + slope), s0 = start + shift;
                double T(int l) => q[l] / v - s0 * speed / v; int part(double t) => Math.Clamp((int)(t / frames * 4), 0, 3);
                int k = First(p, from), m = 0; while (m < q.Length && T(m) < -tol) m++;
                while (true)
                {
                    bool ha = k < p.Length && p[k] - from < frames - tol, hb = m < q.Length && T(m) < frames - tol; if (!ha && !hb) break; double ta = ha ? p[k] - from : 1e18, tb = hb ? T(m) : 1e18;
                    if (Math.Abs(ta - tb) <= tol) { double w = Math.Min(pw[k], qw[m]); err.Add((ta, tb - ta, w)); double u = pw[k] + qw[m]; both[kind] += 2 * w; sum[kind] += u; hit[part(ta)] += 2 * w; all[part(ta)] += u; k++; m++; }
                    else if (ta < tb) { sum[kind] += pw[k]; all[part(ta)] += pw[k]; k++; } else { sum[kind] += qw[m]; all[part(Math.Max(0, tb))] += qw[m]; m++; }
                }
            }
            if (err.Count < Math.Max(5, len * .4)) return null;
            double sw = 0, st = 0, se = 0, tt = 0, te = 0; foreach (var (t, e, w) in err) { sw += w; st += w * t; se += w * e; } st /= sw; se /= sw; foreach (var (t, e, w) in err) { tt += w * (t - st) * (t - st); te += w * (t - st) * (e - se); } double g = tt > 0 && len >= 16 ? Math.Clamp(te / tt, -.004, .004) : 0;
            if (pass < 2) { shift += se - g * st; slope += g; continue; }
            // Derniers contrôles : assez de coups communs, partout dans le passage, et très peu d'écart.
            double ks = sum[0] > 0 ? both[0] / sum[0] : 0, ss = sum[1] > 0 ? both[1] / sum[1] : 0, share = (both[0] + both[1]) / (sum[0] + sum[1]); var abs = err.Select(z => Math.Abs(z.e)).OrderBy(z => z).ToList();
            if (ks < .35 || share < (shortMix ? .6 : len == 8 ? .5 : .42) || abs[abs.Count / 2] > .009 * Rate || Math.Abs(g) * frames > .01 * Rate) return null; for (int z = 0; z < 4; z++) if (all[z] < 1 || hit[z] / all[z] < .2) return null;
            return ((start + shift) * speed, speed * (1 + slope), Math.Clamp((.6 * ks + .4 * Math.Max(ss, .5 * ks) - .4) / .5, 0, 1));
        }
        return null;
    }

    /// <summary>Sans calage possible. Si l'un des deux morceaux n'a pas de batterie à cet endroit, rien ne peut se décaler : le mélange reste propre.</summary>
    static Blend Soft(DjInfo a, DjInfo b, long leave, long enter)
    {
        Edge x = a.Tail, y = b.Head; double top = double.MinValue; Blend best = new(0, false, 0, 0, 0, 1, 0, 0);
        double Drum(Edge e, double from, double frames, int beats) { double v = 0; for (int k = First(e.Kicks, from); k < e.Kicks.Length && e.Kicks[k] < from + frames; k++) v += e.KickW[k]; for (int k = First(e.Snares, from); k < e.Snares.Length && e.Snares[k] < from + frames; k++) v += e.SnareW[k]; return v / 255 / beats; }
        foreach (int len in new[] { 16, 8 }) for (int i = x.Count - len; i >= 0; i--)
        {
            double frames = len * x.Period, cut = (a.End - x.At(i) - frames) / Rate; if (cut > 18 || x.At(i) < leave) break; if (cut < -.1) continue; bool quiet = Drum(x, x.At(i), frames, len) < .12;
            for (int j = 0; j + len <= y.Count; j++)
            {
                double skip = (y.At(j) - b.Start) / Rate; if (skip > 10) break; bool calm = quiet || Drum(y, y.At(j), frames, len) < .12; var (notes, sound, level) = Alike(x, i, 1, y, j, 1, len); calm &= notes > .55 && level > .2;
                if (y.At(j) > enter) break;
                double s = .5 * notes + .25 * sound + .25 * level, pick = s + (calm ? .3 : 0) - cut * .01 - skip * .01 + Music(a, b, (long)x.At(i), (long)y.At(j), frames, 1, len);
                if (pick <= top) continue; top = pick; best = new((int)Math.Round(100 * Math.Clamp((s - .3) / .6, 0, 1) * (calm ? .75 : .5)), false, (long)x.At(i), (long)y.At(j), frames, 1, x.Period, len, calm);
            }
        }
        return best;
    }

    static (double notes, double sound, double level) Alike(Edge x, int i, int sa, Edge y, int j, int sb, int len)
    {
        double notes = 0, sound = 0, ea = 0, eb = 0; int q = len / 4;
        for (int k = 0; k < len; k++)
        {
            int p = (i + k * sa) * Edge.Size, r = (j + k * sb) * Edge.Size; double mx = 0, my = 0, xy = 0, xx = 0, yy = 0;
            for (int c = 0; c < 12; c++) { mx += x.Beats[p + c]; my += y.Beats[r + c]; } mx /= 12; my /= 12;
            for (int c = 0; c < 12; c++) { double u = x.Beats[p + c] - mx, v = y.Beats[r + c] - my; xy += u * v; xx += u * u; yy += v * v; }
            if (xx > 0 && yy > 0) notes += xy / Math.Sqrt(xx * yy);
            double d = 0, shift = (x.Beats[p + 20] - y.Beats[r + 20]); for (int c = 12; c < 20; c++) d += Math.Abs(x.Beats[p + c] - y.Beats[r + c] - shift); sound += d / 8 / 3.2;
            if (k < q) ea += x.Beats[p + 20]; if (k >= len - q) eb += y.Beats[r + 20];
        }
        // Volume : avant et après le passage, et ni l'un ni l'autre presque muet.
        double la = ea / q / 3.2, lb = eb / q / 3.2, level = Math.Clamp(1 - Math.Abs(la - lb) / 14, 0, 1) * Math.Clamp((Math.Min(la, lb) - 22) / 14, 0, 1);
        return (Math.Clamp((notes / len + .1) / .8, 0, 1), Math.Clamp(1 - sound / len / 14, 0, 1), level);
    }

    // ---- mélange ----

    /// <summary>Mélange le passage d'avance : battements calés, une seule ligne de basse à la fois, puis retour de B à sa vitesse normale.</summary>
    public static Bridge Render(TrackData a, TrackData b, Blend m, float gainA, float gainB, bool force = false)
    {
        if (m.Hard) return Gesture(a, b, m, gainA, gainB);
        int n = (int)Math.Round(m.Frames), glide = Math.Abs(m.Speed - 1) < .0005 ? 0 : Rate * 8, beat = (int)m.Bass, tap = beat * 3 / 4, all = n + Math.Max(glide, (m.Extra & Extra.Echo) != 0 ? 7 * tap : 0) + Rate / 10;
        var x = Read(a, m.From, n); if (m.Loop > 0) Looped(x, n, m.Loop * m.Bass);
        // La grille de l'analyse est bonne à quelques centièmes près : les attaques des deux sons donnent le calage exact.
        var src = Read(b, m.To, (int)(all * Math.Max(1, m.Speed)) + Rate);
        var (y, used) = glide == 0 ? (src.AsSpan(0, all * 2).ToArray(), (long)all) : Stretch(src, all, t => t < n ? m.Speed : m.Speed + (1 - m.Speed) * Math.Min(1, (t - n) / (double)glide));
        // Contrôle sur le son réellement obtenu : les coups doivent encore tomber ensemble.
        bool tight = !m.Synced || (Together(x, y, n) && Spectrum(x, y, n, m.Bass)); if (!tight && !force) return new Bridge { A = a.Id, B = b.Id, OutAt = m.From, From = m.To, To = m.To, Tight = false };
        Heard?.Invoke(x, y, n);
        if (m.Style == Moves.Filter) Sweep(x, n); var lx = Low(x, n); var ly = Low(y, n); var now = m.At(0);
        for (int i = 0; i < all; i++)
        {
            if (i < n) { if ((i & 7) == 0) now = m.At(i / (double)n); } else now = new(0, 0, 0, 1, 1);
            float ha = (float)now.VolA, ba = (float)now.BassA, hb = (float)now.VolB, bb = (float)now.BassB, stop = Math.Min(1, (n - i) / 144f);
            for (int c = 0; c < 2; c++)
            {
                int k = i * 2 + c; float v = y[k] * gainB;
                if (i < n) { float l = ly[k] * gainB, g = lx[k] * gainA; v = (v - l) * hb + l * bb + ((x[k] * gainA - g) * ha + g * ba) * stop; }
                y[k] = v;
            }
        }
        if ((m.Extra & Extra.Echo) != 0)
        {
            var wet = new float[2][]; for (int c = 0; c < 2; c++) { wet[c] = new float[beat]; for (int i = 0; i < beat; i++) wet[c][i] = (x[(n - beat + i) * 2 + c] - lx[(n - beat + i) * 2 + c]) * gainA * .7f; }
            for (int k = 0; k < 6; k++) { foreach (var w in wet) Cut(w, 200 + 90 * k, true); float g = .7f * MathF.Pow(.62f, k); for (int i = 0; i < beat; i++) { int at = n + k * tap + i; if (at >= all) break; float e = Math.Min(1, Math.Min(i, beat - 1 - i) / 240f) * g; for (int c = 0; c < 2; c++) y[at * 2 + c] += wet[c][i] * e; } }
        }
        return new Bridge { A = a.Id, B = b.Id, Pcm = y, OutAt = m.From, From = m.To, To = m.To + used, Overlap = m.Seconds, Style = m.Style, Mix = m, Length = n, Tight = tight };
    }

    /// <summary>Essaie les endroits possibles jusqu'à en trouver un où les battements tombent ensemble. Null si aucun.</summary>
    public static (Blend m, Bridge g)? Join(TrackData a, TrackData b, List<Blend> places, float gainA, float gainB, double after = 0)
    {
        foreach (var m in places) { if (!m.Ready || m.From / (double)Rate < after) continue; var g = Render(a, b, m, gainA, gainB, m.Mine); if (g.Tight || m.Mine) return (m, g); if (m.Loop > 0) { var flat = m with { Extra = m.Extra & ~Extra.Loop }; g = Render(a, b, flat, gainA, gainB); if (g.Tight) return (flat, g); } }
        return null;
    }

    /// <summary>Pour les essais : les deux sons calés, avant mélange.</summary>
    [ThreadStatic] internal static Action<float[], float[], int>? Heard;

    /// <summary>Second avis, par spectre : dans chaque moitié, les attaques collent mieux ici qu'ailleurs dans le battement, à 20 ms près.</summary>
    static bool Spectrum(float[] x, float[] y, int n, double beat)
    {
        const int W = 1024, H = 120; int c = (n - W) / H; var w = new float[W]; for (int i = 0; i < W; i++) w[i] = .5f - .5f * MathF.Cos(2 * MathF.PI * i / W);
        float[][] On(float[] p, int from)
        {
            var o = new[] { new float[c], new float[c] }; var re = new float[W]; var im = new float[W]; var last = new float[4, W / 2];
            for (int f = 0; f < c; f++)
            {
                for (int i = 0; i < W; i++) { int k = (from + f * H + i) * 2; re[i] = (p[k] + p[k + 1]) * w[i]; im[i] = 0; } Engine.Fft(re, im);
                for (int i = 1; i < 300; i++) { float m = MathF.Log(1 + 4 * MathF.Sqrt(re[i] * re[i] + im[i] * im[i])); float up = f > 3 ? Math.Max(0, m - last[f & 3, i]) : 0; last[f & 3, i] = m; if (i < 4) o[0][f] += up; else o[1][f] += up; }
            }
            return o;
        }
        var u = On(x, 0); var v = On(y, 0); int r = (int)(beat * .6 / H); double[] Half(int a, int b)
        {
            var s = new double[2 * r + 1]; for (int q = 0; q < 2; q++) { double ma = 0, mb = 0, pa = 1e-9, pb = 1e-9; for (int i = a; i < b; i++) { ma += u[q][i]; mb += v[q][i]; } ma /= b - a; mb /= b - a; for (int i = a; i < b; i++) { pa += Math.Pow(u[q][i] - ma, 2); pb += Math.Pow(v[q][i] - mb, 2); } double g = 1 / Math.Sqrt(pa * pb); for (int d = -r; d <= r; d++) for (int i = a; i < b; i++) { int z = i + d; if (z >= 0 && z < c) s[d + r] += (u[q][i] - ma) * (v[q][z] - mb) * g; } } return s;
        }
        (bool ok, double ms) Near(double[] s) { int at = r; for (int d = r - 24; d <= r + 24; d++) if (s[d] > s[at]) at = d; return (s[at] > .8 * s.Max() && Math.Abs(at - r) <= 8, (at - r) * 2.5); }
        var p1 = Near(Half(0, c / 2)); var p2 = Near(Half(c / 2, c)); return p1.ok && p2.ok;
    }

    static bool Together(float[] x, float[] y, int n)
    {
        float[] Mono(float[] p) { var o = new float[n]; for (int i = 0; i < n; i++) o[i] = (p[i * 2] + p[i * 2 + 1]) * .5f; return o; }
        float[] u = Mono(x), v = Mono(y); var err = new List<double>(); double hit = 0, all = 0;
        foreach (bool kick in new[] { true, false })
        {
            var (p, pw) = Hits(u, kick); var (q, qw) = Hits(v, kick); foreach (var w in pw) all += w; foreach (var w in qw) all += w;
            for (int i = 0, j = 0; i < p.Length && j < q.Length;) { int d = q[j] - p[i]; if (Math.Abs(d) <= Rate / 40) { err.Add(Math.Abs(d)); hit += 2 * Math.Min(pw[i], qw[j]); i++; j++; } else if (d > 0) i++; else j++; }
        }
        if (err.Count < 4) return false; err.Sort(); return hit / all >= .36 && err[err.Count / 2] <= .011 * Rate;
    }

    /// <summary>Répète le début de A ; chaque reprise est raccordée en 5 ms.</summary>
    static void Looped(float[] x, int n, double length)
    {
        const int Seam = 240; int len = (int)Math.Round(length); if (len + Seam >= n) return; var head = x.AsSpan(0, (len + Seam) * 2).ToArray();
        for (int i = len; i < n; i++) { int k = (int)(i / length), at = Math.Clamp(i - (int)Math.Round(k * length), 0, len); float f = Math.Min(1, at / (float)Seam); for (int c = 0; c < 2; c++) x[i * 2 + c] = f >= 1 ? head[at * 2 + c] : head[at * 2 + c] * f + head[(len + at) * 2 + c] * (1 - f); }
    }

    // ---- retouche à la main ----

    /// <summary>La mesure la plus proche d'un instant, sur la grille la mieux placée.</summary>
    static (Edge e, int beat)? Bar(DjInfo d, double at, double need)
    {
        Edge? best = null; double top = double.MinValue; foreach (var e in d.All()) { double lo = e.First, hi = e.At(e.Count), v = -Math.Max(0, lo - at) - Math.Max(0, at + need - hi) + (at >= lo && at <= hi ? 10.0 * Rate : 0) + e.Trust * Rate; if (v > top) { top = v; best = e; } }
        if (best == null) return null; int bar = (int)Math.Round(((at - best.First) / best.Period - best.Down) / 4); while (best.At(best.Down + bar * 4) < d.Start - .06 * Rate) bar++; return (best, best.Down + bar * 4);
    }
    /// <summary>Le coup de grosse caisse sur ce temps, ou le temps lui-même.</summary>
    static long Strike(Edge e, int beat)
    {
        double at = e.At(beat), near = .06 * Rate; int kick = -1; for (int k = First(e.Kicks, at - near); k < e.Kicks.Length && e.Kicks[k] <= at + near; k++) if (kick < 0 || e.KickW[k] > e.KickW[kick]) kick = k; return Math.Max(0, (long)(kick >= 0 ? e.Kicks[kick] : at) - 12 * Rate / 1000);
    }

    /// <summary>Durée d'une mesure autour de cet instant.</summary>
    public static double BarAt(DjInfo d, double at) => Bar(d, at, 0) is { } b ? b.e.Period * 4 : 2.0 * Rate;
    /// <summary>Faux si les tempos sont trop éloignés pour que les deux titres jouent ensemble.</summary>
    public static bool CanMix(DjInfo a, DjInfo b, Touch t) => Bar(a, t.From, 0) is { } x && Bar(b, t.To, 0) is { } y && Ratio(x.e, y.e) != null;
    static (int sa, int sb, double speed)? Ratio(Edge x, Edge y) { (int, int, double)? r = null; double off = .1201; foreach (var (sa, sb) in new[] { (1, 1), (2, 1), (1, 2) }) { double v = y.Period * sb / (x.Period * sa); if (Math.Abs(v - 1) < off) { off = Math.Abs(v - 1); r = (sa, sb, v); } } return r; }

    /// <summary>Construit le passage voulu, recalé sur les mesures et sur les coups de batterie. Null si c'est impossible.</summary>
    public static Blend? Make(DjInfo a, DjInfo b, Touch t)
    {
        bool hard = t.Style is Moves.Cut or Moves.Echo or Moves.Roll or Moves.Brake; if (Bar(a, t.From, 0) is not { } x || Bar(b, t.To, 0) is not { } y) return null;
        if (hard)
        {
            while (x.e.At(x.beat) > a.End - Rate) x.beat -= 4; while (y.e.At(y.beat) > b.End - 20.0 * Rate) y.beat -= 4; double off = new[] { .5, 1, 2 }.Min(k => Math.Abs(y.e.Period * k / x.e.Period - 1)); int beats = t.Style switch { Moves.Echo => off > .05 ? 2 : 0, Moves.Roll => 4, Moves.Brake => 2, _ => 0 };
            return new(0, false, Strike(x.e, x.beat), Strike(y.e, y.beat), beats * x.e.Period, 1, x.e.Period, beats, false, t.Style, 0, Extra.None, true);
        }
        if (Ratio(x.e, y.e) is not { } q) return null; var draft = new Blend(0, true, 0, 0, 0, q.speed, x.e.Period * q.sa, t.Beats, false, t.Style, 0, t.Extra, true); double frames = t.Beats * draft.Bass, need = draft.Loop > 0 ? draft.Loop * draft.Bass + Rate / 100 : frames;
        if (Bar(a, t.From, need) is { } x2 && Math.Abs(x2.e.Period / x.e.Period - 1) < .01) { x = x2; frames = t.Beats * x.e.Period * q.sa; } while (x.beat >= 4 && x.e.At(x.beat) + need > a.End) x.beat -= 4; while (y.beat >= 4 && y.e.At(y.beat) + frames * q.speed > b.End - 15.0 * Rate) y.beat -= 4;
        double at = x.e.At(x.beat), to = y.e.At(y.beat), speed = y.e.Period * q.sb / (x.e.Period * q.sa); if (at < 0 || to < 0) return null;
        if (Fit(x.e, y.e, at, Math.Min(frames, Math.Max(need, 8 * draft.Bass)), to / speed, speed, Math.Min(t.Beats, 16)) is { } f && Math.Abs(f.to - to) < .06 * Rate) { to = f.to; speed = f.speed; }
        return draft with { From = (long)at, To = (long)Math.Max(0, to), Frames = frames, Speed = speed, Bass = x.e.Period * q.sa };
    }

    /// <summary>Relief du son pour l'affichage : graves, voix et aigus, de 0 à 255, colonne par colonne.</summary>
    public static byte[] Relief(TrackData d, long from, long to, int cols)
    {
        var o = new byte[cols * 3]; long start = Math.Max(0, from); int n = (int)Math.Max(0, Math.Min(to, d.Frames) - start); if (n <= 0) return o; var p = Read(d, start, n); double a1 = 1 - Math.Exp(-2 * Math.PI * 180 / Rate), a2 = 1 - Math.Exp(-2 * Math.PI * 2500 / Rate), l = 0, m = 0; var top = new double[3]; int col = -1;
        void Put() { if (col >= 0 && col < cols) for (int k = 0; k < 3; k++) o[col * 3 + k] = (byte)Math.Clamp(top[k] * 255, 0, 255); Array.Clear(top); }
        for (int i = 0; i < n; i++) { double v = (p[i * 2] + p[i * 2 + 1]) * .5; l += a1 * (v - l); m += a2 * (v - m); int c = (int)((start + i - from) * cols / (double)(to - from)); if (c != col) { Put(); col = c; } top[0] = Math.Max(top[0], Math.Abs(l)); top[1] = Math.Max(top[1], Math.Abs(m - l)); top[2] = Math.Max(top[2], Math.Abs(v - m)); } Put(); return o;
    }

    /// <summary>Filtre qui monte sur A : ses graves puis son corps s'effacent, il ne reste que l'air.</summary>
    static void Sweep(float[] x, int n)
    {
        for (int c = 0; c < 2; c++)
        {
            double s1 = 0, s2 = 0, g = 0, k = 1.1, h = 0;
            for (int i = 0; i < n; i++)
            {
                if ((i & 31) == 0) { double u = i / (double)n; g = Math.Tan(Math.PI * 25 * Math.Pow(160, Math.Clamp(u / .85, 0, 1)) / Rate); h = 1 / (1 + g * (g + k)); }
                double v = x[i * 2 + c], hp = (v - (g + k) * s1 - s2) * h, bp = g * hp + s1; s1 = g * hp + bp; double lp = g * bp + s2; s2 = g * bp + lp; x[i * 2 + c] = (float)hp;
            }
        }
    }

    /// <summary>Coupe, écho, boucle ou freinage : A s'arrête net sur un premier temps, B part à pleine force.</summary>
    static Bridge Gesture(TrackData a, TrackData b, Blend m, float gainA, float gainB)
    {
        // Le passage commence 30 ms avant la coupe, avec A inchangé : le raccord du lecteur n'adoucit pas l'attaque de B.
        int lead = Rate * 30 / 1000, beat = (int)m.Bass, back = (int)Math.Min(m.From, Math.Max(beat, lead)), tap = beat * 3 / 4; lead = Math.Min(lead, back);
        int wait = m.Style switch { Moves.Echo => m.Beats * beat, Moves.Roll => 4 * beat, Moves.Brake => beat * 3 / 2 + Rate / 16, _ => 0 }, body = m.Style == Moves.Echo ? 6 * tap : Rate / 2, all = lead + wait + body;
        var x = Read(a, m.From - back, back + Math.Max(beat * 2, Rate / 4)); var y = Read(b, m.To, body); var o = new float[all * 2]; const int Edge = 144;
        float X(double at, int c) { int i = (int)at; if (i < 0 || (i + 1) * 2 + c >= x.Length) return 0; float f = (float)(at - i); return (x[i * 2 + c] * (1 - f) + x[(i + 1) * 2 + c] * f) * gainA; }
        for (int i = 0; i < lead + Edge && i < all; i++) { if (m.Style != Moves.Cut && m.Style != Moves.Echo && i >= lead) break; float g = i < lead ? 1 : 1 - (i - lead) / (float)Edge; for (int c = 0; c < 2; c++) o[i * 2 + c] = X(back - lead + i, c) * g; }
        if (m.Style == Moves.Echo)
        {
            // Le dernier battement de A rebondit, de plus en plus loin et de plus en plus clair.
            var wet = new float[2][]; for (int c = 0; c < 2; c++) { wet[c] = new float[beat]; for (int i = 0; i < beat; i++) wet[c][i] = X(back - beat + i, c); }
            for (int k = 0; k < 6; k++) { foreach (var w in wet) Cut(w, 120 + 70 * k, true); float g = .95f * MathF.Pow(.68f, k); for (int i = 0; i < beat; i++) { int at = lead + k * tap + i; if (at >= all) break; float e = Math.Min(1, Math.Min(i, beat - 1 - i) / 240f) * g * Math.Min(1, (all - at) / 4800f); for (int c = 0; c < 2; c++) o[at * 2 + c] += wet[c][i] * e; } }
        }
        else if (m.Style == Moves.Roll)
        {
            // Un battement en boucle, puis un demi, puis un quart ; le filtre monte jusqu'au départ de B.
            int at = 0; foreach (int part in new[] { 1, 1, 2, 2, 4, 4, 4, 4 }) { int len = beat / part; for (int i = 0; i < len && at < wait; i++, at++) { float e = Math.Min(1, Math.Min(i + 1, len - i) / 96f); if (at < 96 && part == 1) e = Math.Min(1, (len - i) / 96f); for (int c = 0; c < 2; c++) o[(lead + at) * 2 + c] = X(back + i, c) * e; } }
            for (int c = 0; c < 2; c++) { double s1 = 0, s2 = 0, g = 0, h = 0; for (int i = 0; i < wait; i++) { if ((i & 31) == 0) { g = Math.Tan(Math.PI * 25 * Math.Pow(36, i / (double)wait) / Rate); h = 1 / (1 + g * (g + 1.2)); } int z = (lead + i) * 2 + c; double v = o[z], hp = (v - (g + 1.2) * s1 - s2) * h, bp = g * hp + s1; s1 = g * hp + bp; double lp = g * bp + s2; s2 = g * bp + lp; o[z] = (float)hp * (1 - .25f * i / wait); } }
        }
        else if (m.Style == Moves.Brake)
        {
            int stop = beat * 3 / 2; double pos = back; for (int i = 0; i < stop; i++) { double u = i / (double)stop, v = Math.Pow(1 - u, 1.4); for (int c = 0; c < 2; c++) o[(lead + i) * 2 + c] = X(pos, c) * (float)Math.Min(1, v * 4); pos += v; }
        }
        for (int i = 0; i < body; i++) { float e = Math.Min(1, (i + 1) / 72f); for (int c = 0; c < 2; c++) o[(lead + wait + i) * 2 + c] += y[i * 2 + c] * gainB * e; }
        return new Bridge { A = a.Id, B = b.Id, Pcm = o, OutAt = m.From - lead, From = Math.Max(0, m.To - lead - wait), To = m.To + body, Overlap = .4, Style = m.Style, Mix = m, Lead = lead, Length = wait };
    }

    /// <summary>Graves sous 180 Hz, filtrés dans les deux sens pour ne pas les décaler.</summary>
    static float[] Low(float[] pcm, int frames)
    {
        var o = new float[frames * 2]; Array.Copy(pcm, o, Math.Min(pcm.Length, o.Length)); double w = 2 * Math.PI * 180 / Rate, al = Math.Sin(w) / Math.Sqrt(2), cs = Math.Cos(w), a0 = 1 + al, b0 = (1 - cs) / 2 / a0, b1 = (1 - cs) / a0, a1 = -2 * cs / a0, a2 = (1 - al) / a0;
        for (int c = 0; c < 2; c++)
        {
            double z1 = 0, z2 = 0; for (int i = 0; i < frames; i++) { int k = i * 2 + c; double x = o[k], y = b0 * x + z1; z1 = b1 * x - a1 * y + z2; z2 = b0 * x - a2 * y; o[k] = (float)y; }
            z1 = z2 = 0; for (int i = frames - 1; i >= 0; i--) { int k = i * 2 + c; double x = o[k], y = b0 * x + z1; z1 = b1 * x - a1 * y + z2; z2 = b0 * x - a2 * y; o[k] = (float)y; }
        }
        return o;
    }

    /// <summary>Change la vitesse sans changer la note (WSOLA). Rend aussi le nombre d'images lues dans la source.</summary>
    static (float[] pcm, long used) Stretch(float[] src, int frames, Func<int, double> speed)
    {
        const int H = 960, Seek = 300; int total = src.Length / 2; var o = new float[frames * 2]; double pos = 0; int at = 0; var fade = new float[H]; for (int i = 0; i < H; i++) fade[i] = .5f - .5f * MathF.Cos(MathF.PI * (i + .5f) / H);
        for (int f = 0; f < frames; f += H)
        {
            // « next » prolonge exactement ce qui vient d'être écrit ; on cherche près de la position voulue le morceau qui s'y raccorde.
            int next = at; double v = speed(f); int want = (int)Math.Round(pos), pick = next;
            if (f > 0 && (Math.Abs(v - 1) > 1e-6 || Math.Abs(want - next) > Seek))
            {
                double top = double.MinValue;
                for (int d = -Seek; d <= Seek; d += 4) { int p = want + d; if (p < 0 || p + H > total || next + H > total) continue; double s = 0, e = 1e-6; for (int i = 0; i < H; i += 6) { float g = src[(p + i) * 2] + src[(p + i) * 2 + 1], r = src[(next + i) * 2] + src[(next + i) * 2 + 1]; s += g * r; e += g * g; } s /= Math.Sqrt(e); s *= 1 - Math.Abs(d) / (Seek * 20.0); if (s > top) { top = s; pick = p; } }
            }
            for (int i = 0; i < H && f + i < frames; i++) for (int c = 0; c < 2; c++) { int p = (pick + i) * 2 + c, r = (next + i) * 2 + c; float g = p < src.Length ? src[p] : 0, q = r < src.Length ? src[r] : 0; o[(f + i) * 2 + c] = q + (g - q) * fade[i]; }
            at = pick + Math.Min(H, frames - f); pos += H * v;
        }
        return (o, at);
    }
}
