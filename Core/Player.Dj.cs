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
    /// <summary>Le geste préparé vers le titre suivant, ou null.</summary>
    public Moves? NextMove => BridgeAt != null ? _bridge!.Style : null;
    public static string Name(Moves m) => m switch { Moves.Mix => "Mélange calé", Moves.Filter => "Filtre", Moves.Cut => "Coupe franche", Moves.Echo => "Écho", Moves.Roll => "Boucle", Moves.Brake => "Freinage", _ => "Fondu" };
    public static string Help(Moves m) => m switch { Moves.Mix => "Les deux titres jouent ensemble, battements calés", Moves.Filter => "Le titre s'amincit pendant que le suivant arrive", Moves.Cut => "Arrêt net, le suivant part sur le temps fort", Moves.Echo => "Le titre s'arrête et rebondit en écho", Moves.Roll => "Le dernier temps tourne en boucle de plus en plus vite", Moves.Brake => "Le titre ralentit comme un vinyle qu'on arrête", _ => "" };
    public Moves MovesOn => (Moves)S.DjMoves & Moves.All;

    long _entered; string _enteredId = ""; Moves _last, _before; bool _mixing;
    /// <summary>Un titre commence : on retient où l'on y est entré et le geste utilisé, pour varier le suivant.</summary>
    void Entered(Track t)
    {
        if (_bridge is { } b && b.B == t.Id) { _entered = b.From; _before = _last; _last = b.Style; if (Queue.Take(Index).LastOrDefault(x => x.Id == b.A) is { } from) _live = new(from, t, b); } else _entered = 0;
        _enteredId = t.Id; _bridge = null; _mixing = false; _blends.Clear(); _places.Clear();
    }
    Plan How() => new(S.DjWhere, MovesOn, _enteredId == Current?.Id ? _entered : 0, _last, _before);

    public void SetDjWhere(int where) { S.DjWhere = where; Replan(); }
    public void SetDjMove(Moves m, bool on) { S.DjMoves = (int)(on ? MovesOn | m : MovesOn & ~m); Replan(); }
    void Replan() { _bridge = null; _blends.Clear(); _places.Clear(); Store.Save(); if (S.Dj && Engine.Loaded && !Loading) PrepareNext(); QueueChanged?.Invoke(); }

    /// <summary>« Enchaîner maintenant » : part au prochain premier temps, sans attendre le passage prévu.</summary>
    public async void MixNow()
    {
        if (_mixing || Loading || !S.Dj || Current is not { } cur || Engine.Current is not { } playing || playing.Id != cur.Id) return; int i = Following(); if (i < 0) { Next(); return; }
        var t = Queue[i]; if (!Cache.Compared(t.Id) && !Cache.OnDisk(t.Id)) { Next(); return; }
        _mixing = true; int v = ++_nextVer;
        try
        {
            var here = await Cache.Edges(cur); var there = await Cache.Edges(t); var d = await Cache.Open(t); for (int k = 0; k < 50 && (!d.Complete || d.Analysis == null); k++) await Task.Delay(100); if (v != _nextVer) return;
            Bridge? g = null; if (here != null && there != null && d.Complete && playing.Complete)
            {
                float ga = Engine.GainOf(playing), gb = Engine.GainOf(d); var how = How(); double at = Engine.Position;
                // 1,5 s d'avance : le temps de préparer le son.
                g = await Task.Run(() => { foreach (var m in Dj.Now(here, there, how, (long)((at + 1.5) * TrackData.Rate))) { var x = Dj.Render(playing, d, m, ga, gb); if (x.Tight) return x; } return null; }); if (v != _nextVer) return;
            }
            if (g == null || Engine.Position >= g.OutAt / (double)TrackData.Rate - 1.02) { _mixing = false; Next(); return; }
            _bridge = g; _bridgeTo = t; Engine.SetNext(d, t, g); QueueChanged?.Invoke();
        }
        catch (Exception e) { Log.Write("Enchaîner maintenant", e); _mixing = false; Next(); }
        finally { if (v != _nextVer) _mixing = false; }
    }
    public bool Mixing => _mixing; public Moves LastMove => _last;

    public void Dispatch(Action a) => _ui.BeginInvoke(a);
    public void SetDj(bool on)
    {
        if (S.Dj == on) return; S.Dj = on; _bridge = null; double before = Engine.Crossfade; Apply(); Store.Save();
        if (Engine.Loaded && !Loading && before == Engine.Crossfade) PrepareNext(); QueueChanged?.Invoke(); StateChanged?.Invoke();
    }

    /// <summary>Le titre suivant habituel est déjà prêt : si rien n'aboutit à temps, la musique continue normalement.</summary>
    async Task Arrange(int v)
    {
        var cur = Current; if (cur == null) return; Settled = false;
        try
        {
            if (S.Autoplay && S.Repeat == 0 && !Offline() && Queue.Count - Index - 1 < Pool - 2) { await Extend(Pool); if (v != _nextVer) return; }
            var here = await Cache.Edges(cur); if (here == null || v != _nextVer) return;
            Tagged(cur, here); var how = How(); var pool = (_pending > 0 ? Queue.Skip(NextIndex()).Take(1) : Queue.Skip(Index + 1).Where(Usable).Take(Pool)).ToList(); int got = 0;
            if (_blends.Count > 3000) { _blends.Clear(); _places.Clear(); }
            // D'abord ce qu'on connaît déjà, puis quelques nouveaux, sans se presser pour ménager YouTube.
            foreach (var t in pool.OrderBy(t => Cache.Compared(t.Id) ? 0 : Cache.OnDisk(t.Id) ? 1 : 2).ToList())
            {
                bool load = !Cache.Compared(t.Id) && !Cache.OnDisk(t.Id);
                if (load) { if (!MayCompare() || got >= Fetch || Engine.Duration - Engine.Position < 45) break; if (got++ > 0) { await Task.Delay(1500); if (v != _nextVer) return; } }
                if (!_blends.ContainsKey((cur.Id, t.Id)))
                {
                    DjInfo? there = null; try { there = await Cache.Edges(t); } catch (Exception e) { Log.Write("Comparaison de " + t.Id, e); if (e is System.Net.Http.HttpRequestException) { if (v != _nextVer) return; break; } }
                    if (v != _nextVer) return; if (there == null) continue; Tagged(t, there);
                    var m = Mine(cur, t, here, there, await Task.Run(() => Dj.Places(here, there, how))); if (v != _nextVer) return; _blends[(cur.Id, t.Id)] = m[0]; _places[(cur.Id, t.Id)] = m; if (load) QueueChanged?.Invoke();
                }
            }
            double Rank(Track t, int i) => _blends[(cur.Id, t.Id)].Rank - i * .8 - (Same(cur, t) ? 200 : Taste.Artists(cur).Intersect(Taste.Artists(t)).Any() ? 12 : 0);
            var skip = new HashSet<string>(); Track? best = null; Bridge? bridge = null; TrackData? d = null;
            // Du meilleur au moins bon, jusqu'à un titre dont les battements tombent vraiment ensemble ; sinon le meilleur, en fondu.
            for (int go = 0; go < 7 && bridge == null; go++)
            {
                bool Try(Track t) => go < 6 && !skip.Contains(t.Id) && _places[(cur.Id, t.Id)].Any(m => m.Ready) && !Same(cur, t);
                var top = pool.Select((t, i) => (t, i)).Where(x => _blends.ContainsKey((cur.Id, x.t.Id))).OrderByDescending(x => Try(x.t)).ThenByDescending(x => Rank(x.t, x.i)).Select(x => x.t).FirstOrDefault(); if (top == null) return;
                best = top; var mix = _blends[(cur.Id, top.Id)]; d = await Cache.Open(top); for (int k = 0; k < 80 && d.Analysis == null; k++) await Task.Delay(100); if (v != _nextVer || Engine.Current is not { } playing || playing.Id != cur.Id) return;
                if (!Try(top) || !playing.Complete || playing.Error != null) break; if (!d.Complete || d.Error != null) { skip.Add(top.Id); continue; }
                if (_bridge is { } old && old.A == cur.Id && old.B == top.Id && Engine.Position < old.OutAt / (double)TrackData.Rate - 1.02) { bridge = old; break; }
                float ga = Engine.GainOf(playing), gb = Engine.GainOf(d); var spots = _places[(cur.Id, top.Id)]; double after = Engine.Position + 3;
                // L'auditeur a avancé plus loin que prévu : on cherche de nouveaux endroits dans ce qui reste.
                if (!spots.Any(m => m.Ready && m.From / (double)TrackData.Rate >= after) && Cache.Compared(top.Id) && await Cache.Edges(top) is { } there) { spots = await Task.Run(() => Dj.Places(here, there, how with { After = (long)(after * TrackData.Rate) })); if (v != _nextVer) return; }
                var g = await Task.Run(() => Dj.Join(playing, d, spots, ga, gb, after)); if (v != _nextVer || Engine.Current?.Id != cur.Id) return;
                if (g is { } ok) { bridge = ok.g; _blends[(cur.Id, top.Id)] = ok.m; } else
                {
                    // Trop tard pour ces endroits : le titre reste bon pour une autre fois. Sinon, ses battements ne collent pas.
                    skip.Add(top.Id); if (!spots.Any(m => (m.Ready) && m.From / (double)TrackData.Rate < after)) { _places[(cur.Id, top.Id)] = new(); _blends[(cur.Id, top.Id)] = mix with { Synced = false, Calm = false, Style = Moves.None, Score = mix.Score / 2, Rank = mix.Rank / 2 }; }
                }
            }
            if (best == null || d == null) return; if (bridge != null && Engine.Position >= bridge.OutAt / (double)TrackData.Rate - 1.02) bridge = null;
            int from = Queue.FindIndex(Index + 1, t => ReferenceEquals(t, best)); if (from < 0) return;
            if (from != Index + 1 && _pending == 0) { Queue.RemoveAt(from); Queue.Insert(Index + 1, best); SaveQueue(); }
            _bridge = bridge; _bridgeTo = best; Engine.SetNext(d, best, bridge); QueueChanged?.Invoke();
        }
        catch (Exception e) { Log.Write("Mode DJ", e); }
        finally { if (v == _nextVer) { Settled = true; if (_bridge == null) QueueChanged?.Invoke(); } }
    }

    /// <summary>Deux versions du même morceau s'enchaînent trop bien, mais personne ne veut l'entendre deux fois.</summary>
    static bool Same(Track a, Track b) => a.Id == b.Id || (Taste.TitleKey(a.Title) == Taste.TitleKey(b.Title) && Taste.Artists(a).Intersect(Taste.Artists(b)).Any());
}
