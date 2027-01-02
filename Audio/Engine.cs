using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Hibiki.Core;

namespace Hibiki.Audio;

/// <summary>
/// Mélangeur : une platine courante, une platine suivante déjà prête, et celles qui s'éteignent.
/// Les enchaînements se font à l'échantillon près dans le fil audio.
/// </summary>
public sealed partial class Engine : IDisposable
{
    const int Rate = TrackData.Rate, Ring = Rate * 2;

    sealed class Deck
    {
        public readonly TrackData D; public readonly TrackData.Reader R; public readonly object? Tag;
        public readonly float[] Buf = new float[Ring * 2];
        public int Head, Count; public long Pos; public bool Eof, Out;
        public long FadeLen; public double FadePos, FadeAt = 1; /* vitesse au début du fondu */ public float Norm = -1, Level = 1, From = 1;
        public volatile bool Closed; public Bridge? Pre; public int PreIn, PreLeft; public bool Straight;
        public Deck(TrackData d, object? tag) { D = d; Tag = tag; R = new(d); }
    }

    readonly object _l = new();
    readonly AutoResetEvent _work = new(false);
    readonly List<Deck> _out = new();
    Deck? _cur, _next;
    float _master, _vol = 0.7f, _volNow = 0.7f;
    bool _playing, _endSent, _disposed;
    int _playVersion;
    readonly bool _silent;
    readonly Timer _idle;
    readonly float[] _scope = new float[4096]; int _scopePos;

    public double Crossfade { get; set; } = 6;
    public bool Normalize { get; set; } = true;
    /// <summary>La platine suivante vient de prendre le relais (fil audio).</summary>
    public event Action<object?>? Advanced;
    /// <summary>Le morceau s'est terminé sans suite prête (fil audio).</summary>
    public event Action? Ended;
    public event Action<string>? DeviceError;

    partial void WatchDevices(); partial void UnwatchDevices();

    public Engine(bool silent = false)
    {
        _silent = silent;
        new Thread(DecodeLoop) { IsBackground = true, Name = "Décodage", Priority = ThreadPriority.AboveNormal }.Start();
        _idle = new Timer(_ => { if (!_playing) CloseDevice(); });
        if (!silent) WatchDevices();
    }

    public bool Playing => _playing;
    public bool Loaded { get { lock (_l) return _cur != null; } }
    public double Position { get { lock (_l) return _cur == null ? 0 : _cur.Pos / (double)Rate; } }
    public bool Silent => _silent;
    /// <summary>Titre en cours, place dans ce titre et, pendant un passage préparé, images déjà jouées de ce passage.</summary>
    public (string? id, long pos, int? inside) Where { get { lock (_l) return _cur == null ? (null, 0, null) : (_cur.D.Id, _cur.Pos, _cur.Pre is { } p ? p.Pcm.Length / 2 - _cur.PreLeft : null); } }
    public double Duration { get { lock (_l) return _cur?.D.Seconds ?? 0; } }
    /// <summary>La platine actuelle est arrivée au bout.</summary>
    public bool AtEnd { get { lock (_l) return _cur != null && _endSent; } }
    /// <summary>Vrai si ce titre est sur une des platines.</summary>
    public bool Uses(string id) { lock (_l) return _cur?.D.Id == id || _next?.D.Id == id || _out.Exists(d => d.D.Id == id); }
    public TrackData? Current { get { lock (_l) return _cur?.D; } }
    public bool Starving { get { lock (_l) return _playing && _cur is { Count: 0, Eof: false }; } }
    public float Volume { get => _vol; set => _vol = Math.Clamp(value, 0, 1); }

    // ---- commandes ----

    /// <summary>Lance un morceau ; l'ancien s'éteint pendant <paramref name="fade"/> secondes.</summary>
    public async Task<bool> Play(TrackData d, double at, double fade, bool start = true)
    {
        int v = Interlocked.Increment(ref _playVersion);
        var deck = new Deck(d, null);
        long frame = (long)(at * Rate);
        if (at <= 0 && Crossfade > 0 && d.Analysis is { } a) frame = a.Start;
        await Task.Run(async () =>
        {
            while (!deck.R.Seek(frame)) { if (v != _playVersion || _disposed) return; await Task.Delay(15).ConfigureAwait(false); }
            var tmp = new float[5760 * 2];
            while (deck.Count < Rate / 5 && v == _playVersion)
            {
                int n = deck.R.Next(tmp);
                if (n < 0) { deck.Eof = true; break; }
                if (n == 0) await Task.Delay(10).ConfigureAwait(false); else Push(deck, tmp, n);
            }
        }).ConfigureAwait(false);
        lock (_l)
        {
            if (v != _playVersion) { Close(deck); return false; }
            deck.Pos = frame;
            long f = (long)(fade * Rate * _speed); if (!_playing && _master <= 0) Quiet();
            if (_cur != null) { if (_playing && f > 0) FadeOut(_cur, f); else Close(_cur); }
            if (_cur != null && _playing && f > 0) { deck.FadeLen = f; deck.FadeAt = _speed; }
            if (_next != null) { Close(_next); _next = null; }
            _cur = deck; _endSent = false;
        }
        _work.Set();
        if (start) Resume();
        return true;
    }

    public Task<bool> Seek(double seconds)
    {
        TrackData? d; lock (_l) d = _cur?.D;
        if (d == null) return Task.FromResult(false);
        // Un micro-fondu évite le « clac » quand on saute dans le morceau.
        // On ne relance rien : une pause demandée pendant le saut doit tenir.
        return Play(d, Math.Max(0.0001, seconds), 0.09, false);
    }

    /// <param name="bridge">Passage déjà mélangé depuis le morceau en cours ; ignoré si son début est déjà dépassé.</param>
    public void SetNext(TrackData? d, object? tag, Bridge? bridge = null)
    {
        Deck? deck = null;
        if (d != null)
        {
            deck = new Deck(d, tag);
            long s = Crossfade > 0 && d.Analysis is { } a ? a.Start : 0;
            if (bridge != null) lock (_l) if (_cur == null || _cur.D.Id != bridge.A || d.Id != bridge.B || _cur.Pos > bridge.OutAt - Rate) bridge = null;
            if (bridge != null) { deck.Pre = bridge; deck.PreLeft = bridge.Pcm.Length / 2; deck.Norm = TargetGain(d); deck.R.Seek(bridge.To); deck.Pos = bridge.From; }
            else { deck.R.Seek(s); deck.Pos = s; }
        }
        lock (_l) { if (_next != null) Close(_next); _next = deck; }
        _work.Set();
    }

    public void Resume()
    {
        lock (_l) { if (_cur == null) return; _playing = true; _ramp = .12f; }
        _idle.Change(Timeout.Infinite, Timeout.Infinite);
        OpenDevice();
    }

    /// <param name="fade">Durée de la baisse du son avant l'arrêt, en secondes.</param>
    public void Pause(double fade = .12) { lock (_l) _ramp = (float)Math.Max(.05, fade); _playing = false; _idle.Change((int)(fade * 1000) + 4000, Timeout.Infinite); }
    float _ramp = .12f;

    public void Stop()
    {
        Interlocked.Increment(ref _playVersion);
        lock (_l)
        {
            if (_cur != null) FadeOut(_cur, Rate / 5);
            if (_next != null) Close(_next);
            _cur = _next = null;
        }
        Pause();
    }

    void FadeOut(Deck d, long frames) { d.Out = true; d.From = d.Level; d.FadeLen = frames; d.FadePos = 0; d.FadeAt = _speed; _out.Add(d); }
    static void Close(Deck d) => d.Closed = true;

    // ---- mélange (fil audio) ----

    public void Mix(Span<float> o)
    {
        o.Clear();
        int frames = o.Length / 2;
        object? advanced; bool didAdvance, ended;
        lock (_l)
        {
            // En pause, le son baisse en 120 ms puis tout se fige.
            if (!_playing && _master <= 0) return;
            _moved = _over = false; Turn(o); advanced = _movedTo; didAdvance = _moved; ended = _over; _movedTo = null;
            float target = _playing ? 1 : 0, step = 1f / (Rate * _ramp);
            if (_eqOn) Equalize(o); Boost(o); Room(o);
            for (int i = 0; i < frames; i++)
            {
                _master = target > _master ? Math.Min(1, _master + step) : Math.Max(0, _master - step);
                _volNow += (_vol - _volNow) * 0.002f; if (MathF.Abs(_vol - _volNow) < 1e-6f) _volNow = _vol;
                float l = o[i * 2] * _master, r = o[i * 2 + 1] * _master;
                _scope[_scopePos] = (l + r) * 0.5f; _scopePos = (_scopePos + 1) & 4095;
                // Courbe de volume au carré : plus naturelle à l'oreille.
                float g = _volNow * _volNow;
                o[i * 2] = Soft(l * g); o[i * 2 + 1] = Soft(r * g);
            }
        }
        _work.Set();
        if (didAdvance) ThreadPool.QueueUserWorkItem(_ => Advanced?.Invoke(advanced));
        if (ended) ThreadPool.QueueUserWorkItem(_ => Ended?.Invoke());
    }

    object? _movedTo; bool _moved, _over;

    /// <summary>Additionne les platines à leur vitesse normale et fait les enchaînements.</summary>
    void Blend(Span<float> o)
    {
        int frames = o.Length / 2, done = 0;
        while (done < frames)
        {
            int k = frames - done;
            if (_cur is { } c)
            {
                long end = End(c), left = end - c.Pos;
                if (_next is { } nx && (nx.Count > 0 || nx.Eof))
                {
                    if (nx.Pre is { } pre)
                    {
                        // Le passage contient déjà les deux morceaux : on y entre pile au bon échantillon.
                        long wait = pre.OutAt - c.Pos;
                        if (wait <= 0 || (c.Eof && c.Count == 0))
                        {
                            FadeOut(c, Rate / 50); c.Straight = nx.Straight = true; nx.FadeLen = Rate / 50; nx.FadeAt = _speed; _cur = nx; _next = null; _endSent = false; _movedTo = nx.Tag; _moved = true; continue;
                        }
                        k = (int)Math.Min(k, wait);
                        goto mix;
                    }
                    long fade = Math.Min((long)(Crossfade * Rate * _speed), Math.Min(Len(c) / 3, Len(nx) / 3));
                    if (left <= fade || (c.Eof && c.Count == 0))
                    {
                        long real = Math.Max(0, Math.Min(fade, left));
                        if (real > 0) { FadeOut(c, real); nx.FadeLen = real; nx.FadeAt = _speed; } else Close(c);
                        _cur = nx; _next = null; _endSent = false;
                        _movedTo = nx.Tag; _moved = true;
                        continue;
                    }
                    k = (int)Math.Min(k, left - fade);
                }
                else if (c.Eof && c.Count == 0 && !_endSent) { _endSent = true; _over = true; }
            }
            mix:
            var part = o.Slice(done * 2, k * 2);
            for (int i = _out.Count - 1; i >= 0; i--)
            {
                Add(_out[i], part);
                if (_out[i].FadePos >= _out[i].FadeLen || (_out[i].Eof && _out[i].Count == 0)) { Close(_out[i]); _out.RemoveAt(i); }
            }
            if (_cur != null) Add(_cur, part);
            done += k;
        }
    }

    // ---- égaliseur : dix filtres en cloche ----

    public static readonly double[] Bands = { 32, 64, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };
    readonly float[] _co = new float[50], _st = new float[80]; float _pre = 1; bool _eqOn;

    public void SetEq(double[] gains)
    {
        var c = new float[50]; double max = 0; bool any = false;
        for (int b = 0; b < 10; b++)
        {
            double g = b < gains.Length ? Math.Clamp(gains[b], -12, 12) : 0; any |= Math.Abs(g) > .05; max = Math.Max(max, g);
            double a = Math.Pow(10, g / 40), w = 2 * Math.PI * Bands[b] / Rate, al = Math.Sin(w) / (2 * 1.1), cs = Math.Cos(w), a0 = 1 + al / a;
            c[b * 5] = (float)((1 + al * a) / a0); c[b * 5 + 1] = (float)(-2 * cs / a0); c[b * 5 + 2] = (float)((1 - al * a) / a0); c[b * 5 + 3] = (float)(-2 * cs / a0); c[b * 5 + 4] = (float)((1 - al / a) / a0);
        }
        // On baisse l'ensemble d'autant que la plus forte hausse pour ne pas saturer.
        lock (_l) { c.CopyTo(_co, 0); _pre = (float)Math.Pow(10, -max * .7 / 20); if (any && !_eqOn) Array.Clear(_st); _eqOn = any; }
    }

    void Equalize(Span<float> o)
    {
        for (int b = 0; b < 10; b++)
        {
            float b0 = _co[b * 5], b1 = _co[b * 5 + 1], b2 = _co[b * 5 + 2], a1 = _co[b * 5 + 3], a2 = _co[b * 5 + 4];
            if (Math.Abs(b0 - 1) < 1e-5f) continue;
            for (int c = 0; c < 2; c++)
            {
                int s = (b * 2 + c) * 2; float z1 = _st[s], z2 = _st[s + 1];
                for (int i = c; i < o.Length; i += 2) { float x = o[i], y = b0 * x + z1; z1 = b1 * x - a1 * y + z2 + 1e-20f; z2 = b2 * x - a2 * y; o[i] = y; }
                _st[s] = z1; _st[s + 1] = z2;
            }
        }
        for (int i = 0; i < o.Length; i++) o[i] *= _pre;
    }

    long End(Deck d) => Crossfade > 0 && d.D.Analysis is { } a ? a.End : d.D.Frames;
    static long Len(Deck d) => d.D.Frames == long.MaxValue ? (long)(d.D.Seconds * Rate) : d.D.Frames;
    static float Soft(float x) { float a = Math.Abs(x); return a <= 0.9f ? x : Math.Sign(x) * (0.9f + 0.1f * MathF.Tanh((a - 0.9f) / 0.1f)); }

    public float GainOf(TrackData d) => TargetGain(d);
    float TargetGain(TrackData d)
    {
        if (!Normalize) return 1;
        // Avant l'analyse, on suppose un morceau moderne typique pour éviter un saut de volume.
        if (d.Analysis is not { } a) return 0.6f;
        double g = Math.Pow(10, Math.Clamp(-14 - a.Lufs, -14, 8) / 20);
        return (float)Math.Min(g, 1.0 / Math.Max(a.Peak, 0.05));
    }

    void Add(Deck d, Span<float> o)
    {
        int n = Math.Min(o.Length / 2, d.Count);
        float goal = TargetGain(d.D);
        if (d.Norm < 0) d.Norm = goal; double pas = Math.Max(1, d.FadeAt / _stepNow); // un ralentissement pendant un fondu ne le fait pas durer plus longtemps
        for (int i = 0; i < n; i++)
        {
            d.Norm += (goal - d.Norm) * 0.00004f;
            if (d.FadePos < d.FadeLen)
            {
                d.FadePos = Math.Min(d.FadeLen, d.FadePos + pas); float t = (float)d.FadePos / d.FadeLen * MathF.PI / 2;
                float u = (float)d.FadePos / d.FadeLen;
                d.Level = d.Straight ? d.Out ? d.From * (1 - u) : u : d.Out ? d.From * MathF.Cos(t) : MathF.Sin(t);
            }
            else d.Level = d.Out ? 0 : 1;
            float g = d.PreLeft > i ? d.Level : d.Norm * d.Level;
            int p = d.Head * 2;
            o[i * 2] += d.Buf[p] * g; o[i * 2 + 1] += d.Buf[p + 1] * g;
            if (++d.Head == Ring) d.Head = 0;
        }
        d.Count -= n;
        if (d.Pre is { } p0 && d.PreLeft > 0)
        {
            // Pendant le passage, B avance à une vitesse un peu différente.
            int k = Math.Min(n, d.PreLeft), all = p0.Pcm.Length / 2; d.PreLeft -= k; d.Pos = p0.From + (long)((p0.To - p0.From) * (double)(all - d.PreLeft) / all) + (n - k); if (d.PreLeft == 0) d.Pre = null;
        }
        else d.Pos += n;
    }

    // ---- décodage en avance ----

    void Push(Deck d, float[] pcm, int n)
    {
        lock (_l)
        {
            int w = (d.Head + d.Count) % Ring, a = Math.Min(n, Ring - w);
            Array.Copy(pcm, 0, d.Buf, w * 2, a * 2);
            if (n > a) Array.Copy(pcm, a * 2, d.Buf, 0, (n - a) * 2);
            d.Count += n;
        }
    }

    void DecodeLoop()
    {
        var tmp = new float[5760 * 2]; var decks = new List<Deck>();
        while (!_disposed)
        {
            decks.Clear();
            lock (_l) { if (_cur != null) decks.Add(_cur); decks.AddRange(_out); if (_next != null) decks.Add(_next); }
            bool starving = false;
            foreach (var d in decks)
                while (!d.Eof && !d.Closed && d.Count < Ring - 5760)
                {
                    int n;
                    if (d.Pre is { } pre && d.PreIn < pre.Pcm.Length) { n = Math.Min(5760, (pre.Pcm.Length - d.PreIn) / 2); Array.Copy(pre.Pcm, d.PreIn, tmp, 0, n * 2); d.PreIn += n * 2; }
                    else n = d.R.Next(tmp);
                    if (n < 0) d.Eof = true;
                    if (n == 0) starving = true;
                    if (n <= 0) break;
                    Push(d, tmp, n);
                }
            // Se réveille à chaque lecture ; en pause, le fil dort complètement.
            if (starving) _work.WaitOne(20); else _work.WaitOne();
        }
    }

    // ---- spectre pour les animations ----

    readonly float[] _re = new float[2048], _im = new float[2048];

    /// <summary>Remplit des bandes logarithmiques entre 0 et 1 (fil de l'interface).</summary>
    public void Spectrum(float[] bands)
    {
        int p = _scopePos;
        for (int i = 0; i < 2048; i++)
        {
            _re[i] = _scope[(p - 2048 + i) & 4095] * (0.5f - 0.5f * MathF.Cos(2 * MathF.PI * i / 2047)); _im[i] = 0;
        }
        Fft(_re, _im);
        for (int b = 0; b < bands.Length; b++)
        {
            float f0 = 45 * MathF.Pow(14000f / 45, b / (float)bands.Length), f1 = 45 * MathF.Pow(14000f / 45, (b + 1f) / bands.Length);
            int i0 = Math.Max(1, (int)(f0 * 2048 / Rate)), i1 = Math.Max(i0 + 1, (int)(f1 * 2048 / Rate));
            float m = 0;
            for (int i = i0; i < i1 && i < 1024; i++) m = Math.Max(m, _re[i] * _re[i] + _im[i] * _im[i]);
            float db = 10 * MathF.Log10(m / (512f * 512f) + 1e-9f) + b * 18f / bands.Length;
            bands[b] = Math.Clamp((db + 52) / 50, 0, 1);
        }
    }

    internal static void Fft(float[] re, float[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            float ang = -2 * MathF.PI / len, wr = MathF.Cos(ang), wi = MathF.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                float cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = a + len / 2;
                    float xr = re[b] * cr - im[b] * ci, xi = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - xr; im[b] = im[a] - xi; re[a] += xr; im[a] += xi;
                    (cr, ci) = (cr * wr - ci * wi, cr * wi + ci * wr);
                }
            }
        }
    }

    public void Dispose()
    {
        _disposed = true; _work.Set();
        UnwatchDevices();
        CloseDevice(); _idle.Dispose();
    }
}
