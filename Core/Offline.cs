using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using Windows.Networking.Connectivity;

namespace Hibiki.Core;

public enum Saved { No, Waiting, Loading, Yes, Failed }

/// <summary>
/// Musique hors ligne. On retient ce que l'utilisateur veut garder (titres, playlists, albums) ;
/// les fichiers sont ensuite téléchargés ou rendus au cache pour correspondre. À utiliser depuis le fil de l'interface.
/// </summary>
public sealed class Offline
{
    public const string Liked = "liked";
    readonly Store _s; readonly StreamCache _c; readonly Dispatcher _ui;
    readonly Dictionary<string, Saved> _state = new(); readonly LinkedList<Track> _queue = new();
    HashSet<string> _last = new(); int _busy, _done, _total; bool _started;
    public bool Connected { get; private set; } = Internet();
    /// <summary>Vrai si on ne doit compter que sur les fichiers présents.</summary>
    public bool Active => _s.Settings.OfflineMode || !Connected;
    /// <summary>Faux quand il vaut mieux attendre le Wi-Fi (téléphone).</summary>
    public Func<bool> MayFetch { get; set; } = () => true;
    public void Resume() { Pump(); Changed?.Invoke(); }
    public event Action? Changed;
    /// <summary>La connexion ou le mode hors ligne vient de changer.</summary>
    public event Action? ModeChanged;
    public event Action<string>? Notice;

    public Offline(Store s, StreamCache c, Dispatcher ui)
    {
        _s = s; _c = c; _ui = ui;
        foreach (var f in Directory.EnumerateFiles(c.OfflineDir, "*.webm")) _state[Path.GetFileNameWithoutExtension(f)] = Saved.Yes;
        NetworkInformation.NetworkStatusChanged += _ => ui.BeginInvoke(() => _ = Probe());
        s.Changed += Sync;
    }

    /// <summary>Vrai accès internet : une carte virtuelle (VPN, Tailscale) ne suffit pas.</summary>
    static bool Internet()
    {
        try { return NetworkInformation.GetInternetConnectionProfile()?.GetNetworkConnectivityLevel() is NetworkConnectivityLevel.InternetAccess or NetworkConnectivityLevel.ConstrainedInternetAccess; }
        catch (Exception e) { Log.Write("État du réseau", e); return true; }
    }

    /// <summary>Windows se trompe parfois : avant de se dire hors ligne, on essaie vraiment de joindre YouTube.</summary>
    public async Task Probe()
    {
        bool on = Internet();
        if (!on) try { using var r = await YtMusic.Http.GetAsync("https://music.youtube.com/generate_204"); on = true; } catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException) { }
        if (on == Connected) return;
        Connected = on; ModeChanged?.Invoke(); if (on) Retry();
    }

    public void Start() { _started = true; Sync(); if (!Connected) _ = Probe(); }
    public void SetMode(bool on) { _s.Settings.OfflineMode = on; _s.Save(); ModeChanged?.Invoke(); if (!on) Retry(); }

    public IEnumerable<Track> Wanted()
    {
        IEnumerable<Track> all = _s.M.OfflineSingles;
        if (_s.M.Synced.Contains(Liked)) all = all.Concat(_s.M.Liked);
        all = all.Concat(_s.M.Playlists.Where(p => _s.M.Synced.Contains(p.Id)).SelectMany(p => p.Tracks)).Concat(_s.M.OfflinePages.SelectMany(p => p.Tracks));
        return all.DistinctBy(t => t.Id);
    }

    public Saved Of(string id) => _state.GetValueOrDefault(id);
    public bool IsSynced(string key) => _s.M.Synced.Contains(key) || _s.M.OfflinePages.Any(p => p.Card.Id == key);
    /// <summary>Part des titres déjà présents, entre 0 et 1.</summary>
    public double Progress(IReadOnlyCollection<Track> l) => l.Count == 0 ? 0 : l.Count(t => Of(t.Id) == Saved.Yes) / (double)l.Count;
    public (int done, int total) Batch => (_done, _total);
    public bool Working => _busy > 0 || _queue.Count > 0;
    public int FailedCount => Wanted().Count(t => Of(t.Id) == Saved.Failed);

    public void Toggle(Track t)
    {
        if (_s.M.OfflineSingles.RemoveAll(x => x.Id == t.Id) > 0)
        {
            _s.Save(true);
            Notice?.Invoke(Wanted().Any(x => x.Id == t.Id) ? "Toujours hors ligne : ce titre fait partie d'une playlist téléchargée" : "Téléchargement supprimé");
            return;
        }
        if (Of(t.Id) == Saved.Yes) { Notice?.Invoke("Déjà hors ligne grâce à une playlist ou un album téléchargé"); return; }
        _s.M.OfflineSingles.Insert(0, t.Mine()); _state.Remove(t.Id); _s.Save(true);
    }
    public bool IsSingle(string id) => _s.M.OfflineSingles.Any(t => t.Id == id);

    public void ToggleList(string key) { if (!_s.M.Synced.Remove(key)) _s.M.Synced.Add(key); _s.Save(true); }

    public void TogglePage(Card card, PageData d)
    {
        if (_s.M.OfflinePages.RemoveAll(p => p.Card.Id == card.Id) == 0)
            _s.M.OfflinePages.Insert(0, new OfflinePage { Card = new Card { Kind = d.Kind, Id = card.Id, Params = card.Params, Title = d.Title, Subtitle = card.Subtitle.Length > 0 ? card.Subtitle : d.Subtitle, Thumb = d.Thumb }, Subtitle = d.Subtitle, Tracks = d.Tracks.ToList() });
        _s.Save(true);
    }
    public OfflinePage? Page(string id) => _s.M.OfflinePages.FirstOrDefault(p => p.Card.Id == id);

    public void Retry() { foreach (var k in _state.Where(x => x.Value == Saved.Failed).Select(x => x.Key).ToList()) _state.Remove(k); Sync(); }

    void Sync()
    {
        if (!_started) return;
        var wanted = Wanted().ToList(); var ids = wanted.Select(t => t.Id).ToHashSet();
        // On ne retire que ce qui vient d'être décoché : jamais de ménage au démarrage, au cas où la bibliothèque serait mal lue.
        foreach (var id in _last.Where(id => !ids.Contains(id))) { _c.Release(id); _state.Remove(id); }
        _last = ids;
        for (var n = _queue.First; n != null;) { var nx = n.Next; if (!ids.Contains(n.Value.Id)) { _queue.Remove(n); _total--; } n = nx; }
        foreach (var t in wanted.Where(t => Of(t.Id) == Saved.No)) { _state[t.Id] = Saved.Waiting; _queue.AddLast(t); _total++; }
        Pump(); Changed?.Invoke();
    }

    void Pump()
    {
        while (_busy < 2 && _queue.Count > 0 && !Active && MayFetch()) { var t = _queue.First!.Value; _queue.RemoveFirst(); _busy++; _ = Fetch(t); }
        if (!Working) _done = _total = 0;
    }

    async Task Fetch(Track t)
    {
        _state[t.Id] = Saved.Loading; Changed?.Invoke(); bool ok = false;
        try
        {
            await _c.Keep(t); ok = true;
            await UI.Images.Keep(t.Thumb);
            try { await Lyrics.Get(t, default); } catch (Exception e) { Log.Write("Paroles hors ligne", e); }
        }
        catch (Exception e) { Log.Write("Téléchargement hors ligne de " + t.Id, e); }
        _busy--; _done++;
        if (!_last.Contains(t.Id)) { _c.Release(t.Id); _state.Remove(t.Id); }
        else if (ok) _state[t.Id] = Saved.Yes;
        else if (Active) { _state[t.Id] = Saved.Waiting; _queue.AddFirst(t); _done--; }
        else _state[t.Id] = Saved.Failed;
        Pump(); Changed?.Invoke();
    }
}
