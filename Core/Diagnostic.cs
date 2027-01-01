using System;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Hibiki.Audio;

namespace Hibiki.Core;

/// <summary>Essaie chaque étape de la lecture séparément, pour savoir laquelle bloque sur cet appareil.</summary>
public static class Diagnostic
{
    public static async Task Run(Action<string> say)
    {
        const string id = "dQw4w9WgXcQ"; string url = ""; long size = 0; byte[]? sound = null;
        async Task<bool> Step(string name, Func<CancellationToken, Task<string>> f)
        {
            var w = Stopwatch.StartNew(); using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { var r = await Task.Run(() => f(stop.Token), stop.Token).WaitAsync(stop.Token).ConfigureAwait(false); say($"OK  {name} : {r} ({w.ElapsedMilliseconds} ms)"); return true; }
            catch (Exception e) { Log.Write("Diagnostic, " + name, e); var x = e; while (x.InnerException != null) x = x.InnerException; say($"NON  {name} : {e.GetType().Name} {e.Message}{(x == e ? "" : " <- " + x.Message)} ({w.ElapsedMilliseconds} ms)"); return false; }
        }
        say($"Hibiki {Updater.Current}, {RuntimeInformation.OSDescription}, {RuntimeInformation.ProcessArchitecture}, hors ligne : {(YtMusic.Blocked() ? "oui" : "non")}");
        await Step("catalogue", async _ => (await YtMusic.Suggest("daft p", default).ConfigureAwait(false)).Count + " réponses").ConfigureAwait(false);
        for (int way = 0; way < 2; way++)
        {
            int k = way;
            await Step("adresse du son, voie " + (k + 1), async ct =>
            {
                var m = await StreamCache.NewClient(k).Videos.Streams.GetManifestAsync(id, ct).ConfigureAwait(false); var s = m.GetAudioOnlyStreams().Where(x => x.AudioCodec == "opus").OrderByDescending(x => x.Bitrate.BitsPerSecond).First(); url = s.Url; size = s.Size.Bytes; return m.GetAudioOnlyStreams().Count() + " pistes";
            }).ConfigureAwait(false);
            if (url == "") continue;
            await Step("téléchargement, voie " + (k + 1), async ct =>
            {
                using var q = new HttpRequestMessage(HttpMethod.Get, url); q.Headers.Range = new(0, Math.Min(size, 1_000_000) - 1); using var a = await StreamCache.Route(k).SendAsync(q, ct).ConfigureAwait(false); var b = await a.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                a.EnsureSuccessStatusCode(); sound = b; return $"{b.Length / 1000} ko, réponse {(int)a.StatusCode}";
            }).ConfigureAwait(false);
        }
        if (sound is { } o) await Step("décodage", _ =>
        {
            var d = new TrackData(id, (int)size); o.CopyTo(d.Buffer, 0); d.Grow(o.Length); if (d.Error != null) throw d.Error; using var r = new TrackData.Reader(d); var pcm = new float[5760 * 2]; int n = 0; float max = 0; for (int i = 0; i < 100; i++) { int c = r.Next(pcm); if (c <= 0) break; n += c; for (int j = 0; j < c * 2; j++) max = Math.Max(max, Math.Abs(pcm[j])); } return Task.FromResult($"{n / 48} ms de son, niveau {max:0.00}");
        }).ConfigureAwait(false);
        say("Test terminé.");
    }

    public static string Text(string report) => $"Hibiki {Updater.Current}, {RuntimeInformation.OSDescription}, {RuntimeInformation.ProcessArchitecture}\n{report}\n{Log.Tail(40)}";
}
