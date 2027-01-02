using System;
using System.Collections.Generic;
using System.Linq;

namespace Hibiki.Audio;

public enum Part { Intro, Verse, Chorus, Break, Drop, Outro }

/// <summary>Intervalle [From, To[ en trames à 48 kHz. Énergie relative au titre, probabilité de voix et confiance dans le rôle, de 0 à 1.</summary>
public sealed record Section(long From, long To, Part Kind, float Energy, float Vocal, float Sure);

/// <summary>Observations temporaires de l'analyse. Aucun spectre ni son conservé dans DjInfo.</summary>
internal sealed class Structure(DjInfo song)
{
    const int Rate = TrackData.Rate;
    static double Unit(double x) => Math.Clamp(x, 0, 1);
    struct Second
    {
        public double Sum, Squares, Presence;
        public int Count;
        public readonly double Vocal()
        {
            if (Count < 4) return 0;
            double modulation = Math.Sqrt(Math.Max(0, Squares / Count - Math.Pow(Sum / Count, 2)));
            return Unit(Presence / Count * (.12 + .95 * Unit((modulation - .35) / 2.8)));
        }
    }
    readonly Second[] voice = new Second[(song.End - song.Start) / Rate + 1];

    // Sur la grande FFT déjà faite pour les notes, chercher une série harmonique (fondamentale 90-400 Hz).
    // Écarter les sons purs, les cymbales, et les nappes surtout latérales. Ce n'est pas une séparation de sources.
    public void Voicing(long from, int at, float[] pcm, float[] re, float[] im)
    {
        Span<float> mag = stackalloc float[600]; double mid = 0, total = 1e-8, max = 0;
        for (int i = 7; i < 600; i++)
        {
            double q = re[i] * re[i] + im[i] * im[i]; mag[i] = (float)q; total += q;
            if (i is >= 51 and <= 580) { mid += q; max = Math.Max(max, q); }
        }
        ref var s = ref voice[(from + at - song.Start) / Rate];
        double db = 10 * Math.Log10(1 + mid); s.Count++; s.Sum += db; s.Squares += db * db;
        if (mid < 1 || mid < total * .012) return;
        double harmonic = 0;
        for (int f = 16; f <= 68; f++)
        {
            double sum = 0, peak = 0;
            for (int h = (51 + f - 1) / f; h <= 13 && h * f <= 580; h++)
            {
                int i = h * f, w = 1 + h / 3; double p = 0;
                for (int k = i - w; k <= i + w; k++) p = Math.Max(p, mag[k]);
                sum += p; peak = Math.Max(peak, p);
            }
            harmonic = Math.Max(harmonic, (sum - peak) / mid);
        }
        double center = 0, side = 0;
        for (int k = (at - 1024) * 2; k < (at + 1024) * 2; k += 12)
        {
            // Différence entre deux moyennes courtes pour atténuer graves et extrême aigu.
            double l = pcm[k] + pcm[k + 4] - pcm[k + 14] - pcm[k + 18], r = pcm[k + 1] + pcm[k + 5] - pcm[k + 15] - pcm[k + 19];
            center += (l + r) * (l + r); side += (l - r) * (l - r);
        }
        s.Presence += Unit((mid / total - .012) * 8) * Unit((center / (center + side + 1e-9) - .35) * 2)
            * Unit((harmonic - .018) * 11) * Unit((.64 - max / mid) * 5);
    }

    sealed class Bar(long at)
    {
        public readonly long At = at;
        public readonly double[] Notes = new double[12], Bands = new double[8];
        public double Level, Bass, Vocal, Trust;
    }

    // Une seule grille dans les zones communes. Suivre le tempo local, sans additionner les erreurs d'arrondi.
    List<Bar> Grid()
    {
        var edges = song.All().ToArray(); var bars = new List<Bar>();
        if (edges.Length == 0) return bars;
        double next = edges[0].At(edges[0].Down);
        while (next < song.End)
        {
            var e = edges.MaxBy(x => Math.Min(8, Math.Min(next - x.First, x.At(x.Count) - next) / Rate) + x.Trust * 3)!;
            int b = e.Down + 4 * (int)Math.Round(((next - e.First) / e.Period - e.Down) / 4);
            long at = (long)e.At(b);
            if (bars.Count > 0 && at <= bars[^1].At + Rate) { b += 4; at = (long)e.At(b); }
            if (at >= song.End) break;
            next = e.At(b + 4);
            var row = new Bar(bars.Count == 0 ? song.Start : at);
            int i0 = Math.Max(0, b), i1 = Math.Min(e.Count, b + 4);
            if (i1 <= i0) continue;
            row.Trust = e.Trust;
            for (int i = i0; i < i1; i++)
            {
                int o = i * Edge.Size;
                for (int k = 0; k < 12; k++) row.Notes[k] += e.Beats[o + k];
                for (int k = 0; k < 8; k++) row.Bands[k] += e.Beats[o + 12 + k] / (3.2 * (i1 - i0));
                row.Level += e.Beats[o + 20] / (3.2 * (i1 - i0));
            }
            row.Bass = row.Bands[0];
            for (int i = 0; i < 8; i++) row.Bands[i] = Math.Max(-30, row.Bands[i] - row.Level);
            double mean = row.Notes.Average(), norm = Math.Sqrt(row.Notes.Sum(x => (x - mean) * (x - mean)) + 1);
            for (int i = 0; i < 12; i++) row.Notes[i] = (row.Notes[i] - mean) / norm;
            int count = 0;
            for (long t = row.At; t < Math.Min(next, song.End); t += Rate / 4) { row.Vocal += voice[(t - song.Start) / Rate].Vocal(); count++; }
            row.Vocal /= Math.Max(1, count); bars.Add(row);
        }
        return bars;
    }

    static double Similar(Bar a, Bar b)
    {
        double dot = 0, diff = 0;
        for (int k = 0; k < 12; k++) dot += a.Notes[k] * b.Notes[k];
        for (int k = 0; k < 8; k++) diff += Math.Abs(a.Bands[k] - b.Bands[k]);
        return .62 * dot + .28 * Unit(1 - diff / 60) + .1 * Unit(1 - Math.Abs(a.Level - b.Level) / 8);
    }

    public void Finish()
    {
        var bars = Grid(); int n = bars.Count;
        if (n < 8) return;
        song.Voice = new byte[(voice.Length + 3) / 4];
        for (int i = 0; i < voice.Length; i += 2)
        {
            double v = voice[i].Vocal();
            if (i + 1 < voice.Length) v = (v + voice[i + 1].Vocal()) / 2;
            song.Voice[i / 4] |= (byte)((int)Math.Round(15 * v) << (i % 4 * 2));
        }
        double Mean(int a, int b, Func<Bar, double> f)
        {
            double sum = 0; for (int i = a; i < b; i++) sum += f(bars[i]); return sum / (b - a);
        }
        double Change(int i, int span)
        {
            double Delta(Func<Bar, double> f) => Math.Abs(Mean(i, i + span, f) - Mean(i - span, i, f));
            double color = 0, chord = 0;
            for (int k = 0; k < 8; k++) color += Delta(x => x.Bands[k]);
            for (int k = 0; k < 12; k++) chord += Math.Pow(Delta(x => x.Notes[k]), 2);
            return .32 * Unit(Delta(x => x.Level) / 6) + .22 * Unit(Delta(x => x.Bass) / 10) +
                .28 * Unit(color / 42) + .1 * Unit(chord) + .08 * Unit(Delta(x => x.Vocal) * 2);
        }
        // Contraste à deux échelles. Les changements sur la même phase de phrase se renforcent.
        var change = new double[n + 1]; var phases = new double[4];
        for (int i = 3; i <= n - 3; i++)
        {
            change[i] = .65 * Change(i, Math.Min(4, Math.Min(i, n - i))) + .35 * Change(i, 2);
            phases[i % 4] += Math.Pow(change[i], 4);
        }
        int phase = Array.IndexOf(phases, phases.Max());
        var cuts = new List<int> { 0, n };
        foreach (int i in Enumerable.Range(3, n - 5).OrderByDescending(i => change[i] + (i % 4 == phase ? .07 : 0)))
        {
            int distance = cuts.Min(c => Math.Abs(c - i));
            if (distance < 4) continue;
            // Dans un long passage de niveau presque constant, un changement discret suffit
            // s'il est sur la phrase. La répétition reste nécessaire pour y voir un refrain.
            if (change[i] < (i % 4 == phase ? distance >= 8 ? .18 : .29 : distance >= 8 ? .28 : .4)) continue;
            cuts.Add(i);
        }
        cuts.Sort();
        double high = bars.Select(x => x.Level).Order().ElementAt(n * 4 / 5), bass = bars.Select(x => x.Bass).Order().ElementAt(n * 3 / 4);
        // Une reprise doit ressembler sur plusieurs mesures successives, plus qu'au reste du titre.
        double Repeat(int a, int b)
        {
            int len = b - a; double best = 0, avg = 0; int count = 0;
            for (int j = 0; j + len <= n; j++)
            {
                if (j < b + 3 && j + len > a - 3) continue;
                double v = 0; for (int k = 0; k < len; k++) v += Similar(bars[a + k], bars[j + k]);
                v /= len; best = Math.Max(best, v); avg += v; count++;
            }
            return Unit((best - .63) / .32) * Unit((best - avg / Math.Max(1, count) - .08) / .28);
        }
        for (int t = 1; t < cuts.Count; t++)
        {
            int a = cuts[t - 1], b = cuts[t];
            double level = Mean(a, b, x => x.Level), low = Mean(a, b, x => x.Bass), vocal = Mean(a, b, x => x.Vocal);
            double strength = Unit(1 - (high - level) / 14), trust = Mean(a, b, x => x.Trust);
            double rise = a == 0 ? 0 : low - Mean(Math.Max(0, a - 4), a, x => x.Bass);
            double lift = a == 0 ? 0 : level - Mean(Math.Max(0, a - 4), a, x => x.Level);
            double repeat = Repeat(a, b), edge = Unit((Math.Max(change[a], change[b]) - .15) * 3);
            double drop = Unit((rise - 5) / 9) * Unit((low - bass + 7) / 6) * Unit((lift + 1) / 5);
            Part kind; double sure;
            if (cuts.Count == 2) { kind = Part.Verse; sure = 0; }
            else if (a == 0 && strength < .8) { kind = Part.Intro; sure = .4 + .45 * edge; }
            else if (b == n && strength < .8) { kind = Part.Outro; sure = .4 + .45 * edge; }
            else if (strength < .4 || low < bass - 12) { kind = Part.Break; sure = .35 + .5 * edge; }
            else if (repeat > .38 && strength > .78 && (drop < .6 || vocal > .45)) { kind = Part.Chorus; sure = .24 + .52 * repeat + .14 * edge; }
            else if (drop > .4 && t > 2) { kind = Part.Drop; sure = .32 + .55 * drop + .08 * edge; }
            else { kind = Part.Verse; sure = (.28 + .32 * edge) * Math.Min(1, 24.0 / (b - a)); }
            long from = bars[a].At, to = b == n ? song.End : bars[b].At;
            sure *= trust;
            if (song.Sections.Count > 0 && song.Sections[^1].Kind == kind)
            {
                var prev = song.Sections[^1]; double w = (from - prev.From) / (double)(to - prev.From);
                strength += (prev.Energy - strength) * w; vocal += (prev.Vocal - vocal) * w; sure += (prev.Sure - sure) * w;
                from = prev.From; song.Sections.RemoveAt(song.Sections.Count - 1);
            }
            song.Sections.Add(new(from, to, kind, (float)strength, (float)vocal, (float)sure));
        }
        song.Sections.TrimExcess();
    }
}
