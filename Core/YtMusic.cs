using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Hibiki.Core;

/// <summary>Catalogue : recherche, albums, artistes, playlists, radios, via l'interface web de YouTube Music.</summary>
public static class YtMusic
{
    public static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionIdleTimeout = TimeSpan.FromMinutes(5),
        ConnectTimeout = TimeSpan.FromSeconds(8),
        UseCookies = false,
    })
    { Timeout = TimeSpan.FromSeconds(20) };

    const string Root = "https://music.youtube.com/youtubei/v1/";
    const string Agent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/142.0.0.0 Safari/537.36";
    public const string Songs = "EgWKAQIIAWoMEA4QChADEAQQCRAF", Albums = "EgWKAQIYAWoMEA4QChADEAQQCRAF",
        Artists = "EgWKAQIgAWoMEA4QChADEAQQCRAF", Playlists = "EgeKAQQoAEABagwQDhAKEAMQBBAJEAU=";

    public static Func<bool> Blocked { get; set; } = () => false;

    /// <summary>YouTube trouve qu'on demande trop vite. On n'insiste pas : une minute de repos avant de redemander la même chose.</summary>
    public sealed class BusyException : HttpRequestException { public BusyException() : base("YouTube limite les demandes") { } }
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> Rest = new();
    static readonly Dictionary<string, (DateTime at, JsonNode node)> Recent = new();

    static readonly SemaphoreSlim Line = new(1); static DateTime _lastSearch;

    static async Task<JsonNode> Call(string endpoint, JsonObject body, string query = "", CancellationToken ct = default)
    {
        if (Blocked()) throw new HttpRequestException("Mode hors ligne");
        if (Rest.TryGetValue(endpoint, out var until) && DateTime.UtcNow < until) throw new BusyException();
        string? memo = endpoint == "search" ? body.ToJsonString() : null;
        if (memo != null) lock (Recent) if (Recent.TryGetValue(memo, out var kept) && DateTime.UtcNow - kept.at < TimeSpan.FromMinutes(15)) return kept.node;
        if (memo != null)
        {
            // Les recherches partent une par une, jamais en rafale ; celles annulées entre-temps ne partent pas.
            await Line.WaitAsync(ct).ConfigureAwait(false);
            try { var wait = _lastSearch.AddMilliseconds(250) - DateTime.UtcNow; if (wait > TimeSpan.Zero) await Task.Delay(wait, ct).ConfigureAwait(false); _lastSearch = DateTime.UtcNow; }
            finally { Line.Release(); }
            if (Rest.TryGetValue(endpoint, out until) && DateTime.UtcNow < until) throw new BusyException();
        }
        body["context"] = new JsonObject
        {
            ["client"] = new JsonObject
            {
                ["clientName"] = "WEB_REMIX",
                ["clientVersion"] = $"1.{DateTime.UtcNow.AddDays(-3):yyyyMMdd}.01.00",
                ["hl"] = "fr",
                ["gl"] = "FR"
            }
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, Root + endpoint + "?prettyPrint=false" + query)
        { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        req.Headers.TryAddWithoutValidation("Origin", "https://music.youtube.com");
        req.Headers.TryAddWithoutValidation("User-Agent", Agent);
        using var res = await Http.SendAsync(req, ct).ConfigureAwait(false);
        if ((int)res.StatusCode is 403 or 429) { Rest[endpoint] = DateTime.UtcNow.AddMinutes(1); throw new BusyException(); }
        res.EnsureSuccessStatusCode();
        await using var s = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var node = await JsonNode.ParseAsync(s, cancellationToken: ct).ConfigureAwait(false) ?? throw new JsonException("Réponse vide");
        if (memo != null) lock (Recent) { if (Recent.Count > 30) Recent.Remove(Recent.MinBy(x => x.Value.at).Key); Recent[memo] = (DateTime.UtcNow, node); }
        return node;
    }

    // ---- lecture du JSON ----

    static IEnumerable<JsonNode> Find(JsonNode? n, string key)
    {
        if (n is JsonObject o)
        {
            foreach (var (k, v) in o)
            {
                if (v == null) continue;
                if (k == key) yield return v;
                else foreach (var x in Find(v, key)) yield return x;
            }
        }
        else if (n is JsonArray a)
            foreach (var v in a)
                foreach (var x in Find(v, key)) yield return x;
    }

    static JsonNode? At(JsonNode? n, params object[] path)
    {
        foreach (var p in path)
        {
            if (p is string s) n = (n as JsonObject)?[s];
            else { var a = n as JsonArray; int i = (int)p; n = a != null && i < a.Count ? a[i] : null; }
            if (n == null) return null;
        }
        return n;
    }

    static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue(out string? s) ? s : null;
    static JsonArray Runs(JsonNode? text) => At(text, "runs") as JsonArray ?? new JsonArray();
    static string Text(JsonNode? text) => string.Concat(Runs(text).Select(r => Str(At(r, "text")))).Trim();
    static string? Thumb(JsonNode? n) =>
        Find(n, "thumbnails").OfType<JsonArray>().Select(a => Str(At(a.LastOrDefault(), "url"))).FirstOrDefault(u => u != null);
    static (string? id, string? type, string? prm) Browse(JsonNode? nav)
    {
        var b = At(nav, "browseEndpoint");
        return (Str(At(b, "browseId")), Str(At(b, "browseEndpointContextSupportedConfigs", "browseEndpointContextMusicConfig", "pageType")), Str(At(b, "params")));
    }

    static readonly Regex Dur = new(@"^(\d+:)?\d{1,2}:\d{2}$");
    static int Seconds(string s) => s.Split(':').Aggregate(0, (a, p) => a * 60 + int.Parse(p));

    /// <summary>Lit une ligne « Artiste • Album • 3:45 » en suivant les liens quand ils existent.</summary>
    static void Byline(JsonArray runs, Track t)
    {
        var artists = new List<string>();
        var groups = new List<List<JsonNode>> { new() };
        foreach (var r in runs)
        {
            if (r == null) continue;
            if ((Str(At(r, "text")) ?? "").Trim() == "•") groups.Add(new()); else groups[^1].Add(r);
        }
        foreach (var g in groups)
        {
            var text = string.Concat(g.Select(r => Str(At(r, "text")))).Trim();
            if (text.Length == 0) continue;
            var links = g.Select(r => Browse(At(r, "navigationEndpoint"))).ToList();
            if (links.Any(l => l.type is "MUSIC_PAGE_TYPE_ARTIST" or "MUSIC_PAGE_TYPE_USER_CHANNEL"))
            { t.Artist = text; t.ArtistId ??= links.First(l => l.type is "MUSIC_PAGE_TYPE_ARTIST" or "MUSIC_PAGE_TYPE_USER_CHANNEL").id; }
            else if (links.FirstOrDefault(l => l.type == "MUSIC_PAGE_TYPE_ALBUM").id is { } al) { t.Album = text; t.AlbumId = al; }
            else if (Dur.IsMatch(text)) t.Seconds = Seconds(text);
            else if (t.Artist.Length == 0 && !Types.Contains(text) && !Regex.IsMatch(text, @"(vues|lectures|views|plays)$")) artists.Add(text);
        }
        if (t.Artist.Length == 0) t.Artist = artists.FirstOrDefault() ?? "";
    }
    static readonly HashSet<string> Types = new() { "Titre", "Vidéo", "Single", "Album", "EP", "Épisode", "Artiste", "Playlist", "Song", "Video" };

    static object? ListItem(JsonNode? r)
    {
        var cols = At(r, "flexColumns") as JsonArray ?? new JsonArray();
        JsonNode? Col(int i) => At(cols, i, "musicResponsiveListItemFlexColumnRenderer", "text");
        var title = Text(Col(0));
        if (title.Length == 0) return null;
        var id = Str(At(r, "playlistItemData", "videoId")) ?? Str(At(Runs(Col(0)), 0, "navigationEndpoint", "watchEndpoint", "videoId"))
            ?? Find(At(r, "overlay"), "videoId").Select(Str).FirstOrDefault(x => x != null);
        var (bid, type, prm) = Browse(At(r, "navigationEndpoint"));
        if (bid != null && KindOf(type, bid) is { } kind)
            return new Card { Kind = kind, Id = bid, Params = prm, Title = title, Subtitle = Text(Col(1)), Thumb = Thumb(At(r, "thumbnail")) };
        if (id == null) return null;
        // Les titres grisés (indisponibles) ne sont pas lisibles.
        if (Str(At(r, "musicItemRendererDisplayPolicy"))?.Contains("GREY_OUT") == true) return null;
        var t = new Track { Id = id, Title = title, Thumb = Thumb(At(r, "thumbnail")) };
        var all = new JsonArray();
        for (int i = 1; i < cols.Count; i++)
        {
            if (all.Count > 0) all.Add(new JsonObject { ["text"] = "•" });
            foreach (var x in Runs(Col(i))) all.Add(x?.DeepClone());
        }
        Byline(all, t);
        var fixedText = Text(At(r, "fixedColumns", 0, "musicResponsiveListItemFixedColumnRenderer", "text"));
        if (Dur.IsMatch(fixedText)) t.Seconds = Seconds(fixedText);
        return t;
    }

    static CardKind? KindOf(string? type, string id) => type switch
    {
        "MUSIC_PAGE_TYPE_ALBUM" or "MUSIC_PAGE_TYPE_AUDIOBOOK" => CardKind.Album,
        "MUSIC_PAGE_TYPE_ARTIST" or "MUSIC_PAGE_TYPE_USER_CHANNEL" => CardKind.Artist,
        "MUSIC_PAGE_TYPE_PLAYLIST" => CardKind.Playlist,
        _ => id.StartsWith("MPRE") ? CardKind.Album : id.StartsWith("VL") ? CardKind.Playlist : null
    };

    static Card? TwoRow(JsonNode? r)
    {
        var title = Text(At(r, "title"));
        if (title.Length == 0) return null;
        var (bid, type, prm) = Browse(At(r, "navigationEndpoint"));
        var thumb = Thumb(At(r, "thumbnailRenderer"));
        var sub = Text(At(r, "subtitle"));
        if (bid != null && KindOf(type, bid) is { } kind)
            return new Card { Kind = kind, Id = bid, Params = prm, Title = title, Subtitle = sub, Thumb = thumb };
        var w = At(r, "navigationEndpoint", "watchEndpoint");
        if (Str(At(w, "videoId")) is not { } vid) return null;
        var t = new Track { Id = vid, Title = title, Thumb = thumb };
        Byline(Runs(At(r, "subtitle")), t);
        return new Card { Kind = CardKind.Song, Id = vid, Title = title, Subtitle = t.Artist, Thumb = thumb, Track = t };
    }

    static List<Shelf> ShelvesOf(JsonNode root)
    {
        var list = new List<Shelf>();
        foreach (var c in Find(root, "musicCarouselShelfRenderer"))
        {
            var shelf = new Shelf { Title = Text(At(c, "header", "musicCarouselShelfBasicHeaderRenderer", "title")) };
            foreach (var item in At(c, "contents") as JsonArray ?? new JsonArray())
            {
                if (At(item, "musicTwoRowItemRenderer") is { } two) { if (TwoRow(two) is { } card) shelf.Cards.Add(card); }
                else if (At(item, "musicResponsiveListItemRenderer") is { } li)
                {
                    if (ListItem(li) is Track t) shelf.Cards.Add(new Card { Kind = CardKind.Song, Id = t.Id, Title = t.Title, Subtitle = t.Artist, Thumb = t.Thumb, Track = t });
                    else if (ListItem(li) is Card k) shelf.Cards.Add(k);
                }
            }
            if (shelf.Cards.Count > 0) list.Add(shelf);
        }
        return list;
    }

    // ---- fonctions publiques ----

    public static async Task<(List<Track> tracks, List<Card> cards)> Search(string query, string? filter, CancellationToken ct = default)
    {
        var body = new JsonObject { ["query"] = query };
        if (filter != null) body["params"] = filter;
        var j = await Call("search", body, ct: ct).ConfigureAwait(false);
        var tracks = new List<Track>(); var cards = new List<Card>();
        if (Find(j, "musicCardShelfRenderer").FirstOrDefault() is { } top && filter == null)
        {
            var run = At(Runs(At(top, "title")), 0);
            var (bid, type, prm) = Browse(At(run, "navigationEndpoint"));
            var c = new Card { Title = Text(At(top, "title")), Subtitle = Text(At(top, "subtitle")), Thumb = Thumb(At(top, "thumbnail")) };
            if (bid != null && KindOf(type, bid) is { } k) { c.Kind = k; c.Id = bid; c.Params = prm; cards.Add(c); }
            else if (Str(At(run, "navigationEndpoint", "watchEndpoint", "videoId")) is { } vid)
            {
                c.Kind = CardKind.Song; c.Id = vid;
                c.Track = new Track { Id = vid, Title = c.Title, Thumb = c.Thumb };
                Byline(Runs(At(top, "subtitle")), c.Track);
                cards.Add(c);
            }
            return (tracks, cards);
        }
        foreach (var r in Find(j, "musicResponsiveListItemRenderer"))
            switch (ListItem(r)) { case Track t: tracks.Add(t); break; case Card c: cards.Add(c); break; }
        return (tracks.DistinctBy(t => t.Id).ToList(), cards.DistinctBy(c => c.Id).ToList());
    }

    public static async Task<List<string>> Suggest(string input, CancellationToken ct)
    {
        var j = await Call("music/get_search_suggestions", new JsonObject { ["input"] = input }, ct: ct).ConfigureAwait(false);
        return Find(j, "searchSuggestionRenderer").Select(s => Text(At(s, "suggestion"))).Where(s => s.Length > 0).Distinct().Take(7).ToList();
    }

    public static async Task<List<Shelf>> Home(CancellationToken ct = default)
    {
        var j = await Call("browse", new JsonObject { ["browseId"] = "FEmusic_home" }, ct: ct).ConfigureAwait(false);
        var shelves = ShelvesOf(j);
        for (int i = 0; i < 2; i++)
        {
            var token = Find(j, "nextContinuationData").Select(n => Str(At(n, "continuation"))).FirstOrDefault(s => s != null);
            if (token == null) break;
            var t = Uri.EscapeDataString(token);
            try { j = await Call("browse", new JsonObject(), $"&ctoken={t}&continuation={t}&type=next", ct).ConfigureAwait(false); }
            catch (HttpRequestException) { break; }
            shelves.AddRange(ShelvesOf(j));
        }
        return shelves;
    }

    public static async Task<List<Shelf>> Charts(CancellationToken ct = default)
        => ShelvesOf(await Call("browse", new JsonObject { ["browseId"] = "FEmusic_charts" }, ct: ct).ConfigureAwait(false));

    /// <summary>Radio : une cinquantaine de titres proches du morceau donné.</summary>
    public static async Task<List<Track>> Radio(string videoId, CancellationToken ct = default)
    {
        var j = await Call("next", new JsonObject { ["videoId"] = videoId, ["playlistId"] = "RDAMVM" + videoId, ["isAudioOnly"] = true }, ct: ct).ConfigureAwait(false);
        var list = new List<Track>();
        foreach (var r in Find(j, "playlistPanelVideoRenderer"))
        {
            if (Str(At(r, "videoId")) is not { } id) continue;
            var t = new Track { Id = id, Title = Text(At(r, "title")), Thumb = Thumb(At(r, "thumbnail")) };
            Byline(Runs(At(r, "longBylineText")), t);
            var d = Text(At(r, "lengthText"));
            if (Dur.IsMatch(d)) t.Seconds = Seconds(d);
            list.Add(t);
        }
        return list.DistinctBy(t => t.Id).ToList();
    }

    public static async Task<PageData> Open(Card card, CancellationToken ct = default)
    {
        var body = new JsonObject { ["browseId"] = card.Id };
        if (card.Params != null) body["params"] = card.Params;
        var j = await Call("browse", body, ct: ct).ConfigureAwait(false);
        var p = new PageData { Kind = card.Kind, Id = card.Id, Title = card.Title, Thumb = card.Thumb, Subtitle = card.Subtitle };
        var head = Find(j, "musicResponsiveHeaderRenderer").FirstOrDefault() ?? Find(j, "musicImmersiveHeaderRenderer").FirstOrDefault()
            ?? Find(j, "musicVisualHeaderRenderer").FirstOrDefault() ?? Find(j, "musicDetailHeaderRenderer").FirstOrDefault();
        Track? by = null;
        if (head != null)
        {
            if (Text(At(head, "title")) is { Length: > 0 } title) p.Title = title;
            p.Thumb = Thumb(At(head, "thumbnail")) ?? p.Thumb;
            if (card.Kind == CardKind.Artist)
                p.Subtitle = Text(At(head, "monthlyListenerCount")) is { Length: > 0 } m ? m
                    : Str(At(Find(head, "longSubscriberCountText").FirstOrDefault(), "runs", 0, "text")) ?? "Artiste";
            else
            {
                var strap = At(head, "straplineTextOne");
                by = new Track { Artist = Text(strap), ArtistId = Runs(strap).Select(r => Browse(At(r, "navigationEndpoint")).id).FirstOrDefault(x => x != null) };
                p.Subtitle = string.Join("  •  ", new[] { Text(strap), Text(At(head, "subtitle")).Replace(" • ", "  •  "), Text(At(head, "secondSubtitle")).Replace(" • ", "  •  ") }.Where(s => s.Length > 0));
            }
        }

        var scope = Find(j, "musicPlaylistShelfRenderer").FirstOrDefault() ?? Find(j, "musicShelfRenderer").FirstOrDefault();
        Collect(scope, p, by);
        var token = Token(scope);
        for (int guard = 0; token != null && guard < 30 && p.Kind == CardKind.Playlist; guard++)
        {
            JsonNode more;
            try { more = await Call("browse", new JsonObject { ["continuation"] = token }, ct: ct).ConfigureAwait(false); }
            catch (HttpRequestException) { p.Partial = true; break; }
            int before = p.Tracks.Count;
            Collect(more, p, by);
            if (p.Tracks.Count == before) break;
            token = Token(more);
        }
        p.Shelves = ShelvesOf(j);
        return p;
    }

    static string? Token(JsonNode? n) => Find(n, "continuationCommand").Select(c => Str(At(c, "token"))).FirstOrDefault(s => s != null)
        ?? Find(n, "nextContinuationData").Select(c => Str(At(c, "continuation"))).FirstOrDefault(s => s != null);

    static void Collect(JsonNode? scope, PageData p, Track? by)
    {
        foreach (var r in Find(scope, "musicResponsiveListItemRenderer"))
        {
            if (ListItem(r) is not Track t) continue;
            if (p.Kind == CardKind.Album)
            {
                t.Thumb ??= p.Thumb; t.Album = p.Title; t.AlbumId = p.Id;
                if (t.Artist.Length == 0 && by != null) t.Artist = by.Artist;
                t.ArtistId ??= by?.ArtistId;
            }
            p.Tracks.Add(t);
        }
    }

    /// <summary>Reconnaît un lien YouTube ou YouTube Music collé dans la recherche.</summary>
    public static (string? video, string? list) ParseLink(string s)
    {
        if (!Uri.TryCreate(s.Trim(), UriKind.Absolute, out var u)) return default;
        var host = u.Host.ToLowerInvariant();
        bool yt = host == "youtu.be" || host == "youtube.com" || host.EndsWith(".youtube.com");
        if (!yt) return default;
        var q = u.Query.TrimStart('?').Split('&').Select(x => x.Split('=', 2)).Where(x => x.Length == 2).GroupBy(x => x[0]).ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First()[1]));
        string? v = q.GetValueOrDefault("v") ?? (host == "youtu.be" ? u.AbsolutePath.Trim('/') : null);
        if (v != null && !Regex.IsMatch(v, "^[A-Za-z0-9_-]{11}$")) v = null;
        var l = q.GetValueOrDefault("list");
        return (v, l);
    }
}
