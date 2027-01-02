using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hibiki.Audio;

namespace Hibiki.Core;

public static class Transfer
{
    public const string Extension = ".hibiki";
    const string Library = "bibliotheque.json", Folder = "couvertures";
    const int MaxJson = 60_000_000, MaxCover = 8_000_000, MaxTotal = 200_000_000, MaxEntries = 2000, MaxTracks = 200_000;

    public sealed class Bundle
    {
        [JsonRequired] public int Format { get; set; } = 1;
        public DateTime Made { get; set; }
        public List<Track> Liked { get; set; } = new();
        public List<Playlist> Playlists { get; set; } = new();
        public List<Card> Saved { get; set; } = new();
        public List<Track> History { get; set; } = new();
        public Dictionary<string, int> Plays { get; set; } = new();
        public Dictionary<string, Track> Known { get; set; } = new();
        public Dictionary<string, Touch> Touches { get; set; } = new();
        public SoundSettings? Sound { get; set; }
        public Taste.Model? Tastes { get; set; }
    }

    // Liste explicite : un nouveau réglage propre à l'appareil ne doit jamais partir par accident.
    public sealed class SoundSettings
    {
        public double[] Eq { get; set; } = new double[10];
        public double BassBoost { get; set; }
        public int BassStyle { get; set; }
        public double Speed { get; set; } = 1;
        public double Reverb { get; set; }
        public double Crossfade { get; set; } = 6;
        public bool Normalize { get; set; } = true;
        public bool Dj { get; set; }
        public int DjWhere { get; set; } = 1;
        public int DjMoves { get; set; } = (int)Moves.All;
        public List<FxPreset> FxPresets { get; set; } = new();
    }

    public sealed record Summary(int Playlists, int Updated, int Tracks, int Liked, int Saved, bool Sound, bool Tastes);

    static FormatException Large() => new("Ce fichier Hibiki est trop gros.");
    static FormatException Broken() => new("Ce fichier est abîmé ou n'est pas un fichier Hibiki.");
    static void Version(int format)
    {
        if (format > 1) throw new FormatException("Ce fichier est plus récent. Mets Hibiki à jour pour l'ouvrir.");
        if (format != 1) throw Broken();
    }

    static bool Token(string? s, int max) => s is { Length: > 0 } && s.Length <= max && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    static bool Video(string? s) => s?.Length == 11 && Token(s, 11);
    static bool Cover(string? s)
    {
        if (s == null || s.Length > 128) return false;
        int dot = s.IndexOf('.');
        if (dot <= 0 || !Token(s[..dot], 123) || s[dot..].ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".webp")) return false;
        string stem = s[..dot].ToUpperInvariant();
        return stem is not ("NUL" or "CON" or "PRN" or "AUX") && !(stem.Length == 4 && (stem[..3] is "COM" or "LPT") && char.IsAsciiDigit(stem[3]));
    }

    static string Short(string? s, int max = 200)
    {
        if (s == null) return "";
        if (s.Length <= max) return s;
        int i = 0;
        while (i < max) { int n = StringInfo.GetNextTextElementLength(s, i); if (i + n > max) break; i += n; }
        return s[..i];
    }

    static string? Thumb(string? s) => s is { Length: <= 2048 } && Uri.TryCreate(s, UriKind.Absolute, out var u) &&
        u.Scheme == "https" && u.UserInfo.Length == 0 ? s : null;
    static double Bound(double x, double lo, double hi, double fallback = 0) => double.IsFinite(x) ? Math.Clamp(x, lo, hi) : fallback;
    static double[] Eq(double[]? a)
    {
        var eq = new double[10]; if (a != null) for (int i = 0; i < Math.Min(a.Length, 10); i++) eq[i] = Bound(a[i], -12, 12);
        return eq;
    }
    static int Style(int n) => Math.Clamp(n, 0, Fx.Styles.Count - 1);
    static SoundSettings CleanSound(SoundSettings a) => new()
    {
        Eq = Eq(a.Eq), BassBoost = Bound(a.BassBoost, 0, Fx.MaxBass), BassStyle = Style(a.BassStyle),
        Speed = Bound(a.Speed, Fx.MinSpeed, Fx.MaxSpeed, 1), Reverb = Bound(a.Reverb, 0, 1),
        Crossfade = Bound(a.Crossfade, 0, 12), Normalize = a.Normalize, Dj = a.Dj,
        DjWhere = Math.Clamp(a.DjWhere, 0, 2), DjMoves = a.DjMoves & (int)Moves.All,
        FxPresets = (a.FxPresets ?? new()).Where(p => !string.IsNullOrWhiteSpace(p?.Name)).Select(p => new FxPreset
        {
            Name = Short(p.Name.Trim()), Bass = Bound(p.Bass, 0, Fx.MaxBass), Style = Style(p.Style),
            Speed = Bound(p.Speed, Fx.MinSpeed, Fx.MaxSpeed, 1), Reverb = Bound(p.Reverb, 0, 1), Eq = p.Eq == null ? null : Eq(p.Eq)
        }).DistinctBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList()
    };

    static Track Song(Track t) => new()
    {
        Id = t.Id, Title = Short(t.Title), Artist = Short(t.Artist), ArtistId = Token(t.ArtistId, 256) ? t.ArtistId : null,
        Album = t.Album == null ? null : Short(t.Album), AlbumId = Token(t.AlbumId, 256) ? t.AlbumId : null,
        Seconds = Math.Clamp(t.Seconds, 0, 86400), Thumb = Thumb(t.Thumb)
    };

    static List<Track> Songs(List<Track>? tracks) => (tracks ?? new()).Where(t => Video(t?.Id)).DistinctBy(t => t.Id).Select(Song).ToList();

    static Taste.Model CleanTastes(Taste.Model a)
    {
        var m = new Taste.Model { Started = a.Started, Mix = Songs(a.Mix), MixAt = a.MixAt, MixNew = Math.Clamp(a.MixNew, 0, 30),
            MixSeen = a.MixSeen, Day = a.Day, Fetched = Math.Clamp(a.Fetched, 0, 6) };
        foreach (var (key, g) in a.Songs ?? new())
        {
            if (g?.Track == null || !Video(g.Track.Id) || string.IsNullOrWhiteSpace(key)) continue;
            var k = Short(key, 500);
            m.Songs.TryAdd(k, new Taste.Song { Key = k, Track = Song(g.Track), At = g.At, Weight = Bound(g.Weight, -12, 15),
                Gain = Bound(g.Gain, 0, 4), GainDay = g.GainDay, Banned = g.Banned, Skipped = g.Skipped,
                Plays = (g.Plays ?? new()).TakeLast(200).ToList(), Shown = Math.Clamp(g.Shown, 0, 30), ShownAt = g.ShownAt });
        }
        foreach (var (key, until) in a.Muted ?? new()) m.Muted.TryAdd(Short(key), until);
        foreach (var (choice, v) in a.Others ?? new()) if (v != null && Enum.IsDefined(choice))
            m.Others[choice] = new Taste.Selection { Tracks = Songs(v.Tracks), At = v.At, Seen = v.Seen };
        return m;
    }

    // Copie indépendante du Store, aussi pour l'export. Les limites portent sur les entrées avant dédoublonnage.
    static Bundle Clean(Bundle a)
    {
        Version(a.Format);
        var lists = a.Playlists ?? new();
        long count = (long)(a.Liked?.Count ?? 0) + (a.History?.Count ?? 0) + (a.Known?.Count ?? 0) + (a.Saved?.Count(c => c?.Track != null) ?? 0)
            + (a.Tastes?.Songs?.Count ?? 0) + (a.Tastes?.Mix?.Count ?? 0) + (a.Tastes?.Others?.Values.Sum(v => (long)(v?.Tracks?.Count ?? 0)) ?? 0);
        foreach (var p in lists) count += (long)(p?.Tracks?.Count ?? 0) + (p?.Pending?.Count ?? 0) + (p?.Missing?.Count ?? 0);
        if (lists.Count > 1000 || count > MaxTracks || a.Plays?.Count > MaxTracks || a.Saved?.Count > MaxTracks || a.Touches?.Count > MaxTracks)
            throw new FormatException("Ce fichier contient trop de playlists ou de titres.");

        var b = new Bundle { Made = a.Made, Liked = Songs(a.Liked), History = Songs(a.History).Take(300).ToList(),
            Sound = a.Sound == null ? null : CleanSound(a.Sound), Tastes = a.Tastes == null ? null : CleanTastes(a.Tastes) };
        foreach (var p in lists)
        {
            if (p == null || !Token(p.Id, 128)) continue;
            b.Playlists.Add(new Playlist { Id = p.Id, Name = Short(p.Name), Note = Short(p.Note, 2000), Cover = Cover(p.Cover) ? p.Cover : null,
                Tracks = Songs(p.Tracks), Pending = (p.Pending ?? new()).Where(w => !string.IsNullOrWhiteSpace(w?.Title))
                    .Select(w => new Wanted(Short(w.Title), Short(w.Artist), Bound(w.Seconds, 0, 86400))).Distinct().ToList(),
                Missing = (p.Missing ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => Short(x, 500)).Distinct().ToList() });
        }
        var seen = new HashSet<string>();
        foreach (var c in a.Saved ?? new())
        {
            if (c == null || !Token(c.Id, 512) || !Enum.IsDefined(c.Kind) || c.Kind == CardKind.Local ||
                (c.Kind == CardKind.Song && !Video(c.Id)) || !seen.Add(c.Id)) continue;
            b.Saved.Add(new Card { Kind = c.Kind, Id = c.Id, Title = Short(c.Title), Subtitle = Short(c.Subtitle),
                Params = c.Params == null ? null : Short(c.Params, 2048), Thumb = Thumb(c.Thumb),
                Track = c.Track != null && Video(c.Track.Id) && (c.Kind != CardKind.Song || c.Id == c.Track.Id) ? Song(c.Track) : null });
        }
        foreach (var (id, n) in a.Plays ?? new()) if (Video(id)) b.Plays[id] = Math.Clamp(n, 0, 1_000_000_000);
        foreach (var (id, t) in a.Known ?? new()) if (Video(id) && t?.Id == id) b.Known[id] = Song(t);
        foreach (var (key, v) in a.Touches ?? new())
        {
            if (v == null || key.Length != 23 || key[11] != '>' || !Video(key[..11]) || !Video(key[12..])) continue;
            if (v.Style == Moves.None || !Enum.IsDefined(v.Style) || v.Style == Moves.All || v.From < 0 || v.To < 0 ||
                v.From > 86400L * TrackData.Rate || v.To > 86400L * TrackData.Rate || v.Beats is < 0 or > 64 ||
                (v.Style is Moves.Mix or Moves.Filter && v.Beats < 1)) continue;
            b.Touches[key] = v with { Extra = v.Extra & (Extra.Loop | Extra.Echo) };
        }
        return b;
    }

    static string CoverDir => Path.Combine(Store.Dir, Folder);
    static bool Link(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    public static void Export(Store s, Taste t, Stream to)
    {
        var m = s.M; var a = s.Settings;
        var b = Clean(new Bundle { Made = DateTime.UtcNow, Liked = m.Liked, Playlists = m.Playlists, Saved = m.Saved, History = m.History,
            Plays = m.Plays, Known = m.Known, Touches = m.Touches, Tastes = t.M, Sound = new SoundSettings
            {
                Eq = a.Eq, BassBoost = a.BassBoost, BassStyle = a.BassStyle, Speed = a.Speed, Reverb = a.Reverb, Crossfade = a.Crossfade,
                Normalize = a.Normalize, Dj = a.Dj, DjWhere = a.DjWhere, DjMoves = a.DjMoves, FxPresets = a.FxPresets
            } });
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in b.Playlists)
        {
            if (p.Cover is not { } name) continue;
            var path = Path.Combine(CoverDir, name);
            if (!Directory.Exists(CoverDir) || Link(CoverDir) || !File.Exists(path) || Link(path)) p.Cover = null;
            else files.TryAdd(name, path);
        }
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(b, TransferJson.Default.Bundle);
        if (json.Length > MaxJson) throw Large();
        long total = json.Length;
        using var zip = new ZipArchive(to, ZipArchiveMode.Create, true);
        using (var output = zip.CreateEntry(Library, CompressionLevel.Fastest).Open()) output.Write(json);
        foreach (var (name, path) in files)
        {
            using var input = File.OpenRead(path);
            if (input.Length > MaxCover || (total += input.Length) > MaxTotal) throw Large();
            using var output = zip.CreateEntry(Folder + "/" + name, CompressionLevel.NoCompression).Open();
            input.CopyTo(output);
        }
    }

    // Sur téléphone le sélecteur peut fournir un flux sans accès direct. Ne pas laisser ZipArchive le copier sans limite.
    static MemoryStream Copy(Stream from)
    {
        var m = new MemoryStream(); var buf = new byte[65536]; int n;
        while ((n = from.Read(buf, 0, buf.Length)) != 0)
        {
            if (m.Length + n > MaxTotal + 10_000_000) throw Large();
            m.Write(buf, 0, n);
        }
        m.Position = 0; return m;
    }

    // Vérifier le répertoire du ZIP avant que .NET ne crée un objet par entrée.
    static void CheckZip(Stream s)
    {
        if (s.Length > MaxTotal + 10_000_000) throw Large();
        var end = new byte[(int)Math.Min(s.Length, 65557)]; s.Position = s.Length - end.Length; s.ReadExactly(end);
        for (int i = end.Length - 22; i >= 0; i--)
        {
            var tail = end.AsSpan(i);
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail) != 0x06054b50 || BinaryPrimitives.ReadUInt16LittleEndian(tail[20..]) != tail.Length - 22) continue;
            int n = BinaryPrimitives.ReadUInt16LittleEndian(tail[10..]);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(tail[12..]), start = BinaryPrimitives.ReadUInt32LittleEndian(tail[16..]);
            if (n > MaxEntries || size > 4_000_000) throw Large();
            if (start + size != s.Length - tail.Length) throw Broken();
            s.Position = 0; return;
        }
        throw Broken();
    }

    static readonly uint[] Crc = Enumerable.Range(0, 256).Select(i =>
    {
        uint v = (uint)i; for (int j = 0; j < 8; j++) v = (v >> 1) ^ ((v & 1) == 0 ? 0u : 0xedb88320u);
        return v;
    }).ToArray();

    static byte[] Bytes(ZipArchiveEntry e)
    {
        using var input = e.Open(); var bytes = new byte[(int)e.Length];
        input.ReadExactly(bytes); if (input.ReadByte() != -1) throw Broken();
        uint crc = uint.MaxValue; foreach (byte v in bytes) crc = Crc[(crc ^ v) & 255] ^ (crc >> 8);
        if (~crc != e.Crc32) throw Broken();
        return bytes;
    }

    // Avant désérialisation, arrêter aussi les suites de millions de {} ou de zéros.
    // Une playlist sans Id recevrait un nouveau Guid à chaque lecture.
    static void CheckJson(ReadOnlySpan<byte> data)
    {
        var r = new Utf8JsonReader(data); int objects = 0, values = 0;
        Span<int> remaining = stackalloc int[65]; remaining.Clear();
        bool format = false, inLists = false, hasId = false, payload = false;
        while (r.Read())
        {
            int depth = r.CurrentDepth;
            if (r.TokenType == JsonTokenType.EndArray) { remaining[depth] = 0; continue; }
            if (r.TokenType != JsonTokenType.EndObject && depth > 0 && remaining[depth - 1] != 0 && --remaining[depth - 1] == 0) throw Large();
            if (r.TokenType == JsonTokenType.StartArray) remaining[depth] = (inLists && depth == 1 ? 1000 : MaxTracks) + 1;
            if (r.TokenType == JsonTokenType.PropertyName)
            {
                if (r.CurrentDepth == 1)
                {
                    if (r.ValueTextEquals("Format"u8))
                    {
                        if (format || !r.Read() || r.TokenType != JsonTokenType.Number || !r.TryGetInt32(out int n)) throw Broken();
                        Version(n); format = true;
                    }
                    else
                    {
                        inLists = r.ValueTextEquals("Playlists"u8);
                        payload |= inLists || r.ValueTextEquals("Liked"u8) || r.ValueTextEquals("Saved"u8) || r.ValueTextEquals("Known"u8) ||
                            r.ValueTextEquals("Plays"u8) || r.ValueTextEquals("History"u8) || r.ValueTextEquals("Touches"u8) ||
                            r.ValueTextEquals("Sound"u8) || r.ValueTextEquals("Tastes"u8);
                    }
                }
                else if (inLists && r.CurrentDepth == 3 && r.ValueTextEquals("Id"u8)) hasId = true;
            }
            else if (r.TokenType == JsonTokenType.StartObject)
            {
                if (++objects > 3 * MaxTracks + 5000) throw Large();
                if (inLists && r.CurrentDepth == 2) hasId = false;
            }
            else if (r.TokenType == JsonTokenType.EndObject)
            {
                if (inLists && r.CurrentDepth == 2 && !hasId) throw Broken();
            }
            else if (++values > 4_000_000) throw Large();
        }
        if (!format || !payload) throw Broken();
    }

    public static Bundle Read(Stream from, out Dictionary<string, byte[]> covers)
    {
        covers = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var copy = from.CanSeek ? null : Copy(from);
            Stream file = copy ?? from; CheckZip(file);
            using var zip = new ZipArchive(file, ZipArchiveMode.Read, true);
            if (zip.Entries.Count > MaxEntries) throw Large();
            long total = 0; ZipArchiveEntry? library = null;
            var images = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in zip.Entries)
            {
                string path = entry.FullName;
                if (entry.Length < 0 || entry.Length > (path == Library ? MaxJson : MaxCover) || (total += entry.Length) > MaxTotal) throw Large();
                if (path == Library) { if (library != null) throw Broken(); library = entry; }
                else if (path == Folder + "/" && entry.Length == 0) continue;
                else if (path.StartsWith(Folder + "/", StringComparison.Ordinal))
                {
                    string name = path[(Folder.Length + 1)..];
                    if (!Cover(name) || !images.TryAdd(name, entry)) throw Broken();
                }
                else throw Broken();
            }
            if (library == null) throw Broken();
            var data = Bytes(library); CheckJson(data);
            var b = Clean(JsonSerializer.Deserialize(data, TransferJson.Default.Bundle) ?? throw Broken());
            foreach (var p in b.Playlists)
            {
                if (p.Cover is not { } name) continue;
                if (!images.TryGetValue(name, out var e)) p.Cover = null;
                else if (!covers.ContainsKey(name)) covers.Add(name, Bytes(e));
            }
            return b;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or JsonException or ArgumentException or OverflowException or InvalidOperationException or NotSupportedException)
        { throw new FormatException("Ce fichier Hibiki est abîmé ou illisible.", e); }
    }

    static string WriteCover(string name, byte[] bytes)
    {
        if (!Cover(name) || bytes.Length > MaxCover) throw Broken();
        Directory.CreateDirectory(CoverDir);
        if (Link(CoverDir)) throw new IOException("Le dossier des couvertures est un lien.");
        string file = Guid.NewGuid().ToString("N") + Path.GetExtension(name).ToLowerInvariant();
        using var output = new FileStream(Path.Combine(CoverDir, file), FileMode.CreateNew, FileAccess.Write);
        output.Write(bytes); return file;
    }

    static void Apply(SoundSettings a, Settings s)
    {
        s.Eq = a.Eq; s.BassBoost = a.BassBoost; s.BassStyle = a.BassStyle; s.Speed = a.Speed; s.Reverb = a.Reverb;
        s.Crossfade = a.Crossfade; s.Normalize = a.Normalize; s.Dj = a.Dj; s.DjWhere = a.DjWhere; s.DjMoves = a.DjMoves;
    }
    // Les effets enregistrés s'ajoutent sans rien remplacer : ils suivent toujours.
    static void Presets(SoundSettings a, Settings s)
    {
        var names = (s.FxPresets ??= new()).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var p in a.FxPresets) if (names.Add(p.Name)) s.FxPresets.Add(p);
    }

    // Avant validation on construit les mêmes ajouts, sans toucher au Store ni au disque.
    static Summary Changes(Bundle b, Store s, Dictionary<string, byte[]>? covers)
    {
        var m = s.M; int added = 0, updated = 0, tracks = 0;
        var liked = m.Liked.Select(t => t.Id).ToHashSet(); var saved = m.Saved.Select(c => c.Id).ToHashSet();
        var likes = b.Liked.Where(t => liked.Add(t.Id)).ToList(); var cards = b.Saved.Where(c => saved.Add(c.Id)).ToList();
        var local = m.Playlists.DistinctBy(p => p.Id).ToDictionary(p => p.Id);
        var changes = new List<(Playlist? old, Playlist plus)>();
        var written = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in b.Playlists.GroupBy(p => p.Id))
        {
            local.TryGetValue(group.Key, out var old);
            var ids = old?.Tracks.Select(t => t.Id).ToHashSet() ?? new();
            var pending = old?.Pending.ToHashSet() ?? new(); var missing = old?.Missing.ToHashSet() ?? new();
            var p = group.First();
            var plus = new Playlist { Id = group.Key, Name = p.Name, Note = p.Note,
                Tracks = group.SelectMany(v => v.Tracks).Where(t => ids.Add(t.Id)).ToList(),
                Pending = group.SelectMany(v => v.Pending).Where(pending.Add).ToList(),
                Missing = group.SelectMany(v => v.Missing).Where(missing.Add).ToList() };
            if (string.IsNullOrEmpty(old?.Cover) && group.Select(v => v.Cover).FirstOrDefault(Cover) is { } name)
            {
                if (covers == null) plus.Cover = name;
                else if (covers.TryGetValue(name, out var bytes))
                {
                    if (!written.TryGetValue(name, out var file)) written[name] = file = WriteCover(name, bytes);
                    plus.Cover = file;
                }
            }
            if (old == null) added++;
            else if (plus.Tracks.Count + plus.Pending.Count + plus.Missing.Count > 0 || plus.Cover != null ||
                     (string.IsNullOrEmpty(old.Note) && plus.Note.Length > 0) || (string.IsNullOrEmpty(old.Name) && plus.Name.Length > 0)) updated++;
            else continue;
            tracks += plus.Tracks.Count; changes.Add((old, plus));
        }
        if (covers != null)
        {
            foreach (var (old, plus) in changes)
            {
                if (old == null) { m.Playlists.Add(plus); continue; }
                old.Tracks.AddRange(plus.Tracks); old.Pending.AddRange(plus.Pending); old.Missing.AddRange(plus.Missing);
                if (plus.Cover != null) old.Cover = plus.Cover;
                if (string.IsNullOrEmpty(old.Note)) old.Note = plus.Note;
                if (string.IsNullOrEmpty(old.Name)) old.Name = plus.Name;
            }
            m.Saved.AddRange(cards); s.Adopt(likes);
            foreach (var (id, n) in b.Plays) m.Plays[id] = Math.Max(n, m.Plays.GetValueOrDefault(id));
            foreach (var (id, song) in b.Known) m.Known.TryAdd(id, song);
            foreach (var (key, touch) in b.Touches) m.Touches.TryAdd(key, touch);
            var history = new HashSet<string>();
            m.History.RemoveAll(t => history.Count >= 300 || !history.Add(t.Id));
            foreach (var t in b.History) { if (m.History.Count >= 300) break; if (history.Add(t.Id)) m.History.Add(t); }
        }
        return new(added, updated, tracks, likes.Count, cards.Count, b.Sound != null, b.Tastes != null);
    }

    /// <summary>Résumé lisible de ce qu'un fichier va ajouter.</summary>
    public static string Tell(Summary s)
    {
        static string N(int n, string one, string many) => n == 1 ? "1 " + one : $"{n} {many}"; var l = new List<string>();
        if (s.Playlists > 0) l.Add(N(s.Playlists, "nouvelle playlist", "nouvelles playlists")); if (s.Updated > 0) l.Add(N(s.Updated, "playlist complétée", "playlists complétées")); if (s.Tracks > 0) l.Add(N(s.Tracks, "titre ajouté aux playlists", "titres ajoutés aux playlists")); if (s.Liked > 0) l.Add(N(s.Liked, "titre aimé", "titres aimés")); if (s.Saved > 0) l.Add(N(s.Saved, "album ou artiste enregistré", "albums ou artistes enregistrés"));
        return l.Count == 0 ? "Tes playlists et tes titres aimés sont déjà tous ici." : "Ce fichier ajoute : " + string.Join(", ", l) + ".";
    }

    /// <summary>Sound et Tastes indiquent les options proposées par ce fichier.</summary>
    public static Summary Compare(Bundle b, Store s) => Changes(Clean(b), s, null);

    /// <summary>Sur le fil de l'interface. Sound et Tastes indiquent ici les options effectivement importées.</summary>
    public static Summary Merge(Bundle b, Dictionary<string, byte[]> covers, Store s, Taste t, bool sound, bool tastes)
    {
        b = Clean(b);
        // Même une bibliothèque neuve doit avoir une copie de secours.
        s.Save(); s.Flush();
        File.Copy(Path.Combine(Store.Dir, Library), Path.Combine(Store.Dir, "bibliotheque.avant-import.json"), true);
        var summary = Changes(b, s, covers);
        if (b.Sound != null) Presets(b.Sound, s.Settings);
        if (sound && b.Sound != null) Apply(b.Sound, s.Settings);
        if (tastes && b.Tastes != null) t.Absorb(b.Tastes);
        s.Save(true);
        return summary with { Sound = sound && summary.Sound, Tastes = tastes && summary.Tastes };
    }
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(Transfer.Bundle), TypeInfoPropertyName = "Bundle")]
internal partial class TransferJson : JsonSerializerContext { }
