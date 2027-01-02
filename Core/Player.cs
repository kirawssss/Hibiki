using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Threading;
using Hibiki.Audio;

namespace Hibiki.Core;

/// <summary>File d'attente et enchaînements. Tout se passe sur le fil de l'interface.</summary>
public sealed partial class Player
{
    readonly Dispatcher _ui; readonly Random _rng = new();
    public Store Store { get; } public StreamCache Cache { get; } public Engine Engine { get; }
    public List<Track> Queue { get; } = new();
    public int Index { get; private set; } = -1;
    public Track? Current => Index >= 0 && Index < Queue.Count ? Queue[Index] : null;
    public bool Loading { get; private set; }
    public bool WantPlay { get; private set; }
    public double TransitionSeconds { get; private set; }

    public event Action? TrackChanged, StateChanged, QueueChanged;
    public event Action<string>? Notice;

    /// <summary>Faux pour les titres non téléchargés quand on est hors ligne.</summary>
    public Func<Track, bool> Usable { get; set; } = _ => true;
    public Func<bool> Offline { get; set; } = () => false;

    public Taste? Taste { get; set; }

    List<Track>? _order;
    int _ver, _nextVer, _pending, _fails; double _resumeAt;
    Settings S => Store.Settings;

    public Player(Store store, StreamCache cache, Engine engine, Dispatcher ui)
    {
        Store = store; Cache = cache; Engine = engine; _ui = ui;
        Apply();
        cache.InUse = id => engine.Uses(id) || Current?.Id == id;
        _ear = new(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (_, _) => Listen(), ui);
        engine.Advanced += tag => ui.BeginInvoke(() => OnAdvanced(tag as Track));
        engine.Ended += () => ui.BeginInvoke(OnEnded);
        engine.DeviceError += m => ui.BeginInvoke(() => { WantPlay = false; Notice?.Invoke(m); StateChanged?.Invoke(); });
        Queue.AddRange(store.M.Queue);
        if (store.M.QueueIndex >= 0 && store.M.QueueIndex < Queue.Count) { Index = store.M.QueueIndex; _resumeAt = store.M.Position; }
    }

    public void Apply()
    {
        // En mode DJ, un enchaînement qui ne se cale pas garde au moins un vrai fondu.
        double fade = S.Dj ? Math.Max(5, S.Crossfade) : S.Crossfade; bool fadeChanged = Engine.Crossfade != fade || (S.Dj && Engine.Normalize != S.Normalize); if (Engine.Normalize != S.Normalize) _bridge = null;
        Engine.Crossfade = fade; Engine.Normalize = S.Normalize; Engine.Volume = (float)S.Volume; Sound(Engine);
        if (fadeChanged && Engine.Loaded) PrepareNext();
    }

    public event Action? FxChanged;
    /// <summary>Règle les effets ; ce qui n'est pas donné ne change pas.</summary>
    public void SetFx(double? bass = null, double? speed = null, double? reverb = null)
    {
        bool rate = speed is { } v && v != S.Speed; if (bass is { } b) S.BassBoost = Math.Clamp(b, 0, Fx.MaxBass); if (speed is { } s) S.Speed = Math.Clamp(s, Fx.MinSpeed, Fx.MaxSpeed); if (reverb is { } r) S.Reverb = Math.Clamp(r, 0, 1);
        Sound(Engine); Sound(Trial); Store.Save(); FxChanged?.Invoke(); if (rate) StateChanged?.Invoke();
    }
    void Sound(Engine? e) { if (e == null) return; e.SetEq(S.Eq); e.BassStyle = S.BassStyle; e.SetFx(S.BassBoost, S.Speed, S.Reverb); }
    public void SetStyle(int style) { S.BassStyle = Math.Clamp(style, 0, Fx.Styles.Count - 1); if (S.BassBoost == 0) S.BassBoost = 1; SetFx(); }
    public void SetEq(double[] v) { S.Eq = (double[])v.Clone(); SetFx(); }
    /// <summary>Fait entendre le son d'origine tant que le bouton est tenu ; les réglages ne bougent pas.</summary>
    public void Bypass(bool on) { foreach (var e in new[] { Engine, Trial }) if (on) { e?.SetEq(new double[10]); e?.SetFx(0, 1, 0); } else Sound(e); }

    // ---- effets enregistrés ----

    FxPreset? _worn;
    FxPreset Now(string name) => new() { Name = name, Bass = S.BassBoost, Speed = S.Speed, Reverb = S.Reverb, Style = S.BassStyle, Eq = S.Eq.Any(g => g != 0) ? (double[])S.Eq.Clone() : null };
    void Wear(FxPreset p) { S.BassStyle = Math.Clamp(p.Style, 0, Fx.Styles.Count - 1); S.Eq = p.Eq is { Length: 10 } q ? (double[])q.Clone() : new double[10]; SetFx(p.Bass, p.Speed, p.Reverb); }
    public bool Wearing(FxPreset p) => Math.Abs(p.Bass - S.BassBoost) < .004 && Math.Abs(p.Speed - S.Speed) < .004 && Math.Abs(p.Reverb - S.Reverb) < .004 && (p.Style == S.BassStyle || p.Bass == 0) && (p.Eq ?? new double[10]).SequenceEqual(S.Eq);
    /// <summary>Enregistre les réglages actuels ; un nom déjà pris est remplacé.</summary>
    public FxPreset SavePreset(string name) { var p = Now(name); int i = S.FxPresets.FindIndex(x => x.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)); if (i >= 0) S.FxPresets[i] = p; else S.FxPresets.Add(p); SetFx(); return p; }
    public void DeletePreset(FxPreset p) { S.FxPresets.Remove(p); SetFx(); }
    /// <summary>Applique un effet enregistré, ou remet le son d'avant s'il l'est déjà.</summary>
    public void TogglePreset(FxPreset p) { if (Wearing(p)) { Wear(_worn is { } b && !Wearing(b) ? b : new()); return; } if (!S.FxPresets.Any(Wearing)) _worn = Now(""); Wear(p); }
    public void ResetFx() => Wear(new() { Style = S.BassStyle });
    public string? FxName => Fx.Name(S.Speed, S.Reverb);
    /// <summary>Active une ambiance, ou revient à la normale si elle l'est déjà. Les basses ne changent pas.</summary>
    public void TogglePreset(string name) { if (FxName == name) { SetFx(speed: 1, reverb: 0); return; } foreach (var p in Fx.Presets) if (p.name == name) SetFx(speed: p.speed, reverb: p.reverb); }

    /// <summary>Change à chaque lecture demandée : une page lente à charger ne remplace pas un choix plus récent.</summary>
    public int Asked { get; set; }

    public double Position => Loading ? _resumeAt : Engine.Loaded ? Engine.Position : _resumeAt;
    public double Duration => !Loading && Engine.Loaded && Engine.Duration > 0 ? Engine.Duration : Current?.Seconds ?? 0;

    // ---- ce qui a vraiment été entendu ----

    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew(); int _intent;
    readonly DispatcherTimer _ear; Track? _on; double _heard, _part, _length, _lastPos, _rate = 1; Leave _how = Leave.Other;
    void Listen()
    {
        double passed = _clock.Elapsed.TotalSeconds; _clock.Restart(); if (_on == null || Loading || !WantPlay || !Engine.Loaded) { _lastPos = -1; return; }
        double p = Engine.Position, step = p - _lastPos; if (Engine.Duration > 0) _length = Engine.Duration;
        // Un saut dans le titre n'est pas de l'écoute.
        double rate = Engine.Speed, top = Math.Max(1, Math.Max(rate, _rate)); // le disque a pu changer de vitesse depuis le dernier relevé
        if (_lastPos >= 0 && step > 0 && step < passed * top + .6) { _part += step; _heard += step * 2 / (rate + _rate); } _lastPos = p; _rate = rate;
    }

    /// <summary>Le titre en cours s'arrête : on retient ce qui en a été écouté, une seule fois.</summary>
    public void Close(Leave how)
    {
        var t = _on; _on = null; if (t == null) return; double h = _heard, l = _length > 0 ? _length : t.Seconds;
        if (l > 0 && (h >= 30 || _part / l >= .5)) Store.Counted(t); Taste?.Heard(t, h, l, how, _part);
    }
    void Open(Track t) { _on = t; _heard = _part = 0; _length = 0; _lastPos = -1; }

    // ---- lecture ----

    public void Play(IReadOnlyList<Track> list, int index, bool? shuffle = null)
    {
        if (list.Count == 0) return; Asked++;
        if (Offline())
        {
            if (index >= 0 && !Usable(list[index])) { if (index > 0 || list.Count == 1) { Notice?.Invoke("Ce titre n'est pas téléchargé"); return; } index = 0; }
            var pick = index >= 0 ? list[index] : null; list = list.Where(Usable).ToList();
            if (list.Count == 0) { Notice?.Invoke("Aucun titre de cette liste n'est téléchargé"); return; }
            if (pick != null) index = Math.Max(0, list.ToList().IndexOf(pick));
        }
        if (shuffle != null) S.Shuffle = shuffle.Value;
        var start = index >= 0 ? list[index] : S.Shuffle ? list[_rng.Next(list.Count)] : list[0];
        var copy = list.ToList();
        Queue.Clear(); Queue.AddRange(copy); _order = null; _pending = 0;
        Index = index >= 0 ? index : copy.IndexOf(start);
        if (S.Shuffle) Mix();
        QueueChanged?.Invoke();
        _fails = 0; WantPlay = true;
        _ = Load(0, 0.35);
    }

    public async void PlayRadio(Track t)
    {
        _more = 15; Play(new[] { t }, 0); _more = 6;
        int asked = Asked; if (Queue.Count == 1) await Extend(15);
        if (asked == Asked && !Loading) PrepareNext();
    }

    public void JumpTo(int i)
    {
        if (i < 0 || i >= Queue.Count) return;
        if (!Usable(Queue[i])) { Notice?.Invoke("Ce titre n'est pas téléchargé"); return; }
        Asked++; Index = i; _pending = 0; _fails = 0; WantPlay = true;
        _ = Load(0, 0.35);
    }

    public void Toggle()
    {
        if (Current == null) return;
        WantPlay = !WantPlay; _intent++; Listen();
        if (!Loading)
        {
            if (!Engine.Loaded) { _ = Load(_resumeAt, 0); return; }
            if (WantPlay && (Engine.AtEnd || (Engine.Duration > 0 && Engine.Position >= Engine.Duration - 0.05))) { _ = Engine.Seek(0); Engine.Resume(); if (_on == null) Started(Current); PrepareNext(); }
            else if (WantPlay) Engine.Resume(); else Engine.Pause();
        }
        StateChanged?.Invoke();
        SaveQueue();
    }
    public void Pause() { if (WantPlay) Toggle(); }
    public void Resume() { if (!WantPlay) Toggle(); }

    /// <summary>Passer le titre, à la demande de l'utilisateur.</summary>
    public void Next() { Asked++; _ = Advance(Leave.Skipped); }

    async Task Advance(Leave how)
    {
        int v = _ver, want = _intent;
        if (Following() < 0 && S.Repeat != 1 && S.Autoplay) { await Extend(); if (v != _ver || want != _intent) return; }
        int to = Following(); if (to < 0) return;
        _how = how;
        Index = to;
        if (_pending > 0) _pending--;
        if (how == Leave.Skipped) WantPlay = true; // un enchaînement automatique respecte la pause
        _ = Load(0, 0.35);
    }

    /// <summary>Le prochain titre lisible, en sautant ceux qui manquent hors ligne.</summary>
    int Following()
    {
        int i = Queue.FindIndex(Math.Min(Queue.Count, Index + 1), t => Usable(t));
        return i >= 0 ? i : S.Repeat == 1 ? Queue.FindIndex(t => Usable(t)) : -1;
    }

    public void Previous()
    {
        if (Current == null) return;
        int to = Queue.FindLastIndex(Math.Max(0, Index - 1), t => Usable(t));
        if ((!Loading && Position > 3) || Index == 0 || to < 0) { Seek(0); return; }
        Asked++; Index = to; WantPlay = true;
        _ = Load(0, 0.35);
    }

    public void Seek(double s)
    {
        if (Loading) return;
        if (!Engine.Loaded) { _resumeAt = s; StateChanged?.Invoke(); return; }
        _ = Seeking(s);
    }
    async Task Seeking(double s)
    {
        Listen(); _lastPos = -1;
        // Le saut remplace la platine courante : il faut reposer la suivante.
        if (await Engine.Seek(Math.Clamp(s, 0, Math.Max(0, Engine.Duration - 0.3)))) await _ui.InvokeAsync(() => { _lastPos = -1; PrepareNext(); StateChanged?.Invoke(); });
    }

    async Task Load(double at, double fade)
    {
        int v = ++_ver; _nextVer++; _bridge = null; _mixing = false;
        Listen(); Close(_how); _how = Leave.Other;
        var t = Current; if (t == null) return;
        Loading = true; _resumeAt = at; TransitionSeconds = fade;
        Engine.SetNext(null, null);
        TrackChanged?.Invoke(); StateChanged?.Invoke();
        try
        {
            var open = Cache.Open(t);
            if (Queue.Count - Index <= 2 && S.Autoplay && S.Repeat == 0) _ = Extend(_more); // la suite se prépare pendant que le titre charge
            if (await Task.WhenAny(open, Task.Delay(300)) != open && v == _ver) Engine.Stop();
            var d = await open;
            if (v != _ver) return;
            if (!await Engine.Play(d, at, fade, false) || v != _ver) return;
            Loading = false; _fails = 0;
            if (WantPlay) Engine.Resume(); else Engine.Pause();
            Started(t);
            StateChanged?.Invoke();
            PrepareNext();
        }
        catch (Exception e)
        {
            if (v != _ver) return;
            Log.Write("Lecture de " + t.Id, e);
            Loading = false; Engine.Stop();
            if (e is HttpRequestException or OperationCanceledException || ++_fails > 3)
            {
                WantPlay = false; _resumeAt = at; _fails = 0;
                Notice?.Invoke("Impossible de lire ce titre : " + Why(e));
                StateChanged?.Invoke();
                return;
            }
            Notice?.Invoke($"« {t.Title} » n'est pas disponible");
            await Advance(Leave.Other);
            if (v == _ver) { WantPlay = false; StateChanged?.Invoke(); } // rien d'autre à lire
        }
    }

    /// <summary>La vraie raison, en clair : « vérifie ta connexion » ne se dit que si c'est le cas.</summary>
    public static string Why(Exception e)
    {
        for (var x = e; x != null; x = x.InnerException)
        {
            if (x is HttpRequestException { StatusCode: { } code }) return $"YouTube a refusé (erreur {(int)code}).";
            if (x is System.Net.Sockets.SocketException) return "pas de connexion jusqu'à YouTube.";
            if (x is OperationCanceledException) return "YouTube met trop de temps à répondre.";
            if (x.Message == "Mode hors ligne") return "Hibiki est hors ligne.";
        }
        return $"problème dans Hibiki ({e.GetType().Name}).";
    }

    void Started(Track t) { Entered(t); Open(t); Store.Played(t); SaveQueue(); }

    void OnAdvanced(Track? t)
    {
        if (Loading || t == null || Engine.Current?.Id != t.Id) return; // avis en retard : un autre titre joue déjà
        int i = Index + 1 < Queue.Count && ReferenceEquals(Queue[Index + 1], t) ? Index + 1 : Queue.FindIndex(x => ReferenceEquals(x, t));
        if (i < 0) return;
        if (i != Index && _pending > 0) _pending--;
        Close(Leave.Ended); Index = i; TransitionSeconds = _bridge?.B == t.Id ? _bridge.Overlap : Math.Max(0.5, Engine.Crossfade);
        Started(t);
        TrackChanged?.Invoke(); StateChanged?.Invoke();
        PrepareNext();
    }

    async void OnEnded()
    {
        if (Loading || !Engine.AtEnd) return;
        Listen(); Close(Engine.Current?.Error == null ? Leave.Ended : Leave.Other);
        if (StopAfterTrack) { StopAfterTrack = false; /* sans préparer la suite : elle partirait avant la fin de la pause */ WantPlay = false; Engine.Pause(); StateChanged?.Invoke(); return; }
        if (S.Repeat == 2) { _ = Load(0, 0); return; }
        if (Index + 1 < Queue.Count || S.Repeat == 1 || S.Autoplay) { int v = _ver, want = _intent; await Advance(Leave.Ended); if (v != _ver || want != _intent || Loading) return; }
        WantPlay = false; Engine.Pause(); StateChanged?.Invoke();
    }

    // ---- préparation du suivant ----

    int NextIndex() => S.Repeat == 2 ? Index : Following();

    public async void PrepareNext()
    {
        int v = ++_nextVer; _mixing = Settled = false;
        Engine.SetNext(null, null);
        if (StopAfterTrack) return;
        for (int guard = 0; guard < 5; guard++)
        {
            if (Queue.Count - Index <= 2 && S.Autoplay && S.Repeat == 0) { await Extend(); if (v != _nextVer) return; }
            int i = NextIndex();
            if (i < 0) return;
            var t = Queue[i];
            try
            {
                var d = await Cache.Open(t);
                // L'analyse (volume, silences) rend l'enchaînement propre ; on l'attend un peu.
                for (int k = 0; k < 80 && d.Analysis == null && v == _nextVer; k++) await Task.Delay(100);
                if (v != _nextVer) return;
                Engine.SetNext(d, t);
                if (i + 1 < Queue.Count) Cache.Hint(Queue[i + 1]);
                if (S.Dj && S.Repeat != 2) await Arrange(v);
                return;
            }
            catch (Exception e)
            {
                if (v != _nextVer) return;
                Log.Write("Préparation de " + t.Id, e);
                if (e is HttpRequestException or OperationCanceledException || i == Index) return;
                Queue.Remove(t); _order?.Remove(t); QueueChanged?.Invoke();
            }
        }
    }

    Task? _extending; int _more = 6;
    Track? _extendSeed;
    Task Extend(int count = 6)
    {
        var seed = Queue.Count > 0 ? Queue[^1] : null;
        if (_extending is { IsCompleted: false } && ReferenceEquals(seed, _extendSeed)) return _extending;
        _extendSeed = seed; return _extending = ExtendCore(count);
    }
    async Task ExtendCore(int count)
    {
        if (Queue.Count == 0 || Taste == null) return;
        var seed = Queue[^1];
        try
        {
            var more = await Taste.Continue(Queue.ToList(), count);
            // La file a pu changer pendant la requête.
            if (Queue.Count == 0 || !ReferenceEquals(Queue[^1], seed)) return;
            Queue.AddRange(more); _order?.AddRange(more);
            QueueChanged?.Invoke(); SaveQueue();
        }
        catch (Exception e) { Log.Write("Radio", e); }
    }

    // ---- minuterie ----

    DispatcherTimer? _sleep; public DateTime? SleepAt { get; private set; } public bool StopAfterTrack { get; private set; }

    /// <param name="minutes">0 = annuler, -1 = à la fin du titre.</param>
    public void SetSleep(double minutes)
    {
        bool had = StopAfterTrack; _sleep?.Stop(); _sleep = null; SleepAt = null; StopAfterTrack = minutes < 0;
        if (minutes > 0)
        {
            SleepAt = DateTime.Now.AddMinutes(minutes); _sleep = new(DispatcherPriority.Normal, _ui) { Interval = TimeSpan.FromMinutes(minutes) };
            _sleep.Tick += (_, _) => { SetSleep(0); if (!WantPlay) return; WantPlay = false; _intent++; Engine.Pause(8); StateChanged?.Invoke(); SaveQueue(); }; _sleep.Start();
        }
        if (had != StopAfterTrack && Engine.Loaded && !Loading) PrepareNext();
        StateChanged?.Invoke();
    }

    // ---- file d'attente ----

    public void PlayNext(Track t) { if (Current == null) { Play(new[] { t }, 0); return; } Insert(Index + 1, t); _pending++; Notice?.Invoke("À suivre : " + t.Title); }
    public void Enqueue(Track t) { if (Current == null) { Play(new[] { t }, 0); return; } Insert(Math.Min(Queue.Count, Index + 1 + _pending), t); _pending++; Notice?.Invoke("Ajouté à la file"); }

    void Insert(int i, Track t)
    {
        t = Clone(t); // une entrée de file distincte, même si le titre y figure déjà
        Queue.Insert(i, t); _order?.Add(t);
        Edited();
    }
    static Track Clone(Track t) => new() { Id = t.Id, Title = t.Title, Artist = t.Artist, ArtistId = t.ArtistId, Album = t.Album, AlbumId = t.AlbumId, Thumb = t.Thumb, Seconds = t.Seconds };

    public void Remove(int i)
    {
        if (i <= Index || i >= Queue.Count) return;
        if (i <= Index + _pending) _pending--;
        _order?.Remove(Queue[i]); Queue.RemoveAt(i);
        Edited();
    }

    public void Move(int from, int to)
    {
        if (from <= Index || to <= Index || from >= Queue.Count || to >= Queue.Count || from == to) return;
        var t = Queue[from]; Queue.RemoveAt(from); Queue.Insert(to, t);
        // Un titre posé en tête de file par l'utilisateur y reste : le DJ ne le remplace pas.
        if (from <= Index + _pending && to > Index + _pending) _pending--; else if (from > Index + _pending && to <= Index + _pending + (S.Dj ? 1 : 0)) _pending++;
        Edited();
    }

    void Edited() { QueueChanged?.Invoke(); SaveQueue(); PrepareNext(); }

    void Mix()
    {
        _order = Queue.ToList();
        var cur = Current; var rest = Queue.Where((_, i) => i != Index).ToList();
        for (int i = rest.Count - 1; i > 0; i--) { int j = _rng.Next(i + 1); (rest[i], rest[j]) = (rest[j], rest[i]); }
        Queue.Clear(); if (cur != null) Queue.Add(cur); Queue.AddRange(rest); Index = cur == null ? -1 : 0; _pending = 0;
    }

    public void ToggleShuffle()
    {
        S.Shuffle = !S.Shuffle;
        if (S.Shuffle) { if (Queue.Count > 0) Mix(); }
        else if (_order != null) { var cur = Current; Queue.Clear(); Queue.AddRange(_order); _order = null; Index = cur == null ? -1 : Queue.IndexOf(cur); }
        Edited(); StateChanged?.Invoke();
    }

    public void CycleRepeat() { S.Repeat = (S.Repeat + 1) % 3; Store.Save(); PrepareNext(); StateChanged?.Invoke(); }

    public void SetVolume(double v) { S.Volume = Math.Clamp(v, 0, 1); Engine.Volume = (float)S.Volume; Store.Save(); }

    public void SaveQueue()
    {
        int from = Math.Max(0, Index - 50);
        Store.M.Queue = Queue.Skip(from).Take(500).ToList(); Store.M.QueueIndex = Index - from; Store.M.Position = Position;
        Store.Save();
    }
}
