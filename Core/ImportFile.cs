using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Hibiki.Core;

/// <summary>
/// Lit des playlists dans un fichier : tableau CSV d'un outil d'export, ou données téléchargées depuis son compte Spotify (JSON, ZIP).
/// Contrairement à un lien, un fichier n'est pas limité à 100 titres et contient aussi les titres aimés et les playlists privées.
/// </summary>
public static class ImportFile
{
    const long Max = 60_000_000; const int MaxTracks = 200_000, MaxLists = 1000, MaxCells = 5_000_000;

    public static List<Playlist> Read(string name, Stream s) => Read(name, s, out _);
    /// <param name="bad">Nombre de fichiers abîmés laissés de côté dans un ZIP.</param>
    public static List<Playlist> Read(string name, Stream s, out int bad)
    {
        bad = 0; var all = new List<Playlist>();
        try
        {
            if (Ext(name) == ".zip")
            {
                using var copy = new MemoryStream(); Copy(s, copy); copy.Position = 0; using var z = new ZipArchive(copy, ZipArchiveMode.Read); long total = 0; int files = 0;
                foreach (var e in z.Entries.Where(e => Ext(e.Name) is ".csv" or ".json").Take(5001)) { if (++files > 5000) throw new InvalidDataException(); using var x = e.Open(); using var m = new MemoryStream(); Copy(x, m); if ((total += m.Length) > Max * 4) throw new InvalidDataException(); try { all.AddRange(Parse(e.Name, Text(m))); } catch (FormatException) { bad++; } }
            }
            else { using var m = new MemoryStream(); Copy(s, m); all.AddRange(Parse(name, Text(m))); }
        }
        catch (InvalidDataException e) { throw new FormatException("Ce fichier est abîmé ou trop gros.", e); }
        all.RemoveAll(l => l.Pending.Count == 0); if (all.Count > MaxLists || all.Sum(l => (long)l.Pending.Count) > MaxTracks) throw new FormatException("Ce fichier contient trop de playlists ou de titres.");
        if (all.Count == 0) throw new FormatException(bad > 0 ? "Les fichiers de cette archive sont abîmés." : "Aucune playlist trouvée dans ce fichier."); return all;
    }

    static string Ext(string n) => Path.GetExtension(n).ToLowerInvariant();
    static void Copy(Stream from, MemoryStream to) { var b = new byte[65536]; int n; while ((n = from.Read(b, 0, b.Length)) > 0) { to.Write(b, 0, n); if (to.Length > Max) throw new InvalidDataException(); } }
    static string Text(MemoryStream m) { m.Position = 0; using var r = new StreamReader(m, Encoding.UTF8, true); return r.ReadToEnd(); }
    static List<Playlist> Parse(string name, string text) => Ext(name) == ".json" ? Json(text) : Csv(Path.GetFileNameWithoutExtension(name), text);

    // ---- CSV ----

    static List<Playlist> Csv(string file, string text)
    {
        var rows = Rows(text); var none = new List<Playlist>(); if (rows.Count < 2) return none; var head = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        int Col(params string[] names) { foreach (var n in names) { int i = head.IndexOf(n); if (i >= 0) return i; } return -1; }
        int title = Col("track name", "trackname", "song name", "song", "title", "titre", "track", "name"), artist = Col("artist name(s)", "artist name", "artistname", "artist names", "artists", "artist", "artiste"), list = Col("playlist name", "playlistname", "playlist"), ms = head.FindIndex(h => h.Contains("duration") && h.Contains("ms"));
        if (title < 0 || artist < 0) return none; var o = new Dictionary<string, Playlist>(); string plain = Nice(file);
        foreach (var r in rows.Skip(1))
        {
            string At(int i) => i >= 0 && i < r.Count ? r[i].Trim() : ""; if (At(title).Length == 0) continue; var n = At(list) is { Length: > 0 } x ? x : plain;
            if (!o.TryGetValue(n, out var l)) { if (o.Count >= MaxLists) throw new InvalidDataException(); } if (l == null) o[n] = l = new Playlist { Name = Short(n) }; l.Pending.Add(new(Short(At(title)), Who(At(artist)), double.TryParse(At(ms), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) && d > 0 ? d / 1000 : 0));
        }
        return o.Values.ToList();
    }
    static string Short(string s) => s.Length <= 200 ? s : s[..(char.IsHighSurrogate(s[199]) ? 199 : 200)];
    static string Nice(string f) { f = f.Replace('_', ' ').Trim(); return Regex.IsMatch(f, "^liked( songs)?$", RegexOptions.IgnoreCase) ? "Titres aimés Spotify" : f.Length == 0 ? "Playlist importée" : f; }
    /// <summary>« A;B » ou « A,B » deviennent « A, B », comme ailleurs dans Hibiki.</summary>
    static string Who(string s) => Short(Regex.Replace(s.Length > 1000 ? s[..1000] : s, @" ?; ?|,(?=\S)", ", "));

    static List<List<string>> Rows(string t)
    {
        int nl = t.IndexOfAny(new[] { '\n', '\r' }), cells = 0; var first = nl < 0 ? t : t[..nl]; char sep = first.Contains('\t') ? '\t' : first.Count(c => c == ';') > first.Count(c => c == ',') ? ';' : ',';
        var rows = new List<List<string>>(); var row = new List<string>(); var b = new StringBuilder(); bool q = false;
        void Cell() { if (++cells > MaxCells) throw new InvalidDataException(); row.Add(b.ToString()); b.Clear(); } void End() { Cell(); if (row.Count > 1 || row[0].Length > 0) rows.Add(row); row = new(); }
        for (int i = 0; i < t.Length; i++)
        {
            char c = t[i]; if (q) { if (c != '"') b.Append(c); else if (i + 1 < t.Length && t[i + 1] == '"') { b.Append('"'); i++; } else q = false; }
            else if (c == '"') q = true; else if (c == sep) Cell(); else if (c == '\n' || (c == '\r' && (i + 1 >= t.Length || t[i + 1] != '\n'))) End(); else if (c != '\r') b.Append(c);
        }
        if (q) throw new FormatException($"Ce fichier CSV est abîmé : un guillemet n'est pas refermé, vers la ligne {rows.Count + 1}."); if (b.Length > 0 || row.Count > 0) End(); return rows;
    }

    // ---- JSON du compte Spotify ----

    static List<Playlist> Json(string text)
    {
        var o = new List<Playlist>(); JsonNode? n; try { n = JsonNode.Parse(text); } catch (JsonException e) { throw new FormatException("Ce fichier JSON est abîmé.", e); } if (n is not JsonObject root) return o;
        if (root["playlists"] is JsonArray lists) foreach (var p in lists.OfType<JsonObject>()) o.Add(List(Str(p, "name") ?? "Playlist importée", p["items"] as JsonArray ?? p["tracks"] as JsonArray));
        else if (root["tracks"] is JsonArray liked) o.Add(List(Str(root, "name") ?? "Titres aimés Spotify", liked)); return o;
    }
    static Playlist List(string name, JsonArray? items)
    {
        var l = new Playlist { Name = Short(name) }; foreach (var i in items?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>())
        {
            var t = i["track"] as JsonObject ?? i; var title = Str(t, "trackName") ?? Str(t, "track") ?? Str(t, "name") ?? Str(t, "title"); if (string.IsNullOrWhiteSpace(title)) continue;
            l.Pending.Add(new(Short(title), Who(Str(t, "artistName") ?? Str(t, "artist") ?? ""), 0));
        }
        return l;
    }
    static string? Str(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
