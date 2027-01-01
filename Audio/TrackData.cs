using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Concentus;
using Concentus.Structs;

namespace Hibiki.Audio;

public sealed class Analysis
{
    public double Lufs { get; set; }
    public float Peak { get; set; }
    public long Start { get; set; }
    public long End { get; set; }
    public byte[] Wave { get; set; } = Array.Empty<byte>();
}

/// <summary>Un morceau WebM/Opus en mémoire, lisible pendant qu'il se télécharge encore.</summary>
public sealed class TrackData
{
    public const int Rate = 48000;
    /// <summary>Le décodeur inclus suffit : chercher celui du système dépend trop de l'appareil.</summary>
    static TrackData() => OpusCodecFactory.AttemptToUseNativeLibrary = false;
    readonly struct Packet { public readonly int Off, Len; public readonly long Start; public Packet(int o, int l, long s) { Off = o; Len = l; Start = s; } }

    public string Id { get; }
    public byte[] Buffer { get; }
    public int Available { get; private set; }
    public bool Complete { get; private set; }
    public Exception? Error { get; private set; }
    public Analysis? Analysis { get; set; }
    public double HintSeconds { get; set; }

    readonly List<Packet> _packets = new();
    readonly object _l = new();
    long _frames;
    int _pos, _preskip = 312;
    double _duration, _scale = 1_000_000;
    readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>Terminé dès qu'une demi-seconde de son est disponible.</summary>
    public Task Ready => _ready.Task;
    public event Action? Grew;

    public TrackData(string id, int size) { Id = id; Buffer = new byte[size]; }

    public long Frames { get { lock (_l) return Complete ? Math.Max(0, _frames - _preskip) : long.MaxValue; } }
    /// <summary>Durée du morceau entier, même si la connexion a coupé avant la fin.</summary>
    public double Seconds { get { lock (_l) { double got = Math.Max(0, _frames - _preskip) / (double)Rate, full = _duration > 0 ? _duration : HintSeconds; return Complete && (Error == null || full <= 0) ? got : full; } } }
    public double Buffered => Buffer.Length == 0 ? 0 : Available / (double)Buffer.Length;

    public void Grow(int available)
    {
        lock (_l)
        {
            Available = available;
            Parse();
            if (available >= Buffer.Length) { Complete = true; if (_packets.Count == 0) Error ??= new FormatException("Aucun son dans ce fichier"); }
            if (Error != null) _ready.TrySetException(Error);
            else if (_frames >= Rate / 2 || Complete) _ready.TrySetResult();
        }
        Grew?.Invoke();
    }

    public void Fail(Exception e)
    {
        lock (_l)
        {
            Error = e;
            // Ce qui est déjà arrivé reste écoutable, puis le morceau se termine.
            Complete = true;
        }
        _ready.TrySetException(e);
        _ = _ready.Task.Exception;
        Grew?.Invoke();
    }

    // ---- WebM : on ne lit que ce qui sert à sortir les paquets Opus ----

    bool Vint(ref int p, bool keepMarker, out long v)
    {
        v = 0;
        if (p >= Available) return false;
        int b = Buffer[p], n = 1;
        while (n <= 8 && (b & (0x80 >> (n - 1))) == 0) n++;
        if (n > 8) throw new FormatException("WebM illisible");
        if (p + n > Available) return false;
        v = keepMarker ? b : b & (0xFF >> n);
        bool ones = (b & (0xFF >> n)) == (0xFF >> n);
        for (int i = 1; i < n; i++) { v = v << 8 | Buffer[p + i]; ones &= Buffer[p + i] == 0xFF; }
        if (!keepMarker && ones) v = -1;
        p += n;
        return true;
    }

    long UInt(int p, long n) { long v = 0; for (int i = 0; i < n; i++) v = v << 8 | Buffer[p + i]; return v; }

    void Parse()
    {
        try
        {
            while (true)
            {
                int p = _pos;
                if (!Vint(ref p, true, out long id) || !Vint(ref p, false, out long size)) return;
                // Conteneurs dans lesquels on entre : Segment, Info, Tracks, TrackEntry, Cluster, BlockGroup.
                if (id is 0x18538067 or 0x1549A966 or 0x1654AE6B or 0xAE or 0x1F43B675 or 0xA0) { _pos = p; continue; }
                if (size < 0) throw new FormatException("WebM illisible");
                if (p + size > Buffer.Length) { _pos = Buffer.Length; return; }
                if (p + size > Available) return;
                switch (id)
                {
                    case 0x2AD7B1: _scale = UInt(p, size); break;
                    case 0x4489:
                        double d = size == 4 ? BitConverter.Int32BitsToSingle((int)UInt(p, 4)) : BitConverter.Int64BitsToDouble(UInt(p, 8));
                        _duration = d * _scale / 1e9; break;
                    case 0x56AA: _preskip = (int)(UInt(p, size) * Rate / 1_000_000_000); break;
                    case 0x86:
                        var codec = System.Text.Encoding.ASCII.GetString(Buffer, p, (int)size).TrimEnd('\0');
                        if (codec != "A_OPUS") throw new FormatException("Format non pris en charge : " + codec);
                        break;
                    case 0xA3 or 0xA1:
                        int q = p; Vint(ref q, false, out _); q += 3;
                        int len = (int)(p + size) - q;
                        if (len > 0) { _packets.Add(new(q, len, _frames)); _frames += Samples(Buffer[q], len > 1 ? Buffer[q + 1] : 0); }
                        break;
                }
                _pos = (int)(p + size);
            }
        }
        catch (FormatException e) { Error = e; }
    }

    static int Samples(int toc, int second)
    {
        int c = toc >> 3, per = c < 12 ? new[] { 480, 960, 1920, 2880 }[c & 3] : c < 16 ? new[] { 480, 960 }[c & 1] : 120 << (c & 3);
        int n = (toc & 3) switch { 0 => 1, 1 or 2 => 2, _ => second & 63 };
        return per * n;
    }

    /// <summary>Décodeur indépendant : plusieurs peuvent lire le même morceau en même temps.</summary>
    public sealed class Reader : IDisposable
    {
        readonly TrackData _d;
        readonly IOpusDecoder _dec = OpusCodecFactory.CreateDecoder(Rate, 2);
        int _i, _skip;
        public Reader(TrackData d) { _d = d; _skip = d._preskip; }

        /// <returns>false si l'endroit demandé n'est pas encore téléchargé.</returns>
        public bool Seek(long frame)
        {
            lock (_d._l)
            {
                long target = Math.Max(0, frame) + _d._preskip;
                if (target >= _d._frames) { if (!_d.Complete) return false; target = Math.Max(0, _d._frames - 1); }
                int lo = 0, hi = _d._packets.Count - 1;
                while (lo < hi) { int m = (lo + hi + 1) / 2; if (_d._packets[m].Start <= target) lo = m; else hi = m - 1; }
                // 80 ms de marge : Opus a besoin d'un peu d'élan pour retrouver le bon son.
                _i = Math.Max(0, lo - 4);
                _skip = _d._packets.Count == 0 ? 0 : (int)(target - _d._packets[_i].Start);
            }
            _dec.ResetState();
            return true;
        }

        /// <returns>Nombre d'images écrites ; 0 = données pas encore là ; -1 = fin.</returns>
        public int Next(float[] pcm)
        {
            while (true)
            {
                Packet k;
                lock (_d._l)
                {
                    if (_i >= _d._packets.Count) return _d.Complete ? -1 : 0;
                    k = _d._packets[_i++];
                }
                int n;
                try { n = _dec.Decode(new ReadOnlySpan<byte>(_d.Buffer, k.Off, k.Len), pcm.AsSpan(), 5760, false); }
                catch (OpusException) { n = Samples(_d.Buffer[k.Off], k.Len > 1 ? _d.Buffer[k.Off + 1] : 0); Array.Clear(pcm, 0, n * 2); }
                if (_skip >= n) { _skip -= n; continue; }
                if (_skip > 0) { Array.Copy(pcm, _skip * 2, pcm, 0, (n - _skip) * 2); n -= _skip; _skip = 0; }
                return n;
            }
        }
        public void Dispose() => _dec.Dispose();
    }

    /// <summary>Volume perçu (ITU BS.1770), silences de début et de fin, forme d'onde.</summary>
    public Analysis Analyse(CancellationToken ct = default)
    {
        using var r = new Reader(this);
        var pcm = new float[5760 * 2];
        const int Win = 4800, Fine = 960;
        var power = new List<double>(); var fine = new List<float>();
        double acc = 0, facc = 0; int cnt = 0, fcnt = 0; float peak = 0;
        Span<double> z = stackalloc double[8]; z.Clear();
        int n;
        while ((n = r.Next(pcm)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            for (int i = 0; i < n; i++)
            {
                for (int c = 0; c < 2; c++)
                {
                    double x = pcm[i * 2 + c];
                    peak = Math.Max(peak, (float)Math.Abs(x));
                    facc += x * x;
                    int o = c * 4;
                    double w = x + 1.69065929318241 * z[o] - 0.73248077421585 * z[o + 1];
                    double y = 1.53512485958697 * w - 2.69169618940638 * z[o] + 1.19839281085285 * z[o + 1];
                    z[o + 1] = z[o]; z[o] = w;
                    double v = y + 1.99004745483398 * z[o + 2] - 0.99007225036621 * z[o + 3];
                    double k = v - 2 * z[o + 2] + z[o + 3];
                    z[o + 3] = z[o + 2]; z[o + 2] = v;
                    acc += k * k;
                }
                if (++cnt == Win) { power.Add(acc / Win); acc = 0; cnt = 0; }
                if (++fcnt == Fine) { fine.Add((float)Math.Sqrt(facc / (Fine * 2))); facc = 0; fcnt = 0; }
            }
        }
        var a = new Analysis { Peak = peak, Lufs = Loudness(power), End = Frames };
        int first = fine.FindIndex(v => v > 0.003f), last = fine.FindLastIndex(v => v > 0.005f);
        if (first > 0) a.Start = Math.Max(0, first - 1) * (long)Fine;
        if (last > first) a.End = Math.Min(Frames, (last + 2) * (long)Fine);
        const int Bars = 400;
        a.Wave = new byte[Bars];
        var bars = new float[Bars]; float max = 1e-6f;
        for (int b = 0; b < Bars && fine.Count > 0; b++)
        {
            int s = (int)((long)b * fine.Count / Bars), e = Math.Max(s + 1, (int)((long)(b + 1) * fine.Count / Bars));
            float sum = 0; for (int i = s; i < e && i < fine.Count; i++) sum += fine[i];
            bars[b] = sum / (e - s); max = Math.Max(max, bars[b]);
        }
        for (int b = 0; b < Bars; b++) a.Wave[b] = (byte)(255 * Math.Pow(bars[b] / max, 0.8));
        return a;
    }

    static double Loudness(List<double> p)
    {
        var blocks = new List<double>();
        for (int i = 0; i + 4 <= p.Count; i++) blocks.Add((p[i] + p[i + 1] + p[i + 2] + p[i + 3]) / 4);
        static double Db(double x) => -0.691 + 10 * Math.Log10(Math.Max(x, 1e-12));
        double Mean(double gate) { double s = 0; int n = 0; foreach (var b in blocks) if (Db(b) > gate) { s += b; n++; } return n == 0 ? 0 : s / n; }
        var m = Mean(-70);
        return m <= 0 ? -70 : Db(Mean(Db(m) - 10));
    }
}
