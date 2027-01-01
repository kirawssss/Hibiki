using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Hibiki.Audio;

namespace Hibiki.Core;

/// <summary>Mode DJ : choisit dans la file le titre qui s'enchaîne le mieux, puis prépare le passage.</summary>
public sealed partial class Player
{
    const int Pool = 10, Fetch = 8;
    readonly Dictionary<(string a, string b), Blend> _blends = new(); readonly Dictionary<(string a, string b), List<Blend>> _places = new(); Bridge? _bridge;
    /// <summary>Faux quand il ne faut pas télécharger de titres en plus (données mobiles).</summary>
    public Func<bool> MayCompare { get; set; } = () => true;

    /// <summary>Compatibilité avec le titre en cours, de 0 à 100, ou null si on ne l'a pas encore comparé.</summary>
    public int? Fit(Track t) => S.Dj && Current is { } c && _blends.TryGetValue((c.Id, t.Id), out var b) ? b.Score : null;

    /// <summary>Instant du titre en cours où commence le passage préparé.</summary>
    public double? BridgeAt => S.Dj && _bridge is { } b && b.A == Current?.Id ? b.OutAt / (double)TrackData.Rate : null;
    public void Dispatch(Action a) => _ui.BeginInvoke(a);
    public void SetDj(bool on)
    {
        if (S.Dj == on) return; S.Dj = on; _bridge = null; double before = Engine.Crossfade; Apply(); Store.Save();
        if (Engine.Loaded && !Loading && before == Engine.Crossfade) PrepareNext(); QueueChanged?.Invoke(); StateChanged?.Invoke();
    }

    /// <summary>Le titre suivant habituel est déjà prêt : si rien n'aboutit à temps, la musique continue normalement.</summary>
    async Task Arrange(int v)
    {
        var cur = Current; if (cur == null) return;
        try
        {
            if (S.Autoplay && S.Repeat == 0 && !Offline() && Queue.Count - Index - 1 < Pool - 2) { await Extend(Pool); if (v != _nextVer) return; }
            var here = await Cache.Edges(cur); if (here == null || v != _nextVer) return;
            var pool = (_pending > 0 ? Queue.Skip(NextIndex()).Take(1) : Queue.Skip(Index + 1).Where(Usable).Take(Pool)).ToList(); int got = 0;
            if (_blends.Count > 3000) { _blends.Clear(); _places.Clear(); }
            // D'abord ce qu'on connaît déjà, puis quelques nouveaux, sans se presser pour ménager YouTube.
            foreach (var t in pool.OrderBy(t => Cache.Compared(t.Id) ? 0 : Cache.OnDisk(t.Id) ? 1 : 2).ToList())
            {
                bool load = !Cache.Compared(t.Id) && !Cache.OnDisk(t.Id);
                if (load) { if (!MayCompare() || got >= Fetch || Engine.Duration - Engine.Position < 45) break; if (got++ > 0) { await Task.Delay(1500); if (v != _nextVer) return; } }
                if (!_blends.ContainsKey((cur.Id, t.Id)))
                {
                    DjInfo? there = null; try { there = await Cache.Edges(t); } catch (Exception e) { Log.Write("Comparaison de " + t.Id, e); if (e is System.Net.Http.HttpRequestException) { if (v != _nextVer) return; break; } }
                    if (v != _nextVer) return; if (there == null) continue;
                    var m = await Task.Run(() => Dj.Places(here, there)); if (v != _nextVer) return; _blends[(cur.Id, t.Id)] = m[0]; _places[(cur.Id, t.Id)] = m; if (load) QueueChanged?.Invoke();
                }
            }
            double Rank(Track t, int i) => _blends[(cur.Id, t.Id)].Score - i * .8 - (Same(cur, t) ? 200 : Taste.Artists(cur).Intersect(Taste.Artists(t)).Any() ? 12 : 0);
            var skip = new HashSet<string>(); Track? best = null; Bridge? bridge = null; TrackData? d = null;
            // Du meilleur au moins bon, jusqu'à un titre dont les battements tombent vraiment ensemble ; sinon le meilleur, en fondu.
            for (int go = 0; go < 7 && bridge == null; go++)
            {
                bool Try(Track t) => go < 6 && !skip.Contains(t.Id) && _places[(cur.Id, t.Id)].Any(m => m.Synced || m.Calm) && !Same(cur, t);
                var top = pool.Select((t, i) => (t, i)).Where(x => _blends.ContainsKey((cur.Id, x.t.Id))).OrderByDescending(x => Try(x.t)).ThenByDescending(x => Rank(x.t, x.i)).Select(x => x.t).FirstOrDefault(); if (top == null) return;
                best = top; var mix = _blends[(cur.Id, top.Id)]; d = await Cache.Open(top); for (int k = 0; k < 80 && d.Analysis == null; k++) await Task.Delay(100); if (v != _nextVer || Engine.Current is not { } playing || playing.Id != cur.Id) return;
                if (!Try(top) || !playing.Complete || playing.Error != null) break; if (!d.Complete || d.Error != null) { skip.Add(top.Id); continue; }
                if (_bridge is { } old && old.A == cur.Id && old.B == top.Id) { bridge = old; break; }
                float ga = Engine.GainOf(playing), gb = Engine.GainOf(d); var spots = _places[(cur.Id, top.Id)]; double after = Engine.Position + 3; var g = await Task.Run(() => Dj.Join(playing, d, spots, ga, gb, after)); if (v != _nextVer || Engine.Current?.Id != cur.Id) return;
                if (g is { } ok) { bridge = ok.g; _blends[(cur.Id, top.Id)] = ok.m; } else
                {
                    // Trop tard pour ces endroits : le titre reste bon pour une autre fois. Sinon, ses battements ne collent pas.
                    skip.Add(top.Id); if (!spots.Any(m => (m.Synced || m.Calm) && m.From / (double)TrackData.Rate < after)) { _places[(cur.Id, top.Id)] = new(); _blends[(cur.Id, top.Id)] = mix with { Synced = false, Calm = false, Score = mix.Score / 2 }; }
                }
            }
            if (best == null || d == null) return; if (bridge != null && Engine.Position >= bridge.OutAt / (double)TrackData.Rate - 1) bridge = null;
            int from = Queue.FindIndex(Index + 1, t => ReferenceEquals(t, best)); if (from < 0) return;
            if (from != Index + 1 && _pending == 0) { Queue.RemoveAt(from); Queue.Insert(Index + 1, best); SaveQueue(); }
            _bridge = bridge; Engine.SetNext(d, best, bridge); QueueChanged?.Invoke();
        }
        catch (Exception e) { Log.Write("Mode DJ", e); }
    }

    /// <summary>Deux versions du même morceau s'enchaînent trop bien, mais personne ne veut l'entendre deux fois.</summary>
    static bool Same(Track a, Track b) => a.Id == b.Id || (Taste.TitleKey(a.Title) == Taste.TitleKey(b.Title) && Taste.Artists(a).Intersect(Taste.Artists(b)).Any());
}
