using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using Hibiki.Audio;

namespace Hibiki.Core;

/// <summary>Un enchaînement entre deux titres, prêt à être montré, écouté ou retouché.</summary>
public sealed record Scene(Track A, Track B, Bridge G);

/// <summary>Mode DJ : enchaînements retouchés à la main, et écoute d'essai.</summary>
public sealed partial class Player
{
    Track? _bridgeTo; Scene? _live;
    static string Pair(string a, string b) => a + ">" + b;
    public Touch? Kept(Track a, Track b) => Store.M.Touches.GetValueOrDefault(Pair(a.Id, b.Id));

    /// <summary>L'enchaînement à montrer : celui qu'on entend, sinon le prochain.</summary>
    public Scene? Shown => _live is { } l && Engine.Where.id == l.G.B && Clock(Engine, l.G) is { } t && t < l.G.Length / (double)TrackData.Rate + 3 ? l : BridgeAt != null && Current is { } a && _bridgeTo is { } b && b.Id == _bridge!.B ? new(a, b, _bridge) : null;

    /// <summary>Où en est cette platine, en secondes depuis le début du passage ; négatif avant. Null si elle joue autre chose.</summary>
    public static double? Clock(Engine e, Bridge g)
    {
        var (id, pos, inside) = e.Where; const double R = TrackData.Rate;
        return id == g.A && inside == null ? (pos - g.OutAt - g.Lead) / R : id != g.B ? null : inside is { } n ? (n - g.Lead) / R : pos >= g.To ? (g.Pcm.Length / 2 - g.Lead + pos - g.To) / R : null;
    }

    /// <summary>Place en tête l'enchaînement que l'utilisateur a gardé pour ces deux titres.</summary>
    List<Blend> Mine(Track a, Track b, DjInfo here, DjInfo there, List<Blend> found) => Kept(a, b) is { } t && Dj.Make(here, there, t) is { } m ? found.Prepend(m with { Score = found[0].Score, Rank = 1000 }).ToList() : found;

    public async Task<(DjInfo a, DjInfo b)?> Infos(Track a, Track b) => await Cache.Edges(a) is { } x && await Cache.Edges(b) is { } y ? (x, y) : null;
    async Task<TrackData?> Whole(Track t) { var d = await Cache.Open(t); for (int k = 0; k < 300 && (!d.Complete || d.Analysis == null) && d.Error == null; k++) await Task.Delay(100); return d.Complete && d.Error == null && d.Analysis != null ? d : null; }

    /// <summary>Prépare un enchaînement retouché, sans rien changer à la lecture.</summary>
    public async Task<Bridge?> Build(Track a, Track b, Touch t)
    {
        if (await Infos(a, b) is not { } i || await Whole(a) is not { } da || await Whole(b) is not { } db) return null; float ga = Engine.GainOf(da), gb = Engine.GainOf(db);
        return await Task.Run(() => Dj.Make(i.a, i.b, t) is { } m ? Dj.Render(da, db, m, ga, gb, true) : null);
    }

    /// <summary>La recherche est finie pour ce titre ; sans passage trouvé, ce sera un simple fondu.</summary>
    public bool Settled { get; private set; }
    /// <summary>Un premier enchaînement à retoucher, quand Hibiki n'en a pas prévu.</summary>
    public async Task<Scene?> Draft()
    {
        int n = Following(); if (Current is not { } a || n < 0 || Queue[n] is not { } b || b.Id == a.Id || await Infos(a, b) is not { } i) return null;
        return await Build(a, b, new((long)Math.Max(Engine.Position * TrackData.Rate + 10 * TrackData.Rate, i.a.End - 20L * TrackData.Rate), i.b.Start, 0, Moves.Cut, Extra.None)) is { } g ? new(a, b, g) : null;
    }

    public void Keep(Track a, Track b, Touch t) { Store.M.Touches[Pair(a.Id, b.Id)] = t; if (Current?.Id == a.Id) Replan(); else Store.Save(); }
    public void Forget(Track a, Track b) { if (!Store.M.Touches.Remove(Pair(a.Id, b.Id))) return; if (Current?.Id == a.Id) Replan(); else Store.Save(); }

    // ---- écoute d'essai : une platine à part, la musique en cours attend ----

    public Engine? Trial { get; private set; } Bridge? _trialOf; bool _trialWas; int _trialVer; DispatcherTimer? _trialTick;
    public event Action? TrialChanged;
    public async Task<bool> Try(Scene s)
    {
        StopTrial(false); int v = ++_trialVer; bool was = WantPlay; if (await Whole(s.A) is not { } da || await Whole(s.B) is not { } db || v != _trialVer) return false;
        var e = new Engine(Engine.Silent) { Volume = Engine.Volume, Normalize = Engine.Normalize, Crossfade = Math.Max(1, Engine.Crossfade) }; e.SetEq(S.Eq); e.SetFx(S.BassBoost, S.Speed, S.Reverb); if (WantPlay) Toggle();
        Trial = e; _trialOf = s.G; _trialWas = was; double at = Math.Max(0, (s.G.OutAt + s.G.Lead) / (double)TrackData.Rate - 6);
        if (!await e.Play(da, at, 0) || v != _trialVer) return false; e.SetNext(db, null, s.G);
        _trialTick = new(DispatcherPriority.Normal, _ui) { Interval = TimeSpan.FromMilliseconds(150) };
        _trialTick.Tick += (_, _) => { if (Engine.Playing) StopTrial(false); else if (_trialOf is { } g && (Clock(e, g) is not { } t || t > g.Length / (double)TrackData.Rate + 6)) StopTrial(); }; _trialTick.Start(); TrialChanged?.Invoke(); return true;
    }
    /// <param name="resume">Relance la musique qui jouait avant l'essai.</param>
    public void StopTrial(bool resume = true)
    {
        _trialVer++; if (Trial is not { } e) return; Trial = null; _trialOf = null; _trialTick?.Stop(); e.Pause(.15); _ = Task.Delay(400).ContinueWith(_ => e.Dispose()); if (resume && _trialWas && !WantPlay) Toggle(); TrialChanged?.Invoke();
    }

    // ---- tempo et tonalité ----

    readonly Dictionary<string, string> _tags = new();
    /// <summary>« 125 · 8A » si le titre a déjà été analysé.</summary>
    public string? Tag(Track t) => S.Dj ? _tags.GetValueOrDefault(t.Id) : null;
    void Tagged(Track t, DjInfo i) => _tags[t.Id] = (i.Bpm > 0 ? $"{i.Bpm:0} · " : "") + i.Key.Code;
}
