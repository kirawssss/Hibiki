using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Hibiki.Core;

public enum Leave { Ended, Skipped, Other }
/// <summary>Sortes de sélection de « Pour toi ».</summary>
public enum Choice { Mix, Known, New, Never, Surprise }

/// <summary>
/// Recommandations, entièrement calculées sur l'ordinateur. Chaque titre reçoit un score (écoutes complètes, titres aimés, playlists,
/// artistes, proximité dans les radios) ; un repos après chaque écoute et une part réservée aux découvertes évitent de tourner en rond.
/// À utiliser depuis le fil de l'interface.
/// </summary>
public sealed class Taste
{
    public sealed class Song
    {
        public string Key { get; set; } = "";
        public Track Track { get; set; } = new();
        /// <summary>Ce que les écoutes ont appris, à la date <see cref="At"/>. S'efface de moitié tous les 30 jours.</summary>
        public double Weight { get; set; }
        public DateTime At { get; set; }
        public double Gain { get; set; } public DateTime GainDay { get; set; }
        public List<DateTime> Plays { get; set; } = new();
        public DateTime? Skipped { get; set; }
        public bool Banned { get; set; }
        /// <summary>Sélections de suite où ce titre a été montré sans être écouté.</summary>
        public int Shown { get; set; } public DateTime ShownAt { get; set; }
    }
    public sealed class Selection { public List<Track> Tracks { get; set; } = new(); public DateTime At { get; set; } public bool Seen { get; set; } }
    public sealed class Near { public DateTime At { get; set; } public Track Seed { get; set; } = new(); public List<Track> Tracks { get; set; } = new(); }
    public sealed class Model
    {
        public bool Started { get; set; }
        public Dictionary<string, Song> Songs { get; set; } = new();
        public List<Track> Mix { get; set; } = new(); public DateTime MixAt { get; set; } public int MixNew { get; set; } public bool MixSeen { get; set; }
        public Dictionary<Choice, Selection> Others { get; set; } = new();
        /// <summary>Artistes mis de côté, avec la date de retour.</summary>
        public Dictionary<string, DateTime> Muted { get; set; } = new();
        public DateTime Day { get; set; } public int Fetched { get; set; }
    }

    const int DailyRadios = 6, CacheDays = 7;
    readonly Store _s; readonly Func<string, Task<List<Track>>> _radio; readonly Random _rng;
    public Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;
    public Func<Track, bool> Usable { get; set; } = _ => true;
    public Func<bool> Offline { get; set; } = () => false;
    public Model M { get; private set; }
    public Dictionary<string, Near> Radios { get; private set; }
    public event Action? MixChanged;
    static string SongsFile => Path.Combine(Store.Dir, "gouts.json");
    static string RadiosFile => Path.Combine(Store.Dir, "radios.json");

    public Taste(Store s, Func<string, Task<List<Track>>> radio, int? seed = null)
    {
        _s = s; _radio = radio; _rng = seed is { } x ? new Random(x) : new Random();
        M = Read<Model>(SongsFile) ?? new(); Radios = Read<Dictionary<string, Near>>(RadiosFile) ?? new();
        foreach (var g in M.Songs.Values) Learn(g.Track, g.Key);
        if (M.Started) return;
        // Première fois : l'ancien historique ne dit pas si les titres ont été écoutés en entier, il compte donc peu.
        M.Started = true;
        foreach (var t in s.M.History.Take(100).Reverse()) Add(Of(t), .3 * Math.Min(3, Math.Max(1, s.M.Plays.GetValueOrDefault(t.Id))), false);
        // Les derniers titres lancés viennent sans doute d'être entendus : on les laisse reposer un peu.
        foreach (var t in s.M.History.Take(6)) Of(t).Plays.Add(Now().AddHours(-12));
    }

    int _age;

    static T? Read<T>(string f) where T : class
    {
        try { return File.Exists(f) ? JsonSerializer.Deserialize<T>(File.ReadAllText(f)) : null; }
        catch (Exception e) { Log.Write("Lecture de " + f, e); return null; }
    }
    static void Write<T>(string f, T v)
    {
        try { File.WriteAllText(f + ".tmp", JsonSerializer.Serialize(v)); File.Move(f + ".tmp", f, true); }
        catch (Exception e) { Log.Write("Écriture de " + f, e); }
    }
    public void Save()
    {
        if (M.Songs.Count > 3000) foreach (var g in M.Songs.Values.Where(g => !g.Banned).OrderBy(g => g.At).Take(600).ToList()) M.Songs.Remove(g.Key);
        Write(SongsFile, M);
    }
    public void Forget() { _age++; _mixing = null; _running.Clear(); M = new Model { Started = true }; Radios.Clear(); _keys.Clear(); _ids.Clear(); Save(); Write(RadiosFile, Radios); MixChanged?.Invoke(); }

    // ---- reconnaître un même morceau ----

    readonly Dictionary<string, List<(HashSet<string> who, string key)>> _keys = new(); readonly Dictionary<string, string> _ids = new();
    const string Variant = @"remix|live|en concert|sped.?up|speed.?up|slowed|reverb|nightcore|remaster(ed|isé)?|official|officiel(le)?|video|vidéo|audio|lyrics?|paroles|clip|acoustic|acoustique|version|edit|instrumental|visuali[sz]er|extended|mix|demo|karaoke|8d|feat|ft|with|avec|from|explicit|hd|4k";
    static readonly Regex Brackets = new(@"\s*[\(\[][^\)\]]*\b(" + Variant + @")\b[^\)\]]*[\)\]]", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        Tail = new(@"\s+[-–—|]\s+[^-–—|]*\b(" + Variant + @")\b.*$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        Bare = new(@"(\s+(sped up|slowed|nightcore|reverb|\+))+(\s+version)?\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    public static string TitleKey(string title) { var t = Bare.Replace(Tail.Replace(Brackets.Replace(title, ""), ""), ""); var k = Importer.Plain(t); return k.Length > 0 ? k : Importer.Plain(title); }
    public static List<string> Artists(Track t) => Regex.Split(t.Artist, @"\s*,\s*|\s+(?:et|&|and|x|feat\.?|ft\.?)\s+", RegexOptions.IgnoreCase).Select(Importer.Plain).Where(a => a.Length > 0).ToList();
    static string Lead(Track t) => Artists(t).FirstOrDefault() ?? t.Id;

    /// <summary>La même clé pour un morceau et ses versions live, remix, accélérées ou remises en ligne.</summary>
    public string Key(Track t)
    {
        if (_ids.TryGetValue(t.Id, out var known)) return known;
        return Learn(t, null);
    }
    string Learn(Track t, string? key)
    {
        string title = TitleKey(t.Title); if (title.Length == 0) return _ids[t.Id] = key ?? t.Id;
        var who = Artists(t).ToHashSet(); if (!_keys.TryGetValue(title, out var l)) _keys[title] = l = new();
        if (key == null) { foreach (var e in l) if (e.who.Overlaps(who)) { key = e.key; break; } }
        if (key == null) key = title + "|" + Lead(t);
        if (!l.Any(e => e.key == key && e.who.SetEquals(who))) l.Add((who, key));
        if (_ids.Count > 20000) _ids.Clear();
        return _ids[t.Id] = key;
    }

    // ---- apprendre ----

    Song Of(Track t) { var k = Key(t); if (!M.Songs.TryGetValue(k, out var g)) M.Songs[k] = g = new Song { Key = k, Track = t, At = Now() }; return g; }
    double Weight(Song g) => g.Weight * Math.Pow(.5, Math.Max(0, (Now() - g.At).TotalDays) / 30);

    void Add(Song g, double w, bool auto)
    {
        var now = Now();
        if (w > 0)
        {
            // Ce que l'algorithme a choisi lui-même pèse moins, sinon il finirait par s'écouter parler.
            if (auto) w *= .4; if (g.GainDay != now.Date) { g.GainDay = now.Date; g.Gain = 0; } w = Math.Min(w, 4 - g.Gain); g.Gain += w;
        }
        g.Weight = Math.Clamp(Weight(g) + w, -12, 15); g.At = now;
    }

    /// <param name="heard">Secondes réellement entendues, sans les pauses ni les sauts.</param>
    /// <param name="along">Secondes parcourues dans le morceau ; différent du temps entendu quand la vitesse change.</param>
    public void Heard(Track t, double heard, double length, Leave how, double? along = null)
    {
        if (length <= 0) length = t.Seconds; if (length <= 0) return;
        double part = (along ?? heard) / length; var g = Of(t); bool counted = heard >= 30 || part >= .5;
        if (counted) { g.Plays.Add(Now()); g.Plays.RemoveAll(p => (Now() - p).TotalDays > 30); g.Track = t; g.Shown = 0; }
        if (part >= .9 || (how == Leave.Ended && part >= .85)) Add(g, 2, t.Auto);
        else if (part >= .6) Add(g, 1, t.Auto);
        else if (how == Leave.Skipped && part < .3) { Add(g, heard < 15 ? -3 : -1, false); if (heard < 15) g.Skipped = Now(); }
        else if (!counted) return;
        Save();
    }

    public bool IsBanned(Track t) => M.Songs.TryGetValue(Key(t), out var g) && g.Banned;
    public void Ban(Track t, bool on)
    {
        var g = Of(t); g.Banned = on; if (on) Drop(x => Key(x) == g.Key); Save(); MixChanged?.Invoke();
    }
    void Drop(Predicate<Track> what) { M.Mix.RemoveAll(what); foreach (var o in M.Others.Values) o.Tracks.RemoveAll(what); }

    /// <summary>Met un artiste de côté dans les propositions ; 0 jour le fait revenir.</summary>
    public void Mute(Track t, int days)
    {
        var a = Lead(t); if (days <= 0) M.Muted.Remove(a); else { M.Muted[a] = Now().AddDays(days); Drop(x => Lead(x) == a); } Save(); MixChanged?.Invoke();
    }
    public bool IsMuted(Track t) => M.Muted.TryGetValue(Lead(t), out var until) && until > Now();

    // ---- ne pas reproposer sans fin ce qui n'intéresse pas ----

    /// <summary>La sélection est à l'écran : ce qui n'aura pas été écouté d'ici la prochaine reviendra moins vite.</summary>
    public void Seen(Choice c) { if (c == Choice.Mix) M.MixSeen = true; else if (M.Others.TryGetValue(c, out var o)) o.Seen = true; }
    void Passed(IEnumerable<Track> shown, DateTime since)
    {
        foreach (var k in shown.Select(t => (t, Key(t))).DistinctBy(x => x.Item2).ToList()) { var g = Of(k.t); if (g.Plays.Count > 0 && g.Plays[^1] >= since) continue; g.Shown = Math.Min(8, g.Shown + 1); g.ShownAt = Now(); if (g.Plays.Count == 0) g.Track = k.t; }
    }
    /// <summary>Montré puis ignoré : deux jours de pause, puis quatre, huit… jusqu'à un mois.</summary>
    public bool Overseen(string key) => M.Songs.TryGetValue(key, out var g) && g.Shown > 0 && (Now() - g.ShownAt).TotalDays < Math.Min(30, Math.Pow(2, g.Shown));

    /// <summary>Ajoute ce qu'un autre appareil a appris. Le refaire ne change rien.</summary>
    public void Absorb(Model other)
    {
        foreach (var o in other.Songs.Values)
        {
            if (o?.Track is not { Id.Length: > 0 } || !double.IsFinite(o.Weight)) continue; bool had = M.Songs.ContainsKey(Key(o.Track)); var g = Of(o.Track); var now = Now(); var at = o.At > now ? now : o.At;
            if (!had || at > g.At) { g.Weight = Math.Clamp(o.Weight, -12, 15); g.At = at; }
            g.Plays = g.Plays.Concat(o.Plays ?? new()).Where(p => p <= now && (now - p).TotalDays <= 30).Distinct().OrderBy(p => p).TakeLast(200).ToList(); g.Banned |= o.Banned; if (o.Skipped is { } s && s <= now && (g.Skipped == null || s > g.Skipped)) g.Skipped = s;
        }
        foreach (var (a, until) in other.Muted ?? new()) if (until > Now() && until < Now().AddDays(31) && (!M.Muted.TryGetValue(a, out var u) || until > u)) M.Muted[a] = until;
        Save(); MixChanged?.Invoke();
    }

    // ---- choisir ----

    sealed class Cand { public Track Track = new(); public string Key = "", Lead = ""; public double T, Score; public bool New, Far; public int Rank = -1; public DateTime Last; }

    /// <summary>Goût pour chaque morceau, entre -1 et 1.</summary>
    public Dictionary<string, double> Likes()
    {
        var w = new Dictionary<string, double>(); foreach (var g in M.Songs.Values) w[g.Key] = Weight(g);
        foreach (var k in _s.M.Liked.Select(Key).Distinct()) w[k] = w.GetValueOrDefault(k) + 5;
        foreach (var k in _s.M.Playlists.SelectMany(p => p.Tracks).Select(Key).Distinct()) w[k] = w.GetValueOrDefault(k) + 2.5;
        return w.ToDictionary(x => x.Key, x => Math.Tanh(x.Value / 5));
    }

    /// <summary>Repos d'un morceau : 20 h après une écoute, de plus en plus long s'il revient souvent dans la semaine, jusqu'à cinq jours.</summary>
    public bool Resting(string key)
    {
        if (!M.Songs.TryGetValue(key, out var g)) return false; var now = Now();
        if (g.Banned || (g.Skipped is { } s && (now - s).TotalHours < 48)) return true;
        if (g.Plays.Count == 0) return false;
        int week = g.Plays.Count(p => (now - p).TotalDays < 7); return (now - g.Plays[^1]).TotalHours < Math.Min(120, 20 * Math.Pow(1.6, Math.Max(0, week - 1)));
    }

    /// <param name="around">Radio de l'ambiance en cours : on reste alors dans ce style.</param>
    /// <param name="before">Titres déjà dans la file, du plus ancien au plus récent.</param>
    public List<Track> Pick(int count, IReadOnlyList<Track>? around = null, IEnumerable<Track>? before = null, Choice kind = Choice.Mix)
    {
        foreach (var a in M.Muted.Where(x => x.Value <= Now()).Select(x => x.Key).ToList()) M.Muted.Remove(a);
        var library = _s.M.Liked.Concat(_s.M.Playlists.SelectMany(p => p.Tracks)).Select(Key).ToHashSet();
        var now = Now(); double d = Math.Clamp(_s.Settings.Discovery, 0, 1); var likes = Likes(); bool offline = Offline();
        var all = new Dictionary<string, Cand>(); var tail = (before ?? Array.Empty<Track>()).ToList(); var taken = tail.Select(Key).ToHashSet();
        void Put(Track t, int rank, bool far)
        {
            if (!Usable(t) || M.Muted.ContainsKey(Lead(t))) return; var k = Key(t); if (taken.Contains(k)) return;
            if (all.TryGetValue(k, out var c)) { if (rank >= 0 && c.Rank < 0) c.Rank = rank; c.Far &= far; return; }
            M.Songs.TryGetValue(k, out var g); if (g?.Banned == true) return; bool fresh = g == null || g.Plays.Count == 0 && g.Weight <= 0; bool mine = library.Contains(k) || !fresh;
            // Une vidéo d'une heure ou un extrait de dix secondes ne fait pas une bonne découverte.
            if (!mine && t.Seconds > 0 && t.Seconds is < 60 or > 720) return;
            all[k] = new Cand { Track = t, Key = k, Lead = Lead(t), T = likes.GetValueOrDefault(k), New = !mine, Rank = rank, Far = far, Last = g?.Plays.LastOrDefault() ?? default };
        }
        if (around != null) for (int i = 0; i < around.Count; i++) Put(around[i], i, i >= 15);
        var mood = around == null || offline ? null : around.SelectMany(Artists).ToHashSet();
        bool Fits(Track t) => mood == null || Artists(t).Any(mood.Contains);
        foreach (var t in _s.M.Liked.Concat(_s.M.Playlists.SelectMany(p => p.Tracks)).Concat(M.Songs.Values.Where(g => g.Plays.Count > 0 || g.Weight > 0).Select(g => g.Track)).Concat(_s.M.OfflineSingles).Concat(_s.M.OfflinePages.SelectMany(p => p.Tracks))) if (Fits(t)) Put(t, -1, false);
        // Proximité : un titre voisin de ce que tu aimes, d'après les radios gardées en mémoire.
        var near = new Dictionary<string, (double a, double b)>();
        foreach (var r in Radios.Values)
        {
            double s = Math.Max(0, likes.GetValueOrDefault(Key(r.Seed))); if (s <= 0) continue;
            for (int i = 0; i < r.Tracks.Count; i++)
            {
                var t = r.Tracks[i]; if (mood == null || Fits(t)) Put(t, -1, i >= 15); var k = Key(t); double v = s / (1 + i / 25.0); var (a, b) = near.GetValueOrDefault(k);
                near[k] = v > a ? (v, a) : v > b ? (a, v) : (a, b);
            }
        }
        var artists = new Dictionary<string, double>(); foreach (var g in M.Songs.Values.Select(g => (g.Key, g.Track)).Concat(_s.M.Liked.Concat(_s.M.Playlists.SelectMany(p => p.Tracks)).Select(t => (Key: Key(t), Track: t))).DistinctBy(x => x.Key)) { var a = Lead(g.Track); artists[a] = artists.GetValueOrDefault(a) + likes.GetValueOrDefault(g.Key); }
        foreach (var c in all.Values)
        {
            var (a, b) = near.GetValueOrDefault(c.Key); double art = Math.Tanh(artists.GetValueOrDefault(c.Lead) / 4); M.Songs.TryGetValue(c.Key, out var g);
            c.Score = 30 * c.T + 25 * art + 30 * Math.Min(1, a + b) + (c.Rank >= 0 ? 25 / (1 + c.Rank / 20.0) : 0) + (c.New ? 25 * d - 5 : 0) - 6 * (g?.Shown ?? 0) - 8 * Math.Clamp((g?.Plays.Count(p => (now - p).TotalDays < 7) ?? 0) - 1, 0, 5);
            c.Far &= artists.GetValueOrDefault(c.Lead) == 0;
        }
        var past = kind == Choice.Never ? _s.M.History.Select(Key).ToHashSet() : new(); bool Heard(Cand c) => past.Contains(c.Key) || M.Songs.TryGetValue(c.Key, out var g) && g.Plays.Count > 0 || _s.M.Plays.ContainsKey(c.Track.Id);
        foreach (var c in all.Values.Where(c => kind switch { Choice.Known => c.New, Choice.New => !c.New, Choice.Never => Heard(c), Choice.Surprise => !c.New || artists.GetValueOrDefault(c.Lead) > 0, _ => false }).ToList()) all.Remove(c.Key);

        var list = new List<Track>(); var leads = tail.TakeLast(9).Select(Lead).ToList(); double share = kind == Choice.Mix ? .1 + .4 * d : 0, debt = _rng.NextDouble();
        while (list.Count < count && all.Count > 0)
        {
            debt += share; bool wantNew = debt >= 1; if (wantNew) debt -= 1; Cand? c = null;
            // On assouplit dans l'ordre : part de découvertes, limite par artiste, puis titres déjà montrés sans succès.
            for (int relax = 0; relax < 5 && c == null; relax++)
            {
                bool Artist(Cand x) => relax >= 3 || (relax == 2 ? leads.Count == 0 || leads[^1] != x.Lead : (leads.Count == 0 || leads[^1] != x.Lead) && leads.TakeLast(9).Count(l => l == x.Lead) < 2);
                var ok = all.Values.Where(x => !Resting(x.Key) && x.Score > -15 && Artist(x) && (relax > 3 || !Overseen(x.Key)) && (relax > 0 || kind != Choice.Mix || x.New == wantNew)).ToList(); if (ok.Count == 0) continue;
                // Un quart des découvertes part vers des artistes inconnus, au hasard, pour sortir de la bulle.
                if (kind == Choice.Surprise) { c = ok[_rng.Next(ok.Count)]; break; }
                if (wantNew && relax == 0 && _rng.NextDouble() < .25 && ok.Where(x => x.Far).ToList() is { Count: > 0 } far) { c = far[_rng.Next(far.Count)]; break; }
                var top = ok.OrderByDescending(x => x.Score).Take(20).ToList(); double max = top[0].Score, sum = top.Sum(x => Math.Exp((x.Score - max) / 8)), r = _rng.NextDouble() * sum;
                foreach (var x in top) { c = x; if ((r -= Math.Exp((x.Score - max) / 8)) <= 0) break; }
            }
            // Tout est au repos : en ligne on ira chercher du neuf ; hors ligne on reprend le titre entendu il y a le plus longtemps.
            if (c == null) { if (!offline) break; c = all.Values.Where(x => x.T > -.3).OrderBy(x => x.Last).ThenBy(_ => _rng.Next()).FirstOrDefault() ?? all.Values.OrderBy(x => x.Last).First(); }
            all.Remove(c.Key); leads.Add(c.Lead); var copy = c.Track.Copy(); copy.Auto = true; copy.Fresh = c.New; list.Add(copy);
        }
        return list;
    }

    // ---- radios ----

    readonly Dictionary<string, Task<List<Track>>> _running = new();
    /// <summary>Radio d'un titre, gardée une semaine pour ménager YouTube.</summary>
    public async Task<List<Track>> Around(Track seed)
    {
        if (Radios.TryGetValue(seed.Id, out var r) && (Now() - r.At).TotalDays < CacheDays) return r.Tracks;
        if (Offline()) return r?.Tracks ?? new();
        if (!_running.TryGetValue(seed.Id, out var job)) _running[seed.Id] = job = _radio(seed.Id); int age = _age;
        try
        {
            var l = await job; if (age != _age) return l; if (l.Count == 0) return r?.Tracks ?? l;
            Radios[seed.Id] = new Near { At = Now(), Seed = seed, Tracks = l.Where(t => t.Id != seed.Id).ToList() };
            while (Radios.Count > 60) Radios.Remove(Radios.MinBy(x => x.Value.At).Key);
            Write(RadiosFile, Radios); return Radios[seed.Id].Tracks;
        }
        catch when (r != null) { return r.Tracks; }
        finally { if (_running.GetValueOrDefault(seed.Id) == job) _running.Remove(seed.Id); }
    }

    /// <summary>Quelques titres pour prolonger la file sans changer d'ambiance.</summary>
    public async Task<List<Track>> Continue(IReadOnlyList<Track> queue, int count)
    {
        var got = new List<Track>(); if (queue.Count == 0) return got;
        // Peu de titres téléchargés : on éloigne les reprises autant que possible, mais la musique ne s'arrête pas.
        if (Offline()) { foreach (int back in new[] { 30, 15, 10, 6, 3, 1, 0 }) if ((got = Pick(count, null, queue.TakeLast(back))).Count > 0) return got; return got; }
        // Le point de départ reste un titre choisi par l'utilisateur, ou un titre proposé qui lui a plu : on ne dérive pas de radio en radio.
        var likes = Likes(); var seeds = new List<Track>(); if (queue.LastOrDefault(t => !t.Auto) is { } own) seeds.Add(own);
        seeds.AddRange(queue.TakeLast(25).Where(t => t.Auto && likes.GetValueOrDefault(Key(t)) > .1).OrderBy(_ => _rng.Next()).Take(2)); if (seeds.Count > 1 && _rng.NextDouble() < .4) (seeds[0], seeds[1]) = (seeds[1], seeds[0]);
        seeds.Add(queue[^1]); Exception? fail = null; int age = _age;
        foreach (var s in seeds.DistinctBy(t => t.Id).Take(3))
        {
            try { var near = await Around(s); if (age == _age || !s.Auto) got.AddRange(Pick(count - got.Count, near, queue.TakeLast(60).Concat(got))); } catch (Exception e) { fail = e; }
            if (got.Count >= count || age != _age) break; // « Oublier » a été demandé : les anciens goûts ne servent plus
        }
        if (got.Count == 0) got = Pick(count, null, queue.TakeLast(60)); // YouTube ne répond pas : on puise dans ce qu'on connaît
        if (got.Count == 0 && fail != null) throw fail; return got;
    }

    /// <summary>Autre sélection que le mélange habituel ; elle reste la même six heures, ou jusqu'à « Renouveler ».</summary>
    public async Task<List<Track>> Select(Choice kind, bool force = false)
    {
        if (kind == Choice.Mix) { await Refresh(force); return M.Mix; }
        var o = M.Others.GetValueOrDefault(kind); if (o != null && !force && (Now() - o.At).TotalHours < 6 && o.Tracks.Count(t => Usable(t) && !Resting(Key(t))) >= 8) { o.Tracks.RemoveAll(t => Resting(Key(t))); return o.Tracks; }
        if (!Offline() && Radios.Count < 3) await Refresh(); if (o?.Seen == true) Passed(o.Tracks, o.At);
        var l = Pick(30, null, force ? o?.Tracks : null, kind); if (l.Count < 8) l = Pick(30, null, null, kind); M.Others[kind] = new() { Tracks = l, At = Now() }; Save(); return l;
    }

    Task? _mixing;
    /// <summary>Prépare « Pour toi » : au plus six radios par jour, puis un nouveau choix toutes les six heures ou à la demande.</summary>
    public Task Refresh(bool force = false) => _mixing is { IsCompleted: false } ? _mixing : _mixing = Mix(force);
    async Task Mix(bool force)
    {
        int age = _age;
        if (!force && (Now() - M.MixAt).TotalHours < 6 && M.Mix.Count(Usable) >= 10)
        {
            // Ce qui vient d'être entendu ou passé laisse la place à autre chose, sans rien redemander à YouTube.
            if (M.Mix.RemoveAll(t => Resting(Key(t))) > 0) { M.Mix.AddRange(Pick(30 - M.Mix.Count, null, M.Mix)); M.MixNew = M.Mix.Count(t => t.Fresh); Save(); MixChanged?.Invoke(); }
            return;
        }
        if (M.Day != Now().Date) { M.Day = Now().Date; M.Fetched = 0; }
        if (!Offline())
            foreach (var s in Seeds(DailyRadios - M.Fetched))
            {
                M.Fetched++; try { await Around(s); } catch (Exception e) { Log.Write("Radio pour toi", e); if (age != _age) return; break; }
                if (age != _age) return;
            }
        if (M.MixSeen) Passed(M.Mix, M.MixAt); M.MixSeen = false;
        var mix = Pick(30, null, force ? M.Mix.Take(30) : null); if (mix.Count < 10) mix = Pick(30);
        M.Mix = mix; M.MixNew = mix.Count(t => t.Fresh); M.MixAt = Now(); Save(); MixChanged?.Invoke();
    }

    /// <summary>Deux valeurs sûres, deux coups de cœur récents, un favori oublié et un au hasard, d'artistes différents.</summary>
    List<Track> Seeds(int n)
    {
        if (n <= 0) return new(); var likes = Likes(); var known = new Dictionary<string, Track>();
        foreach (var t in _s.M.Liked.Concat(_s.M.Playlists.SelectMany(p => p.Tracks)).Concat(M.Songs.Values.Select(g => g.Track))) known.TryAdd(Key(t), t);
        var l = known.Where(x => likes.GetValueOrDefault(x.Key) > 0 && !(Radios.TryGetValue(x.Value.Id, out var r) && (Now() - r.At).TotalDays < CacheDays)).Select(x => (t: x.Value, v: likes[x.Key], last: M.Songs.TryGetValue(x.Key, out var g) && g.Plays.Count > 0 ? g.Plays[^1] : default)).ToList();
        var o = new List<Track>(); var who = new HashSet<string>(); int fresh = Radios.Values.Count(r => (Now() - r.At).TotalDays < 1); n = Math.Min(n, Math.Max(0, DailyRadios - fresh));
        void Take(IEnumerable<(Track t, double v, DateTime last)> from, int k) { foreach (var (t, _, _) in from) { if (k == 0 || o.Count >= n) return; if (o.Contains(t) || !who.Add(Lead(t))) continue; o.Add(t); k--; } }
        Take(l.OrderByDescending(x => x.v), 2); Take(l.Where(x => x.v > .05).OrderByDescending(x => x.last), 2); Take(l.Where(x => x.v > .4).OrderBy(x => x.last), 1); Take(l.OrderBy(_ => _rng.Next()), n); return o;
    }
}
