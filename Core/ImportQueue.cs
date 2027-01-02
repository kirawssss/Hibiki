using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Hibiki.Core;

/// <summary>
/// Cherche les titres des playlists importées, une playlist après l'autre. Un seul travail pour toute l'appli, même si l'écran est recréé ;
/// ce qui arrive pendant ce temps passe à la suite. À utiliser depuis le fil de l'interface.
/// </summary>
public sealed class ImportQueue
{
    readonly Store _store; readonly List<Playlist> _first = new();
    public ImportQueue(Store store) => _store = store;
    public bool Busy { get; private set; }
    public event Action? Step; public event Action<string>? Notice;
    public Func<Wanted, CancellationToken, Task<Track?>>? Find { get; set; }

    /// <summary>Met des playlists à la suite, dans l'ordre d'arrivée.</summary>
    public Task Add(IEnumerable<Playlist> lists) { _first.AddRange(lists.Where(l => l.Pending.Count > 0)); return Run(); }

    /// <param name="first">Playlist à faire d'abord ; les autres playlists en attente suivent.</param>
    public async Task Run(Playlist? first = null)
    {
        if (first != null) { _first.Remove(first); _first.Insert(0, first); } if (Busy) return; Busy = true; string? last = null;
        try
        {
            while (Next() is { } l)
            {
                int n = 0; _store.Save(true); using var ct = new CancellationTokenSource();
                try { await Importer.Fill(l, () => { if (!_store.M.Playlists.Contains(l)) ct.Cancel(); else if (++n % 4 == 0) _store.Save(true); else Step?.Invoke(); }, ct.Token, Find); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { continue; }
                catch (Exception e)
                {
                    if (e is not YtMusic.BusyException) Log.Write("Import", e); int left = _store.M.Playlists.Sum(p => p.Pending.Count);
                    last = (e is YtMusic.BusyException ? "YouTube limite les recherches pour l'instant." : "Import interrompu.") + $" Il reste {left} titre{(left > 1 ? "s" : "")} : tu pourras reprendre depuis la playlist."; break;
                }
                last = $"« {l.Name} » : {l.Tracks.Count} titres importés" + (l.Missing.Count > 0 ? $", {l.Missing.Count} introuvables" : ""); if (_store.M.Playlists.Any(p => p.Pending.Count > 0)) Notice?.Invoke(last);
            }
        }
        finally { Busy = false; _first.Clear(); _store.Save(true); }
        if (last != null) Notice?.Invoke(last);
    }
    Playlist? Next() { var all = _store.M.Playlists; _first.RemoveAll(l => l.Pending.Count == 0 || !all.Contains(l)); return _first.FirstOrDefault() ?? all.FirstOrDefault(l => l.Pending.Count > 0); }
}
