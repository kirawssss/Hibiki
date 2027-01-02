using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Hibiki.Core;

/// <summary>Copie une playlist publique (Spotify, YouTube, YouTube Music) à partir de son lien.</summary>
public static class Importer
{
    public static (string kind, string id)? Spotify(string s)
    {
        var m = Regex.Match(s.Trim(), @"^(?:https?://open\.spotify\.com/(?:intl-[a-z-]+/)?|spotify:)(playlist|album)[/:]([A-Za-z0-9]{22})");
        return m.Success ? (m.Groups[1].Value, m.Groups[2].Value) : null;
    }

    /// <summary>Sépare les liens collés ensemble, un par ligne ou à la suite.</summary>
    public static List<string> Links(string text) => text.Split(new[] { '\n', '\r', ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();

    /// <summary>Lit la liste. Les titres YouTube sont prêts tout de suite ; ceux de Spotify restent à chercher avec <see cref="Fill"/>.</summary>
    public static async Task<Playlist> Read(string link, CancellationToken ct = default)
    {
        if (Spotify(link) is { } sp) return await FromSpotify(sp.kind, sp.id, ct).ConfigureAwait(false);
        var (_, list) = YtMusic.ParseLink(link);
        if (list == null || list.StartsWith("RD")) throw new FormatException("Ce lien n'est pas une playlist Spotify ou YouTube.");
        var d = await YtMusic.Open(new Card { Kind = CardKind.Playlist, Id = "VL" + list, Title = "Playlist importée" }, ct).ConfigureAwait(false);
        if (d.Partial) throw new HttpRequestException("Playlist reçue en partie"); // mieux vaut recommencer que perdre des titres sans le dire
        if (d.Tracks.Count == 0) throw new FormatException("Cette playlist est vide ou privée.");
        return new Playlist { Name = d.Title, Tracks = d.Tracks };
    }

    public static TimeSpan Pace { get; set; } = TimeSpan.FromSeconds(1.5);

    /// <summary>
    /// Cherche les titres restants un par un, sans se presser pour ne pas faire bloquer la recherche.
    /// En cas d'arrêt (limite de YouTube, coupure), ce qui reste est gardé dans la playlist. À appeler depuis le fil de l'interface.
    /// </summary>
    public static async Task Fill(Playlist l, Action step, CancellationToken ct = default, Func<Wanted, CancellationToken, Task<Track?>>? find = null)
    {
        while (l.Pending.Count > 0)
        {
            var w = l.Pending[0]; var pause = Task.Delay(Pace, ct);
            Track? t; try { t = await (find ?? ((x, c) => Match(x.Title, x.Artist, x.Seconds, null, c)))(w, ct); }
            catch (ArgumentException e) { Log.Write("Titre illisible", e); t = null; } // un titre abîmé ne bloque pas les suivants
            if (!l.Pending.Remove(w)) continue;
            if (t == null) l.Missing.Add($"{w.Title} ({w.Artist})"); else if (l.Tracks.All(x => x.Id != t.Id)) l.Tracks.Add(t);
            step(); if (l.Pending.Count > 0) await pause;
        }
    }

    static async Task<Playlist> FromSpotify(string kind, string id, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://open.spotify.com/embed/{kind}/{id}");
        req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0");
        using var res = await YtMusic.Http.SendAsync(req, ct).ConfigureAwait(false);
        if (res.StatusCode == System.Net.HttpStatusCode.NotFound) throw new FormatException("Playlist introuvable. Elle est peut-être privée.");
        res.EnsureSuccessStatusCode();
        var m = Regex.Match(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false), @"<script id=""__NEXT_DATA__""[^>]*>(.*?)</script>", RegexOptions.Singleline);
        var e = m.Success ? JsonNode.Parse(m.Groups[1].Value)?["props"]?["pageProps"]?["state"]?["data"]?["entity"] : null;
        if (e?["trackList"] is not JsonArray list || list.Count == 0) throw new FormatException("Playlist vide, privée ou illisible.");
        return new Playlist
        {
            Name = (string?)e["name"] ?? (string?)e["title"] ?? "Playlist importée",
            Pending = list.Select(x => new Wanted((string?)x?["title"] ?? "", ((string?)x?["subtitle"] ?? "").Replace('\u00a0', ' '), ((double?)x?["duration"] ?? 0) / 1000)).Where(x => x.Title.Length > 0).ToList()
        };
    }

    /// <summary>Cherche le même morceau dans le catalogue ; rien plutôt qu'un mauvais titre.</summary>
    public static async Task<Track?> Match(string title, string artist, double seconds, string? not, CancellationToken ct = default)
    {
        var first = Regex.Split(artist, @", | et | & ").First();
        var (tracks, _) = await YtMusic.Search($"{title} {first}", YtMusic.Songs, ct).ConfigureAwait(false);
        string a = Plain(title), who = Plain(first); Track? best = null; double top = 0;
        foreach (var t in tracks.Where(t => t.Id != not).Take(10))
        {
            string b = Plain(t.Title); if (b.Length == 0 || a.Length == 0) continue;
            double same = a == b ? 1 : a.Contains(b) || b.Contains(a) ? .75 : Words(a, b), artistOk = who.Length == 0 || Plain(t.Artist).Contains(who) || who.Contains(Plain(t.Artist)) ? 1 : 0;
            double gap = seconds > 0 && t.Seconds > 0 ? Math.Abs(t.Seconds - seconds) : 2, score = same * 2 + artistOk * 1.5 - Math.Min(gap, 40) / 20;
            if (same < .5 || (artistOk == 0 && (same < 1 || gap > 4))) continue;
            if (score > top) { top = score; best = t; }
        }
        return best;
    }
    static double Words(string a, string b) { var x = a.Split(' ').ToHashSet(); var y = b.Split(' ').ToHashSet(); return x.Intersect(y).Count() / (double)Math.Max(x.Count, y.Count); }
    public static string Plain(string s)
    {
        s = Regex.Replace(s.ToLowerInvariant(), @"\s*[\(\[](feat|ft|with|avec|from)[^\)\]]*[\)\]]|\s+(feat|ft)\.? .*$| - (\d{4} )?(remaster|from ).*$", "");
        var o = new StringBuilder(); foreach (var c in s.Normalize(NormalizationForm.FormD)) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) o.Append(char.IsLetterOrDigit(c) ? c : ' ');
        return Regex.Replace(o.ToString(), @"\s+", " ").Trim();
    }
}
