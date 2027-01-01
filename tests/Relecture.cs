using System; using System.Collections.Concurrent; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Net; using System.Reflection; using System.Threading; using System.Threading.Tasks;
using Hibiki.Core; using Hibiki.Audio;

/// <summary>Bugs trouvés en relecture, reproduits sans internet à partir d'un vrai fichier audio.</summary>
static class Relecture
{
    public static async Task<int> Run(string webm)
    {
        int bad = 0; void Ok(bool c, string m) { if (!c) bad++; Console.WriteLine((c ? "ok    " : "ECHEC ") + m); }
        var raw = File.ReadAllBytes(webm);

        // Fermer pendant la sauvegarde automatique.
        {
            var jobs = new BlockingCollection<Action>(); var ui = new Thread(() => { foreach (var j in jobs.GetConsumingEnumerable()) j(); }) { IsBackground = true }; ui.Start();
            var s = new Store(); var asked = new ManualResetEventSlim(); var closing = new ManualResetEventSlim(); var done = new ManualResetEventSlim();
            s.OnUi = f => { if (Thread.CurrentThread == ui) return f(); var t = new TaskCompletionSource<string>(); jobs.Add(() => t.SetResult(f())); asked.Set(); return t.Task.Result; };
            jobs.Add(() => { closing.Set(); asked.Wait(); Thread.Sleep(50); s.M.Searches.Insert(0, "dernier changement"); s.Save(); s.Flush(); done.Set(); });
            closing.Wait(); s.Save(); _ = Task.Run(s.Flush);
            bool free = done.Wait(4000); Ok(free, "fermeture pendant une sauvegarde : pas de blocage"); await Task.Delay(300); Ok(free && File.ReadAllText(Path.Combine(Store.Dir, "bibliotheque.json")).Contains("dernier changement"), "le dernier changement est bien enregistré");
        }

        // Pause pendant un saut vers une partie pas encore téléchargée.
        {
            var d = new TrackData("saut", raw.Length); raw.CopyTo(d.Buffer, 0); d.Grow(raw.Length / 3); var e = new Engine(true) { Crossfade = 0 }; await e.Play(d, 0, 0); var seek = e.Seek(d.Seconds * .7); await Task.Delay(60); e.Pause(); d.Grow(raw.Length); await seek;
            Ok(!e.Playing && e.Position > 60, "pause pendant un saut : la musique ne repart pas"); e.Dispose();
        }

        // Connexion perdue en plein titre.
        {
            var full = new TrackData("a", raw.Length); raw.CopyTo(full.Buffer, 0); full.Grow(raw.Length);
            var d = new TrackData("coupe", raw.Length); raw.CopyTo(d.Buffer, 0); d.Grow(raw.Length / 5); d.Fail(new IOException("coupure"));
            Ok(Math.Abs(d.Seconds - full.Seconds) < 3, $"titre coupé : sa durée reste {d.Seconds:0} s et non celle du morceau reçu"); var e = new Engine(true) { Crossfade = 0 }; int end = 0; e.Ended += () => end++; await e.Play(d, 0, 0); var b = new float[9600]; for (int i = 0; i < 1500 && end == 0; i++) { int g = 0; while (e.Starving && g++ < 50) Thread.Sleep(1); e.Mix(b); } await Task.Delay(50); Ok(end == 1, "titre coupé : la partie reçue se joue puis s'arrête"); e.Dispose();
        }

        // Petit serveur lent à la place de YouTube.
        int active = 0, hits = 0, peak = 0; var port = 47213; var http = new HttpListener(); http.Prefixes.Add($"http://localhost:{port}/"); http.Start();
        _ = Task.Run(async () => { while (http.IsListening) { HttpListenerContext c; try { c = await http.GetContextAsync(); } catch { return; } Interlocked.Increment(ref hits); _ = Task.Run(async () => { peak = Math.Max(peak, Interlocked.Increment(ref active)); try { c.Response.StatusCode = 206; c.Response.ContentLength64 = raw.Length; await c.Response.OutputStream.WriteAsync(raw.AsMemory(0, 400_000)); for (int at = 400_000; at < raw.Length; at += 2000) { await c.Response.OutputStream.WriteAsync(raw.AsMemory(at, Math.Min(2000, raw.Length - at))); await Task.Delay(50); } } catch { } finally { Interlocked.Decrement(ref active); try { c.Response.Abort(); } catch { } } }); } });
        var cache = new StreamCache(); var src = typeof(StreamCache).GetNestedType("Source", BindingFlags.NonPublic)!; var map = typeof(StreamCache).GetField("_sources", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(cache)!;
        void Known(string id) { var s = Activator.CreateInstance(src, $"http://localhost:{port}/{id}", (long)raw.Length, DateTime.UtcNow.AddHours(1))!; var task = typeof(Task).GetMethod("FromResult")!.MakeGenericMethod(src).Invoke(null, new[] { s })!; var lazy = Activator.CreateInstance(typeof(Lazy<>).MakeGenericType(typeof(Task<>).MakeGenericType(src)), task)!; map.GetType().GetMethod("TryAdd")!.Invoke(map, new[] { id, lazy }); }
        for (int i = 0; i < 10; i++) { Known("t" + i); await cache.Open(new Track { Id = "t" + i }); } await Task.Delay(800);
        Ok(active <= 4, $"dix titres passés vite : {active} téléchargements encore en cours");
        int before = hits; Known("horsligne"); YtMusic.Blocked = () => true; bool refused = false; try { await cache.Open(new Track { Id = "horsligne" }); } catch (System.Net.Http.HttpRequestException) { refused = true; } YtMusic.Blocked = () => false; Ok(refused && hits == before, "mode hors ligne : aucun téléchargement, même si l'adresse est connue"); http.Stop();

        // Oublier ses goûts pendant qu'une demande est en route.
        {
            var s = new Store(); var gate = new TaskCompletionSource<List<Track>>(); var asked = new List<string>(); var old = new Track { Id = "vieux", Title = "vieux", Artist = "x", Seconds = 200, Auto = true }; var mine = new Track { Id = "moi", Title = "moi", Artist = "y", Seconds = 200 };
            var t = new Taste(s, id => { asked.Add(id); return gate.Task; }, 1); var go = t.Continue(new[] { mine, old }, 6); t.Forget(); gate.SetResult(Enumerable.Range(0, 3).Select(i => new Track { Id = "r" + i, Title = "r" + i, Artist = "z" + i, Seconds = 200 }).ToList()); var l = await go;
            Ok(asked.Count == 1, $"oublier pendant une demande : plus rien n'est demandé ensuite ({asked.Count} demande)");
        }
        Console.WriteLine(bad == 0 ? "TOUT EST BON" : bad + " ECHEC(S)"); return bad;
    }
}
