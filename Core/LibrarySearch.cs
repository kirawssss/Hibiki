using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Hibiki.Core;

/// <summary>Recherche locale sur le fil de l'interface. L'index attend la première frappe pour se reconstruire.</summary>
public sealed class LibrarySearch
{
    public sealed record Result(List<Track> Tracks, List<Playlist> Lists, List<Card> Saved, List<(string Name, string? Id, string? Thumb, int Count)> Artists);

    readonly Store _store;
    readonly Func<IEnumerable<Track>>? _more;
    bool _dirty = true;
    readonly record struct Row<T>(T Item, string Title, string Artist, string Words, bool Liked = false, int Plays = 0);
    readonly List<Row<Track>> _tracks = new();
    readonly List<Row<Playlist>> _lists = new();
    readonly List<Row<Card>> _saved = new();
    readonly List<Row<(string Name, string? Id, string? Thumb, int Count)>> _artists = new();

    public LibrarySearch(Store store, Func<IEnumerable<Track>>? more = null) { _store = store; _more = more; }
    public void Dirty() => _dirty = true;

    // On garde tous les mots, y compris ceux d'un « feat. » ou d'une version live.
    static string Plain(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var b = new StringBuilder(s.Length); bool space = false;
        foreach (var r in (Ascii.IsValid(s) ? s : s.Normalize(NormalizationForm.FormD)).EnumerateRunes())
        {
            if (!Rune.IsLetterOrDigit(r))
            {
                if (Rune.GetUnicodeCategory(r) != UnicodeCategory.NonSpacingMark) space = b.Length > 0;
                continue;
            }
            if (space) { b.Append(' '); space = false; }
            var c = Rune.ToLowerInvariant(r);
            if (c.Value == 'œ') b.Append("oe"); else if (c.Value == 'æ') b.Append("ae");
            else if (c.IsBmp) b.Append((char)c.Value); else b.Append(c.ToString());
        }
        return b.ToString();
    }

    void Build()
    {
        _tracks.Clear(); _lists.Clear(); _saved.Clear(); _artists.Clear();
        var m = _store.M; var seen = new HashSet<string>();
        var names = new Dictionary<string, string>(); var byId = new Dictionary<string, int>();
        var byName = new Dictionary<string, int>();
        void Add(Track t, bool liked = false)
        {
            if (string.IsNullOrEmpty(t.Id) || !seen.Add(t.Id)) return;
            var title = Plain(t.Title); string name = t.Artist ?? "";
            if (!names.TryGetValue(name, out var artist)) names[name] = artist = Plain(name);
            // L'espace initial fait de chaque début de mot un simple test ordinal.
            _tracks.Add(new(t, title, artist, " " + title + " " + artist + " " + Plain(t.Album), liked, m.Plays.GetValueOrDefault(t.Id)));
            if (artist.Length == 0) return;
            var id = string.IsNullOrEmpty(t.ArtistId) ? null : t.ArtistId;
            int i = id == null ? -1 : byId.GetValueOrDefault(id, -1);
            if (i < 0 && byName.TryGetValue(artist, out int same) && (id == null || _artists[same].Item.Id == null)) i = same;
            if (i < 0)
            {
                i = _artists.Count;
                _artists.Add(new((name, id, t.Thumb, 0), artist, "", " " + artist));
            }
            byName.TryAdd(artist, i); if (id != null) byId[id] = i;
            var row = _artists[i]; var (who, channel, thumb, n) = row.Item;
            _artists[i] = row with { Item = (who, channel ?? id, thumb ?? t.Thumb, n + 1), Plays = n + 1 };
        }
        foreach (var t in m.Liked) Add(t, true);
        foreach (var p in m.Playlists.DistinctBy(x => x.Id))
        {
            var title = Plain(p.Name); _lists.Add(new(p, title, "", " " + title));
            foreach (var t in p.Tracks) Add(t);
        }
        foreach (var t in m.History) Add(t);
        foreach (var t in m.Known.Values) Add(t);
        foreach (var t in m.OfflineSingles) Add(t);
        foreach (var page in m.OfflinePages) foreach (var t in page.Tracks) Add(t);
        if (_more != null) foreach (var t in _more()) Add(t);
        foreach (var c in m.Saved.Concat(m.OfflinePages.Select(p => p.Card)).DistinctBy(c => c.Id))
        {
            if (c.Track != null) Add(c.Track);
            var title = Plain(c.Title); var sub = Plain(c.Subtitle);
            _saved.Add(new(c, title, sub, " " + title + " " + sub));
        }
        _dirty = false;
    }

    // Une lettre en trop, oubliée, remplacée, ou deux lettres voisines inversées.
    static bool Close(ReadOnlySpan<char> word, ReadOnlySpan<char> q)
    {
        if (word.Length < q.Length - 1) return false;
        if (word[0] != q[0] && word[1] != q[0] && word[0] != q[1] && word[1] != q[1]) return false;
        int i = 0; while (i < q.Length && i < word.Length && word[i] == q[i]) i++;
        if (i == q.Length) return true;
        word = word[i..]; q = q[i..];
        return word.StartsWith(q[1..]) || (word.Length > 0 && (word[1..].StartsWith(q[1..]) || word[1..].StartsWith(q))) ||
            (word.Length > 1 && q.Length > 1 && word[0] == q[1] && word[1] == q[0] && word[2..].StartsWith(q[2..]));
    }

    static bool Near(ReadOnlySpan<char> words, ReadOnlySpan<char> q)
    {
        while (!words.IsEmpty)
        {
            int i = words.IndexOf(' '); if (i < 0) return Close(words, q);
            if (Close(words[..i], q)) return true;
            words = words[(i + 1)..];
        }
        return false;
    }

    public Result Find(string query, int tracks = 6, int lists = 4, int artists = 2)
    {
        var q = Plain(query); if (q.Length == 0) return new(new(), new(), new(), new());
        if (_dirty) Build();
        var words = q.Split(' ').Distinct().OrderByDescending(w => w.Length).Select(w => " " + w).ToArray();
        bool fuzzy = false;
        bool Matches(string text)
        {
            bool left = fuzzy;
            foreach (var w in words)
            {
                if (text.Contains(w, StringComparison.Ordinal)) continue;
                if (!left || w.Length <= 5 || !Near(text.AsSpan(1), w.AsSpan(1))) return false;
                left = false;
            }
            return true;
        }
        List<T> Best<T>(List<Row<T>> rows, int limit)
        {
            if (limit <= 0 || rows.Count == 0) return new();
            // Seuls les quelques résultats à afficher passent dans la file.
            var top = new PriorityQueue<T, (int, bool, int, int)>();
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i]; if (!Matches(r.Words)) continue;
                int rank = r.Title.StartsWith(q, StringComparison.Ordinal) ? 2 : r.Artist.StartsWith(q, StringComparison.Ordinal) ? 1 : 0;
                var score = (rank, r.Liked, r.Plays, -i);
                if (top.Count < limit) top.Enqueue(r.Item, score); else top.EnqueueDequeue(r.Item, score);
            }
            var result = new List<T>(top.Count); while (top.Count > 0) result.Add(top.Dequeue());
            result.Reverse(); return result;
        }
        Result Search() => new(Best(_tracks, tracks), Best(_lists, lists), Best(_saved, lists), Best(_artists, artists));
        var exact = Search();
        if (words[0].Length <= 5 || exact.Tracks.Count + exact.Lists.Count + exact.Saved.Count + exact.Artists.Count != 0) return exact;
        fuzzy = true; return Search();
    }
}
