using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Hibiki.Audio;
using YoutubeExplode;

namespace Hibiki.Core;

/// <summary>Trouve le flux audio d'un titre, le télécharge à pleine vitesse et le garde sur le disque.</summary>
public sealed class StreamCache
{
    sealed record Source(string Url, long Size, DateTime Until);

    static readonly HttpClient Media = new(new SocketsHttpHandler { PooledConnectionIdleTimeout = TimeSpan.FromMinutes(3), ConnectTimeout = TimeSpan.FromSeconds(8) }) { Timeout = Timeout.InfiniteTimeSpan };
    // Sur téléphone, deux façons de se connecter à YouTube : celle de .NET, puis celle du système si la première échoue.
    static readonly HttpClient System = OperatingSystem.IsWindows() ? Media : new() { Timeout = Timeout.InfiniteTimeSpan };
    YoutubeClient _yt = NewClient(0);
    /// <summary>Chaque client est un nouveau « visiteur » pour YouTube, sans rien de l'ancien.</summary>
    internal static YoutubeClient NewClient(int again)
    {
        HttpMessageHandler h; if (OperatingSystem.IsWindows() || again % 2 == 0) h = new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10), AutomaticDecompression = DecompressionMethods.All, UseCookies = false };
        else { var own = new HttpClientHandler(); try { own.UseCookies = false; } catch (Exception e) when (e is NotSupportedException or InvalidOperationException) { } h = own; }
        return new(new HttpClient(new Guard(h)));
    }
    /// <summary>YouTube refuse parfois un visiteur : tous ses titres répondent 403, quoi qu'on demande. Inutile d'insister, il faut en changer.</summary>
    sealed class Refused() : Exception("YouTube a refusé cette session (403)");
    sealed class Guard(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage q, CancellationToken ct) { var r = await base.SendAsync(q, ct).ConfigureAwait(false); if (r.StatusCode != HttpStatusCode.Forbidden) return r; r.Dispose(); throw new Refused(); }
    }
    static bool IsRefusal(Exception e) => e is Refused || e.InnerException is Refused || e.Message.Contains("not a bot", StringComparison.OrdinalIgnoreCase);
    /// <summary>Change de visiteur, sauf si un autre titre vient déjà de le faire.</summary>
    void Renew(YoutubeClient used, int again) => Interlocked.CompareExchange(ref _yt, NewClient(again), used);
    internal static HttpClient Route(int tries) => tries % 2 == 0 ? Media : System;
    readonly ConcurrentDictionary<string, Lazy<Task<Source>>> _sources = new();
    readonly Dictionary<string, (Lazy<Task<TrackData>> data, CancellationTokenSource stop)> _open = new();
    readonly List<string> _recent = new();
    readonly SemaphoreSlim _hints = new(2), _analysis = new(1);
    public string Dir { get; }
    public Func<double> LimitGb { get; set; } = () => 2;

    public string OfflineDir { get; }
    /// <summary>Vrai pour un titre en cours d'écoute : son téléchargement n'est jamais abandonné.</summary>
    public Func<string, bool> InUse { get; set; } = _ => false;

    public StreamCache()
    {
        Dir = Path.Combine(Store.Dir, "cache"); OfflineDir = Path.Combine(Store.Dir, "hors-ligne");
        Directory.CreateDirectory(Dir); Directory.CreateDirectory(OfflineDir);
    }

    string Kept(string id) => Path.Combine(OfflineDir, id + ".webm");
    string Temp(string id) => Path.Combine(Dir, id + ".webm");
    string FileOf(string id) => File.Exists(Kept(id)) ? Kept(id) : Temp(id);
    public bool OnDisk(string id) => File.Exists(FileOf(id));

    /// <summary>Prépare l'adresse du flux sans rien télécharger : le clic qui suit démarre aussitôt.</summary>
    public async void Hint(Track t)
    {
        if (YtMusic.Blocked() || OnDisk(t.Id) || (_sources.TryGetValue(t.Id, out var l) && !Stale(l)) || !_hints.Wait(0)) return;
        if (_sources.Count > 200) foreach (var x in _sources.Where(x => Stale(x.Value)).Concat(_sources.Where(x => x.Value.IsValueCreated && x.Value.Value.IsCompletedSuccessfully).OrderBy(x => x.Value.Value.Result.Until).Take(80)).ToList()) _sources.TryRemove(x);
        try { await Resolve(t).ConfigureAwait(false); } catch { } finally { _hints.Release(); }
    }

    static bool Stale(Lazy<Task<Source>> l) => l.IsValueCreated && (l.Value.IsFaulted || l.Value.IsCanceled || (l.Value.IsCompletedSuccessfully && l.Value.Result.Until < DateTime.UtcNow));

    Task<Source> Resolve(Track t, bool fresh = false)
    {
        var id = t.Id;
        if (_sources.TryGetValue(id, out var l) && (fresh || Stale(l)))
            _sources.TryRemove(new KeyValuePair<string, Lazy<Task<Source>>>(id, l));
        return _sources.GetOrAdd(id, _ => new(() => Task.Run(() => Find(t)))).Value;
    }

    async Task<Source> Find(Track t)
    {
        if (YtMusic.Blocked()) throw new HttpRequestException("Mode hors ligne");
        try { return await Lookup(t.Id).ConfigureAwait(false); }
        catch (Exception e) when (e is not HttpRequestException { StatusCode: null } && t.Title.Length > 0)
        {
            // Vidéo bloquée ou protégée : le même morceau existe souvent sous une autre adresse.
            var other = await Importer.Match(t.Title, t.Artist, t.Seconds, t.Id).ConfigureAwait(false);
            if (other == null) throw;
            Log.Write($"{t.Id} illisible, remplacé par {other.Id}", e);
            return await Lookup(other.Id).ConfigureAwait(false);
        }
    }

    async Task<Source> Lookup(string id, int again = 0)
    {
        var yt = _yt; try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(OperatingSystem.IsWindows() ? 12 : 30));
            var m = await yt.Videos.Streams.GetManifestAsync(id, cts.Token).ConfigureAwait(false);
            // Certaines vidéos ont des pistes doublées : la piste d'origine passe d'abord.
            var s = m.GetAudioOnlyStreams().Where(x => x.AudioCodec == "opus")
                .OrderByDescending(x => x.IsAudioLanguageDefault ?? true).ThenByDescending(x => x.Bitrate.BitsPerSecond).FirstOrDefault()
                ?? throw new InvalidOperationException("Pas de piste Opus");
            return new(s.Url, s.Size.Bytes, DateTime.UtcNow.AddHours(4));
        }
        catch (Exception e)
        {
            if (IsRefusal(e) && again < 4)
            {
                Log.Write($"Flux {id}, visiteur refusé, essai {again + 1}"); Renew(yt, again / 2); await Task.Delay(150 * (again + 1)).ConfigureAwait(false); return await Lookup(id, again + 1).ConfigureAwait(false);
            }
            if (!OperatingSystem.IsWindows())
            {
                // Sur téléphone, pas de yt-dlp en secours : un échec passager mérite deux autres essais, avec une session neuve.
                Log.Write($"Flux {id}, essai {again + 1}", e);
                if (again >= 2 || e is InvalidOperationException or YoutubeExplode.Exceptions.VideoUnavailableException) throw; // pas de piste lisible : on passe tout de suite à une autre version
                await Task.Delay(again == 0 ? 700 : 2000).ConfigureAwait(false);
                Renew(yt, again + 1);
                return await Lookup(id, again + 1).ConfigureAwait(false);
            }
            Log.Write($"Flux {id}, essai avec yt-dlp", e);
            return await YtDlp(id, e).ConfigureAwait(false);
        }
    }

    static async Task<Source> YtDlp(string id, Exception first)
    {
        var psi = new ProcessStartInfo("yt-dlp") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "--no-warnings", "--no-playlist", "-f", "251/250/249", "--print", "%(filesize)s %(url)s", "--", "https://www.youtube.com/watch?v=" + id }) psi.ArgumentList.Add(a);
        Process p;
        try { p = Process.Start(psi)!; } catch (System.ComponentModel.Win32Exception) { throw first; }
        using (p)
        {
            _ = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            try
            {
                var o = (await p.StandardOutput.ReadToEndAsync(cts.Token).ConfigureAwait(false)).Trim().Split(' ', 2);
                if (o.Length == 2 && long.TryParse(o[0], out var size) && o[1].StartsWith("https://")) return new(o[1], size, DateTime.UtcNow.AddHours(4));
            }
            catch (OperationCanceledException) { try { p.Kill(true); } catch { } }
        }
        throw first;
    }

    /// <summary>Ouvre un titre ; la tâche se termine dès que le début est écoutable.</summary>
    public async Task<TrackData> Open(Track t)
    {
        Lazy<Task<TrackData>> l;
        lock (_open)
        {
            if (_open.TryGetValue(t.Id, out var o) && (!o.data.IsValueCreated || !(o.data.Value.IsFaulted || o.data.Value.IsCanceled || (o.data.Value.IsCompletedSuccessfully && o.data.Value.Result.Error != null)))) l = o.data;
            else { var stop = new CancellationTokenSource(); _open[t.Id] = (l = new(() => Task.Run(() => Load(t, stop.Token))), stop); }
            // Seuls les derniers morceaux restent en mémoire ; les téléchargements devenus inutiles s'arrêtent.
            _recent.Remove(t.Id); _recent.Add(t.Id);
            for (int i = 0; i < _recent.Count - 1 && _recent.Count > 4;)
            {
                if (InUse(_recent[i])) { i++; continue; }
                if (_open.Remove(_recent[i], out var old)) old.stop.Cancel();
                _recent.RemoveAt(i);
            }
        }
        var d = await l.Value.ConfigureAwait(false);
        await d.Ready.ConfigureAwait(false);
        return d;
    }

    async Task<TrackData> Load(Track t, CancellationToken stop)
    {
        var file = FileOf(t.Id);
        if (File.Exists(file))
        {
            var bytes = await File.ReadAllBytesAsync(file).ConfigureAwait(false);
            var hit = new TrackData(t.Id, bytes.Length) { HintSeconds = t.Seconds };
            bytes.CopyTo(hit.Buffer, 0);
            hit.Grow(bytes.Length);
            if (hit.Error == null)
            {
                try { File.SetLastAccessTimeUtc(file, DateTime.UtcNow); } catch (IOException) { }
                _ = Analyse(hit);
                return hit;
            }
            File.Delete(file);
        }
        if (YtMusic.Blocked()) throw new HttpRequestException("Mode hors ligne");
        var src = await Resolve(t).ConfigureAwait(false);
        stop.ThrowIfCancellationRequested();
        if (src.Size is <= 0 or > 400_000_000) throw new InvalidOperationException("Morceau trop long");
        var d = new TrackData(t.Id, (int)src.Size) { HintSeconds = t.Seconds };
        _ = Download(d, src, t, stop);
        return d;
    }

    /// <summary>Garde un titre hors ligne, à l'abri du nettoyage du cache.</summary>
    public async Task Keep(Track t)
    {
        if (File.Exists(Kept(t.Id))) return;
        if (!File.Exists(Temp(t.Id)))
        {
            if (YtMusic.Blocked()) throw new HttpRequestException("Mode hors ligne");
            var src = await Resolve(t).ConfigureAwait(false);
            if (src.Size is <= 0 or > 400_000_000) throw new InvalidOperationException("Morceau trop long");
            var d = new TrackData(t.Id, (int)src.Size) { HintSeconds = t.Seconds };
            await Download(d, src, t).ConfigureAwait(false);
            if (d.Error != null) throw d.Error;
        }
        await Task.Run(() =>
        {
            File.Copy(Temp(t.Id), Kept(t.Id) + ".part", true); File.Move(Kept(t.Id) + ".part", Kept(t.Id), true);
            foreach (var x in new[] { Temp(t.Id) + ".json", Temp(t.Id) }) if (File.Exists(x)) { if (x.EndsWith(".json")) File.Copy(x, Kept(t.Id) + ".json", true); File.Delete(x); }
        }).ConfigureAwait(false);
    }

    /// <summary>Le titre n'est plus à garder : il redevient un simple fichier de cache.</summary>
    public void Release(string id)
    {
        try { foreach (var x in new[] { "", ".json" }) if (File.Exists(Kept(id) + x)) File.Move(Kept(id) + x, Temp(id) + x, true); }
        catch (IOException e) { Log.Write("Retrait hors ligne", e); }
    }

    async Task Download(TrackData d, Source src, Track t, CancellationToken stop = default)
    {
        int at = 0, tries = 0;
        while (at < d.Buffer.Length)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, src.Url);
                req.Headers.Range = new RangeHeaderValue(at, Math.Min(d.Buffer.Length, at + 9_000_000) - 1);
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(stop); stall.CancelAfter(TimeSpan.FromSeconds(10));
                using var res = await Route(tries).SendAsync(req, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
                if (res.StatusCode != HttpStatusCode.PartialContent && !(at == 0 && res.StatusCode == HttpStatusCode.OK)) throw new HttpRequestException("Réponse " + (int)res.StatusCode, null, res.StatusCode);
                await using var s = await res.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
                int n;
                while (at < d.Buffer.Length && (n = await s.ReadAsync(d.Buffer.AsMemory(at, Math.Min(65536, d.Buffer.Length - at)), stall.Token).ConfigureAwait(false)) > 0)
                {
                    at += n; d.Grow(at); tries = 0;
                    stall.CancelAfter(TimeSpan.FromSeconds(10));
                }
            }
            catch (Exception e)
            {
                if (stop.IsCancellationRequested) { d.Fail(e); return; }
                if (++tries > 3) { Log.Write("Téléchargement de " + d.Id, e); d.Fail(e); return; }
                Log.Write($"Téléchargement de {d.Id} repris à {at * 100L / d.Buffer.Length} %, essai {tries}", e);
                if (e is HttpRequestException { StatusCode: HttpStatusCode.Forbidden }) Renew(_yt, 0);
                await Task.Delay(300 * tries).ConfigureAwait(false);
                try
                {
                    var again = await Resolve(t, true).ConfigureAwait(false);
                    if (again.Size == src.Size) src = again;
                    else if (at == 0) { d.Fail(e); return; }
                }
                catch (Exception e2) { Log.Write("Nouvelle adresse pour " + d.Id, e2); }
            }
        }
        if (d.Error != null) return;
        try
        {
            var f = Temp(d.Id);
            var part = $"{f}.{Guid.NewGuid():N}.part"; // écoute et téléchargement peuvent finir en même temps
            await File.WriteAllBytesAsync(part, d.Buffer).ConfigureAwait(false);
            File.Move(part, f, true);
        }
        catch (IOException e) { Log.Write("Cache", e); }
        await Analyse(d).ConfigureAwait(false);
        Trim();
    }

    async Task Analyse(TrackData d)
    {
        var f = FileOf(d.Id) + ".json";
        try
        {
            if (File.Exists(f)) { d.Analysis = JsonSerializer.Deserialize<Analysis>(await File.ReadAllTextAsync(f).ConfigureAwait(false)); return; }
        }
        catch (Exception e) { Log.Write("Analyse en cache", e); }
        if (d.Seconds > 1200) return;
        await _analysis.WaitAsync().ConfigureAwait(false);
        try
        {
            d.Analysis ??= await Task.Run(() => d.Analyse()).ConfigureAwait(false);
            await File.WriteAllTextAsync(f, JsonSerializer.Serialize(d.Analysis)).ConfigureAwait(false);
        }
        catch (Exception e) { Log.Write("Analyse de " + d.Id, e); }
        finally { _analysis.Release(); }
    }

    string DjFile(string id) => Path.Combine(Store.Dir, "dj" + DjInfo.Current, id + ".json");
    public bool Compared(string id) => File.Exists(DjFile(id));
    /// <summary>Début et fin d'un titre pour le mode DJ. Reste connu même quand le son a quitté le cache.</summary>
    public async Task<DjInfo?> Edges(Track t)
    {
        var f = DjFile(t.Id);
        try { if (File.Exists(f) && JsonSerializer.Deserialize<DjInfo>(await File.ReadAllTextAsync(f).ConfigureAwait(false)) is { Version: DjInfo.Current } known) return known; } catch (Exception e) when (e is IOException or JsonException) { Log.Write("Repères DJ en cache", e); }
        var d = await Open(t).ConfigureAwait(false); if (d.Seconds is < 45 or > 900) return null;
        for (int k = 0; k < 450 && (!d.Complete || d.Analysis == null); k++) { if (d.Error != null) return null; await Task.Delay(200).ConfigureAwait(false); }
        if (!d.Complete || d.Error != null || d.Analysis is not { } a) return null;
        await _analysis.WaitAsync().ConfigureAwait(false);
        try
        {
            var i = await Task.Factory.StartNew(() => { var me = Thread.CurrentThread; me.Priority = ThreadPriority.BelowNormal; try { return Dj.Analyse(d, a); } finally { me.Priority = ThreadPriority.Normal; } }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).ConfigureAwait(false);
            Directory.CreateDirectory(Path.GetDirectoryName(f)!); await File.WriteAllTextAsync(f, JsonSerializer.Serialize(i)).ConfigureAwait(false); return i;
        }
        finally { _analysis.Release(); }
    }

    public long Size() => new DirectoryInfo(Dir).EnumerateFiles().Sum(f => f.Length);
    public long OfflineSize() => new DirectoryInfo(OfflineDir).EnumerateFiles().Sum(f => f.Length);

    public void Trim(double? limitGb = null)
    {
        try
        {
            long limit = (long)((limitGb ?? LimitGb()) * 1e9);
            var files = new DirectoryInfo(Dir).GetFiles("*.webm").OrderByDescending(f => f.LastAccessTimeUtc).ToList();
            long sum = 0;
            foreach (var f in files)
            {
                sum += f.Length;
                if (sum <= limit) continue;
                f.Delete(); File.Delete(f.FullName + ".json");
            }
        }
        catch (Exception e) { Log.Write("Nettoyage du cache", e); }
    }
}
