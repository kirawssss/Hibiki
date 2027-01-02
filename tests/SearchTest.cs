using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq;
using Hibiki.Core;

static class SearchTest
{
    static int bad;
    static void Ok(bool c, string m) { if (!c) bad++; Console.WriteLine((c ? "ok    " : "ECHEC ") + m); }
    static Track Song(int i, string title, string artist = "", string? album = null) =>
        new() { Id = i.ToString("D11"), Title = title, Artist = artist, Album = album };

    public static int Run()
    {
        bad = 0; var was = Store.Dir; var dir = Path.Combine(Path.GetTempPath(), "hibiki-search-" + Guid.NewGuid().ToString("N"));
        try
        {
            Store.Dir = dir; var s = new Store(); var m = s.M;
            var a = Song(1, "L’été (feat. Chloë)", "Cœur-de-Pirate", "Belle Île");
            var b = Song(2, "Soleil levant", "Coeur de pirate"); b.ArtistId = "UC1"; b.Thumb = "image";
            var c = Song(3, "Solstice"); var d = Song(4, "Horizon"); var e = Song(5, "Lunaire");
            var f = Song(6, "Éclipse"); var g = Song(7, "Étoiles"); var h = Song(8, "Libellule");
            m.Liked.Add(a); var list = new Playlist { Name = "Après-midi", Tracks = new() { a.Copy(), b } };
            m.Playlists.Add(list); m.History.Add(c); m.Known[d.Id] = d; m.OfflineSingles.Add(e);
            m.OfflinePages.Add(new() { Card = new() { Id = "page", Title = "Galaxie" }, Tracks = new() { f, b } });
            var card = new Card { Id = "album", Title = "Ma forêt", Subtitle = "Rêve bleu" };
            m.Saved.AddRange(new[] { card, card, new Card { Id = h.Id, Kind = CardKind.Song, Title = h.Title, Track = h } });
            int calls = 0; var search = new LibrarySearch(s, () => { calls++; return new[] { g, a }; });
            Ok(search.Find(" ... ").Tracks.Count == 0 && calls == 0, "une saisie vide ne lance rien");
            Ok(search.Find("chlo ETÉ, pi îL").Tracks.Single() == a && search.Find("feat").Tracks.Single() == a, "accents, ponctuation, invité et mots dans plusieurs champs");
            Ok(search.Find("loe").Tracks.Count == 0 && search.Find("soleil lune").Tracks.Count == 0, "chaque mot commence au début d'un mot du même titre");
            Ok(search.Find("APRES mi").Lists.Single() == list && search.Find("foret rev").Saved.Single() == card, "playlists et cartes sans doublon");
            var artist = search.Find("cœur").Artists.Single();
            Ok(artist.Count == 2 && artist.Id == "UC1" && artist.Thumb == "image" && search.Find("coeur").Tracks.Count == 2, "un artiste, deux titres distincts et les informations retrouvées");
            Ok(new[] { a, b, c, d, e, f, g, h }.All(t => search.Find(t.Title).Tracks.Contains(t)) && calls == 1, "toutes les sources et un seul parcours des téléchargements");
            Ok(search.Find("soleli").Tracks.Single() == b && search.Find("solil").Tracks.Single() == b &&
               search.Find("soleeil").Tracks.Single() == b && search.Find("solexl").Tracks.Single() == b, "une inversion, un oubli, une lettre en trop ou changée");
            Ok(search.Find("soel").Tracks.Count == 0 && search.Find("soxxil").Tracks.Count == 0 && search.Find("solexl levanx").Tracks.Count == 0, "mot trop court ou deux erreurs");
            var exact = Song(9, "Solexl"); m.History.Add(exact);
            Ok(search.Find("solexl").Tracks.Single() == b, "l'index reste stable avant Dirty");
            search.Dirty(); search.Dirty();
            Ok(calls == 1 && search.Find("solexl").Tracks.Single() == exact && calls == 2, "reconstruction différée et priorité absolue au résultat exact");

            var title = Song(10, "Bleu nuit"); var who = Song(11, "Jour", "Bleu marine");
            var liked = Song(12, "Un bleu"); var often = Song(13, "En bleu"); var rare = Song(14, "Tout bleu");
            m.Liked.Add(liked); m.History.AddRange(new[] { rare, often, who, title }); m.Plays[rare.Id] = 2; m.Plays[often.Id] = 50;
            search.Dirty();
            Ok(search.Find("bleu").Tracks.SequenceEqual(new[] { title, who, liked, often, rare }), "début de titre, artiste, aimés, puis écoutes");
            Ok(search.Find("bleu", 2, 0, 0) is { Tracks.Count: 2, Artists.Count: 0, Saved.Count: 0 } &&
               search.Find("apres", lists: 0).Lists.Count == 0, "limites de chaque rubrique");
            Speed();
        }
        catch (Exception ex) { Ok(false, ex.ToString()); }
        finally { Store.Dir = was; if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        Console.WriteLine(bad == 0 ? "RECHERCHE : TOUT EST BON" : bad + " ECHEC(S)"); return bad;
    }

    static void Speed()
    {
        var s = new Store();
        for (int i = 0; i < 20000; i++)
        {
            var t = Song(i, "Été sur la plage " + i, "Artiste " + (i % 1500), "Disque " + (i / 10));
            s.M.Known.Add(t.Id, t); s.M.Plays[t.Id] = i % 71;
        }
        var search = new LibrarySearch(s); search.Find("plage"); search.Dirty();
        var timer = Stopwatch.StartNew(); var r = search.Find("plage 19999"); timer.Stop();
        Ok(r.Tracks.Count == 1 && timer.Elapsed.TotalMilliseconds < 150, $"20 000 titres, reconstruction en {timer.Elapsed.TotalMilliseconds:0.00} ms");
        string[] queries = { "e", "et", "ete", "art", "artiste 149", "plage 123", "disque 875", "plgae", "inconnu" };
        foreach (var q in queries) search.Find(q);
        var times = new List<double>();
        for (int i = 0; i < 20; i++) foreach (var q in queries)
        {
            timer.Restart(); search.Find(q); timer.Stop(); times.Add(timer.Elapsed.TotalMilliseconds);
        }
        times.Sort(); double mean = times.Average(), p95 = times[times.Count * 95 / 100];
        Ok(mean < 5, $"20 000 titres, {mean:0.00} ms en moyenne par frappe, 95 % sous {p95:0.00} ms");
    }
}
