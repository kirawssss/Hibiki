using System;
using System.Collections.Generic;

namespace Hibiki.Audio;

/// <summary>Effets du lecteur : basses, vitesse (la hauteur suit, comme un disque) et réverbération.</summary>
public static class Fx
{
    public const double MaxBass = 3, MinSpeed = .5, MaxSpeed = 2;
    public static readonly IReadOnlyList<(string name, string help, double speed, double reverb)> Presets = new[]
    {
        ("Speed up", "Plus rapide et un peu plus aigu", 1.2, 0.0), ("Slowed", "Slowed + reverb : ralenti, grave, avec de l'écho", .82, .55), ("Nightcore", "Très rapide et voix aiguës", 1.35, 0.0),
    };
    public static readonly IReadOnlyList<(string name, string help)> Styles = new[]
    {
        ("Classique", "Des basses pleines, qui saturent peu à peu"), ("Sub", "Le très grave, celui qu'on ressent plus qu'on ne l'entend"), ("Punch", "Chaque coup de grosse caisse frappe plus fort"), ("808", "Basses rondes et chaudes, audibles même sur de petites enceintes"), ("Distorsion", "Tout le morceau sature, pas seulement les basses"), ("Remix", "Comme les remix « bass boosted » : des basses énormes, la voix et les aigus restent clairs"),
    };
    /// <summary>Ordre d'affichage des styles ; les numéros enregistrés ne changent jamais.</summary>
    public static readonly int[] Order = { 5, 0, 1, 2, 3, 4 };
    /// <summary>Hausse des graves en dB. Jusqu'à 1 (100 %) ça reste une hausse classique, ensuite ça sature de plus en plus.</summary>
    public static double Db(double bass) => bass <= 1 ? 16 * bass : bass <= 2 ? 16 + 20 * (bass - 1) : 36 + 34 * (bass - 2);
    public static string? Name(double speed, double reverb) { foreach (var p in Presets) if (Math.Abs(p.speed - speed) < .004 && Math.Abs(p.reverb - reverb) < .004) return p.name; return null; }
}

public sealed partial class Engine
{
    // ---- vitesse : lecture des platines à un autre pas ----

    const int Half = 16, Phases = 256, Cap = 8192;
    static readonly float[] Full = Kernel(1);
    readonly float[] _src = new float[Cap * 2]; int _have = Half - 1; double _at = Half - 1, _stepNow = 1; double _speed = 1;
    /// <summary>Un filtre par dixième de vitesse au-dessus de 1, pour suivre le changement au lieu d'étouffer les aigus puis de les rendre d'un coup.</summary>
    static readonly float[][] Bank = Banks(); static float[][] Banks() { var b = new float[11][]; b[0] = Full; for (int i = 1; i < 11; i++) b[i] = Kernel(.96 / (1 + i / 10.0)); return b; }

    public double Speed => _speed;
    public double Bass => _bass;
    /// <summary>Caractère des basses, voir <see cref="Fx.Styles"/>.</summary>
    public int BassStyle { get => _style; set => _style = Math.Clamp(value, 0, Fx.Styles.Count - 1); }
    public double Reverb => _wet;

    public void SetFx(double bass, double speed, double reverb)
    {
        if (!double.IsFinite(speed)) speed = 1; speed = Math.Clamp(speed, Fx.MinSpeed, Fx.MaxSpeed); (Line[][], Line[][])? room = reverb > 0 && _combs == null ? MakeRoom() : null;
        lock (_l)
        {
            _bass = double.IsFinite(bass) ? Math.Clamp(bass, 0, Fx.MaxBass) : 0; _wet = double.IsFinite(reverb) ? Math.Clamp(reverb, 0, 1) : 0; _speed = speed; if (room != null && _combs == null) (_combs, _pass) = room.Value;
        }
    }

    /// <summary>Oublie ce qui résonnait encore : un autre titre va partir après un silence.</summary>
    void Quiet()
    {
        Array.Clear(_src); _have = Half - 1; _at = Half - 1; _stepNow = _speed; Array.Clear(_bz); Hush();
    }

    /// <summary>Filtre d'interpolation ; en accélérant, il coupe ce qui dépasserait l'aigu audible au lieu de le replier.</summary>
    static float[] Kernel(double cut)
    {
        var t = new float[(Phases + 1) * Half * 2];
        for (int p = 0; p <= Phases; p++)
        {
            double sum = 0; var h = new double[Half * 2];
            for (int k = 0; k < Half * 2; k++) { double x = k - (Half - 1) - p / (double)Phases, y = Math.PI * x * cut, w = Math.Abs(x) >= Half ? 0 : .42 + .5 * Math.Cos(Math.PI * x / Half) + .08 * Math.Cos(2 * Math.PI * x / Half); sum += h[k] = w * (Math.Abs(y) < 1e-9 ? 1 : Math.Sin(y) / y); }
            for (int k = 0; k < Half * 2; k++) t[p * Half * 2 + k] = (float)(h[k] / sum);
        }
        return t;
    }

    void Turn(Span<float> o)
    {
        int n = o.Length / 2, i = 0;
        while (i < n)
        {
            var h = _stepNow <= 1 ? Full : Bank[Math.Min(10, (int)Math.Ceiling((_stepNow - 1) * 10 - 1e-6))];
            if ((int)_at + Half >= _have)
            {
                int drop = Math.Min(_have, (int)_at - Half + 1); if (drop > 0) { Array.Copy(_src, drop * 2, _src, 0, (_have - drop) * 2); _have -= drop; _at -= drop; }
                int ahead = _stepNow == _speed ? n - i - 1 : Math.Min(n - i - 1, 127); // pendant un changement, on avance par petits bouts pour ne pas lire trop loin
                int want = Math.Clamp((int)(_at + ahead * _stepNow) + Half + 1 - _have, 1, Cap - _have); var s = _src.AsSpan(_have * 2, want * 2); s.Clear(); Blend(s); _have += want;
            }
            int c = (int)_at; double f = _at - c;
            if (f == 0 && h == Full) { o[i * 2] = _src[c * 2]; o[i * 2 + 1] = _src[c * 2 + 1]; }
            else
            {
                double q = f * Phases; int p = (int)q; float m = (float)(q - p), l = 0, r = 0; int a = p * Half * 2, b = a + Half * 2, x = (c - Half + 1) * 2;
                for (int k = 0; k < Half * 2; k++, x += 2) { float g = h[a + k] + (h[b + k] - h[a + k]) * m; l += _src[x] * g; r += _src[x + 1] * g; }
                o[i * 2] = l; o[i * 2 + 1] = r;
            }
            // Le disque change de vitesse en douceur, en un dixième de seconde environ.
            if (_stepNow != _speed) { _stepNow += (_speed - _stepNow) * .0004; if (Math.Abs(_stepNow - _speed) < 1e-5) _stepNow = _speed; }
            _at += _stepNow; i++;
            // De retour à la vitesse normale, on rejoint un échantillon entier, sans que ça s'entende : le son redevient l'original exact.
            if (_stepNow == 1 && _speed == 1 && _at - Math.Floor(_at) is > 0 and var part) _at += Math.Min(1 - part, .0003);
        }
    }

    // ---- basses ----

    double _bass, _bassNow, _mixNow, _fast, _slow; volatile int _style; int _styleNow; readonly double[] _bz = new double[16];
    static readonly double[] Corner = { 85, 48, 105, 70, 90, 62 };

    void Boost(Span<float> o)
    {
        if (_bass == 0 && _bassNow == 0) return; if (_bassNow == 0) { Array.Clear(_bz); _styleNow = _style; _mixNow = 0; _fast = _slow = 0; }
        for (int at = 0; at < o.Length; at += 256)
        {
            var s = o.Slice(at, Math.Min(256, o.Length - at)); _bassNow += (_bass - _bassNow) * .06; if (Math.Abs(_bass - _bassNow) < .0005) _bassNow = _bass; if (_bassNow == 0) return;
            // Deux plateaux à la suite, chacun la moitié du gain : ça monte les graves sans gonfler les voix.
            double db = Fx.Db(_bassNow), A = Math.Pow(10, db / 2 / 40), w = 2 * Math.PI * Corner[_styleNow] / Rate, cs = Math.Cos(w), al = Math.Sin(w) / 2 * Math.Sqrt(2), q = 2 * Math.Sqrt(A) * al, a0 = A + 1 + (A - 1) * cs + q;
            double b0 = A * (A + 1 - (A - 1) * cs + q) / a0, b1 = 2 * A * (A - 1 - (A + 1) * cs) / a0, b2 = A * (A + 1 - (A - 1) * cs - q) / a0, a1 = -2 * (A - 1 + (A + 1) * cs) / a0, a2 = (A + 1 + (A - 1) * cs - q) / a0;
            // Sous 22 Hz on n'entend rien et ça fatigue les haut-parleurs.
            double v = 2 * Math.PI * 22 / Rate, vc = Math.Cos(v), va = Math.Sin(v) / Math.Sqrt(2), h0 = 1 + va, hb = (1 + vc) / 2 / h0, h1 = -2 * vc / h0, h2 = (1 - va) / h0, pre = Math.Pow(10, -Math.Min(db, 16) * .22 / 20), goal = Math.Min(1, _bassNow / .1);
            // En changeant de style, l'effet s'efface, change, puis revient : pas de « clac ».
            double from = _mixNow; if (_style != _styleNow) goal = 0; _mixNow += Math.Clamp(goal - _mixNow, -.08, .08); double slope = (_mixNow - from) / (s.Length / 2), push = Math.Min(1, _bassNow); int style = _styleNow;
            if (style == 2)
            {
                // Punch : on suit les attaques du grave, et seules elles passent en entier.
                double e = 0; for (int i = 0; i < s.Length; i++) e = Math.Max(e, Math.Abs(_bz[14 + (i & 1)] += (s[i] - _bz[14 + (i & 1)]) * .02)); _fast += (e - _fast) * (e > _fast ? .8 : .12); _slow += (e - _slow) * .03;
            }
            double hit = style == 2 ? Math.Clamp(.55 + 1.1 * (_fast / (_slow + 1e-4) - 1), .55, 1.9) : 1, h0g = _hit, hs = (hit - _hit) / (s.Length / 2); _hit = hit;
            for (int c = 0; c < 2; c++)
            {
                int z = c * 6; double mix = from, gain = h0g;
                for (int i = c; i < s.Length; i += 2)
                {
                    double x = s[i], y = hb * x + _bz[z]; _bz[z] = -2 * hb * x - h1 * y + _bz[z + 1] + 1e-24; _bz[z + 1] = hb * x - h2 * y;
                    double u = b0 * y + _bz[z + 2]; _bz[z + 2] = b1 * y - a1 * u + _bz[z + 3]; _bz[z + 3] = b2 * y - a2 * u;
                    double t = b0 * u + _bz[z + 4]; _bz[z + 4] = b1 * u - a1 * t + _bz[z + 5]; _bz[z + 5] = b2 * u - a2 * t;
                    // Les graves saturent d'abord seuls, puis avec le reste : même à fond, on reconnaît encore le morceau.
                    double low = (t - y) * pre, rest = y * pre; mix += slope;
                    switch (style)
                    {
                        case 0: t = Wall(Wall(low) * 1.15 + rest); break;
                        case 1: t = Wall(Wall(low * 1.25) * 1.2 + rest); break;
                        case 2: gain += hs; t = Wall(Wall(low * gain) * 1.25 + rest); break;
                        case 3: { double v8 = Wall(low * 1.2 + .45) - Wall(.45), d = v8 - _bz[12 + c]; _bz[12 + c] += d * .0006; t = Wall(d * 1.3 + rest); break; } // asymétrique : ajoute les harmoniques qui font la chaleur
                        case 5:
                        {
                            // Mesuré sur de vrais remix : les basses saturent seules, le bas-médium se creuse, et le reste n'est presque pas touché.
                            double a = _bz[12 + c] += (y - _bz[12 + c]) * .0325, b = _bz[14 + c] += (y - _bz[14 + c]) * .0125, deep = Wall(low * (1 + .5 * _bassNow)) * .8, clear = (y - 1.1 * push * (a - b)) * (1 - .18 * push);
                            t = Knee(deep + clear * (1 - .3 * push * Math.Abs(deep))); break;
                        }
                        default: { double all = (low + rest) * (1 + 5 * push + 4 * Math.Max(0, _bassNow - 1)); t = Math.Clamp(Wall(all) * 1.12, -.92, .92) * (1 - .25 * push); break; }
                    }
                    s[i] = (float)(x + (t - x) * mix);
                }
            }
            if (_style != _styleNow && _mixNow <= 0) { _styleNow = _style; Array.Clear(_bz); _fast = _slow = 0; }
        }
    }
    double _hit = 1;

    /// <summary>La saturation : presque rien sous la moitié, puis un mur à 1, quel que soit le volume choisi.</summary>
    static double Wall(double t) { double k = Math.Abs(t); return t / Math.Cbrt(1 + k * k * k); }

    /// <summary>Ne touche à rien sous 0,7, puis arrondit jusqu'à 1 : les aigus ne s'écrasent pas quand une basse passe.</summary>
    static double Knee(double t) { double k = Math.Abs(t); return k <= .7 ? t : Math.Sign(t) * (.7 + .3 * Math.Tanh((k - .7) / .3)); }

    // ---- réverbération : huit peignes et quatre passe-tout par côté (Schroeder/Freeverb) ----

    sealed class Line { public readonly float[] B; public int I; public float Low; public Line(int n) => B = new float[n]; }
    double _wet, _wetNow; Line[][]? _combs, _pass;

    void Room(Span<float> o)
    {
        if (_combs == null || (_wet == 0 && _wetNow == 0)) return;
        for (int i = 0; i < o.Length; i += 2)
        {
            _wetNow += (_wet - _wetNow) * .0002; if (Math.Abs(_wet - _wetNow) < .0005) _wetNow = _wet; float l = o[i], r = o[i + 1], input = (l + r) * .015f + 1e-18f, wet = (float)_wetNow, dry = 1 - .35f * wet;
            for (int side = 0; side < 2; side++)
            {
                float y = 0; foreach (var c in _combs[side]) { float v = c.B[c.I]; y += v; c.Low = v * .7f + c.Low * .3f; c.B[c.I] = input + c.Low * .93f; if (++c.I == c.B.Length) c.I = 0; }
                foreach (var p in _pass![side]) { float v = p.B[p.I], x = y; y = v - x; p.B[p.I] = x + v * .5f; if (++p.I == p.B.Length) p.I = 0; }
                o[i + side] = (side == 0 ? l : r) * dry + y * 1.8f * wet;
            }
        }
        if (_wet == 0 && _wetNow == 0) Hush();
    }
    void Hush() { if (_combs == null) return; foreach (var s in _combs) foreach (var c in s) { Array.Clear(c.B); c.Low = 0; } foreach (var s in _pass!) foreach (var c in s) Array.Clear(c.B); }
    // Préparé avant d'entrer dans le fil audio, qui ne doit rien réserver en mémoire.
    static (Line[][], Line[][]) MakeRoom()
    {
        int[] c = { 1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617 }, a = { 556, 441, 341, 225 }; Line[] Make(int[] l, int add) => Array.ConvertAll(l, x => new Line((x + add) * 48000 / 44100));
        return (new[] { Make(c, 0), Make(c, 23) }, new[] { Make(a, 0), Make(a, 23) });
    }
}
