using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Hibiki.Core;

public sealed record LyricLine(double Time, string Text);
public sealed record LyricSheet(bool Synced, List<LyricLine> Lines);

/// <summary>Paroles synchronisées, fournies par LRCLIB (gratuit, sans compte).</summary>
public static class Lyrics
{
    static readonly Dictionary<string, LyricSheet?> Memo = new();

    public static async Task<LyricSheet?> Get(Track t, CancellationToken ct)
    {
        lock (Memo) if (Memo.TryGetValue(t.Id, out var hit)) return hit;
        var file = Path.Combine(Store.Dir, "paroles", t.Id + ".json");
        try { if (File.Exists(file)) { var kept = JsonSerializer.Deserialize<LyricSheet>(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false)); lock (Memo) Memo[t.Id] = kept; return kept; } }
        catch (Exception e) when (e is JsonException or IOException) { Log.Write("Paroles gardées", e); }
        if (YtMusic.Blocked()) throw new HttpRequestException("Mode hors ligne");
        var title = Regex.Replace(t.Title, @"\s*[\(\[][^\)\]]*(official|video|clip|audio|lyric|remaster|visualizer|feat|ft\.)[^\)\]]*[\)\]]", "", RegexOptions.IgnoreCase).Trim();
        var artist = Regex.Split(t.Artist, @",| et | & | feat").First().Trim();
        var url = $"https://lrclib.net/api/search?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", "Hibiki/1.0");
        using var res = await YtMusic.Http.SendAsync(req, ct).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();
        var arr = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false)) as JsonArray ?? new();
        LyricSheet? best = null; double bestScore = double.MaxValue;
        foreach (var x in arr)
        {
            double d = (double?)x?["duration"] ?? 0;
            var gap = t.Seconds > 0 ? Math.Abs(d - t.Seconds) : 0;
            var synced = (string?)x?["syncedLyrics"]; var plain = (string?)x?["plainLyrics"];
            // Des paroles synchronisées pour une autre version du morceau défileraient en décalé.
            bool useSync = !string.IsNullOrWhiteSpace(synced) && gap <= 4;
            if (!useSync && string.IsNullOrWhiteSpace(plain)) continue;
            double score = gap + (useSync ? 0 : 1000);
            if (score >= bestScore) continue;
            bestScore = score;
            best = useSync ? Parse(synced!) : new LyricSheet(false, plain!.Split('\n').Select(l => new LyricLine(0, l.Trim())).ToList());
        }
        lock (Memo) Memo[t.Id] = best;
        if (best != null) try { Directory.CreateDirectory(Path.GetDirectoryName(file)!); await File.WriteAllTextAsync(file, JsonSerializer.Serialize(best), ct).ConfigureAwait(false); } catch (IOException e) { Log.Write("Paroles", e); }
        return best;
    }

    public static LyricSheet Parse(string lrc)
    {
        var lines = new List<LyricLine>();
        foreach (var l in lrc.Split('\n'))
        {
            var tags = Regex.Matches(l, @"\[(\d+):(\d+(?:\.\d+)?)\]");
            if (tags.Count == 0) continue;
            var text = l[(tags[^1].Index + tags[^1].Length)..].Trim();
            foreach (Match m in tags)
                lines.Add(new(int.Parse(m.Groups[1].Value) * 60 + double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), text.Length == 0 ? "♪" : text));
        }
        return new(true, lines.OrderBy(l => l.Time).ToList());
    }
}
