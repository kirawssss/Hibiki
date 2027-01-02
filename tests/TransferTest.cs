using System; using System.IO; using System.IO.Compression; using System.Linq; using System.Text; using System.Text.Json;
using Hibiki.Audio; using Hibiki.Core;

static class TransferTest
{
    static int bad;
    static void Ok(bool c, string m) { if (!c) bad++; Console.WriteLine((c ? "ok    " : "ECHEC ") + m); }
    static Track Song(int i) => new() { Id = i.ToString("D11"), Title = "Titre " + i, Artist = "Artiste", Seconds = 200 };
    static Taste TasteOf(Store s) => new(s, _ => throw new InvalidOperationException("Appel du réseau"));
    static string Pair(Track a, Track b) => a.Id + ">" + b.Id;

    public static int Run()
    {
        bad = 0; var was = Store.Dir; var dir = Path.Combine(Path.GetTempPath(), "hibiki-transfer-" + Guid.NewGuid().ToString("N"));
        try
        {
            Store.Dir = Path.Combine(dir, "source");
            using var stream = new MemoryStream(); Export(stream);
            Store.Dir = Path.Combine(dir, "cible"); Import(stream);
            Store.Dir = Path.Combine(dir, "pieges"); Traps();
        }
        catch (Exception ex) { Ok(false, ex.ToString()); }
        finally { Store.Dir = was; if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        Console.WriteLine(bad == 0 ? "TRANSFERT : TOUT EST BON" : bad + " ECHEC(S)"); return bad;
    }

    static void Export(Stream stream)
    {
        var s = new Store(); var t = TasteOf(s); var m = s.M; var a = Song(1); var b = Song(2); var c = Song(3);
        a.Thumb = @"C:\photos\prive.jpg"; m.Liked.AddRange(new[] { a, b, b }); m.History.AddRange(new[] { b, a, c });
        m.Plays[a.Id] = 3; m.Plays[b.Id] = 9; m.Known[a.Id] = a; m.Known[b.Id] = b;
        m.Playlists.Add(new() { Id = "p", Name = "Distant", Note = "Autre", Tracks = new() { a, b, b },
            Pending = new() { new("À faire", "X", 0), new("Encore", "Y", 123) }, Missing = new() { "A", "B", "B" } });
        m.Playlists.Add(new() { Id = "q", Name = "Ici", Cover = "image.JPG", Tracks = new() { c, b } });
        m.Playlists.Add(new() { Id = "r", Name = "Vide", Cover = "../prive.jpg", Missing = new() { "Introuvable" } });
        m.Saved.AddRange(new[] { new Card { Id = "album", Title = "Là-bas" }, new Card { Id = "art", Kind = CardKind.Artist } });
        m.Touches[Pair(a, b)] = new(100, 200, 8, Moves.Mix, Extra.Loop); m.Touches[Pair(b, c)] = new(200, 300, 0, Moves.Cut, Extra.None);
        m.Searches.Add("privé"); m.Queue.Add(Song(97)); m.OfflineSingles.Add(Song(98)); m.OfflinePages.Add(new() { Tracks = new() { Song(99) } });
        m.Synced.Add("q"); var fx = s.Settings; fx.BassBoost = 1.8; fx.Speed = .8; fx.Reverb = .4; fx.Eq[3] = 4;
        fx.BassStyle = 1; fx.Crossfade = 9; fx.Normalize = false; fx.Dj = true; fx.DjWhere = 2; fx.DjMoves = 7;
        fx.Volume = .12; fx.CacheGb = 10; fx.OfflineMode = true; fx.WifiOnly = false;
        fx.FxPresets.Add(new() { Name = "Nuit", Bass = 2 }); fx.FxPresets.Add(new() { Name = "Jour", Speed = 1.2, Style = 1, Eq = fx.Eq });
        t.Ban(c, true);
        string folder = Path.Combine(Store.Dir, "couvertures"); Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "image.JPG"), new byte[] { 1, 2, 3 });
        Transfer.Export(s, t, stream);
        Ok(Transfer.Extension == ".hibiki" && stream.CanRead && a.Thumb != null && m.Liked.Count == 3, "export sans modifier la source ni fermer le flux");
        stream.Position = 0; using var zip = new ZipArchive(stream, ZipArchiveMode.Read, true);
        using var reader = new StreamReader(zip.GetEntry("bibliotheque.json")!.Open()); string json = reader.ReadToEnd();
        Ok(zip.Entries.Count == 2 && zip.GetEntry("couvertures/image.JPG") != null &&
           !new[] { "Volume", "CacheGb", "OfflineMode", "WifiOnly", "Searches", "Queue", "OfflinePages", "OfflineSingles", "Synced", "prive.jpg", Song(98).Id, Song(99).Id }.Any(x => json.Contains(x)),
           "le ZIP contient la bibliothèque et sa couverture, sans chemins ni données de l'appareil");
    }

    static void Import(MemoryStream stream)
    {
        var s = new Store(); var t = TasteOf(s); var m = s.M; var a = Song(1); var b = Song(2); var c = Song(3); var local = Song(4);
        try
        {
            a.Title = "Ma version"; s.Adopt(new[] { a, local }); m.Plays[a.Id] = 14; m.Plays[b.Id] = 2; m.Known[a.Id] = a;
            m.History.Add(local); m.History.Add(a); for (int i = 0; i < 297; i++) m.History.Add(Song(100 + i));
            var p = new Playlist { Id = "p", Name = "Ici", Note = "Chez moi", Tracks = new() { local, a }, Pending = new() { new("À faire", "X", 0) }, Missing = new() { "A" } };
            m.Playlists.Add(p); m.Playlists.Add(new() { Id = "r", Name = "Vide" });
            m.Saved.Add(new() { Id = "album", Title = "Mon album" });
            var touch = new Touch(23, 42, 16, Moves.Filter, Extra.Echo); m.Touches[Pair(a, b)] = touch;
            var fx = s.Settings; fx.FxPresets.Add(new() { Name = "nuit", Bass = .5 });
            string folder = Path.Combine(Store.Dir, "couvertures"); Directory.CreateDirectory(folder);
            string other = Path.Combine(folder, "image.JPG"); File.WriteAllText(other, "locale");
            stream.Position = 0; var bundle = Transfer.Read(stream, out var covers);
            Ok(bundle.Format == 1 && bundle.Made != default && covers.Count == 1 && bundle.Playlists[2].Cover == null, "date, version et couverture sûre");
            string before = JsonSerializer.Serialize(m); int changed = 0; s.Changed += () => changed++;
            var preview = Transfer.Compare(bundle, s);
            Ok(preview == new Transfer.Summary(1, 2, 3, 1, 1, true, true) && before == JsonSerializer.Serialize(m) && changed == 0 &&
               Directory.GetFiles(folder).Length == 1 && !File.Exists(Path.Combine(Store.Dir, "bibliotheque.json")), "aperçu fidèle, aucune écriture");
            var first = Transfer.Merge(bundle, covers, s, t, false, false); s.Flush();
            Ok(first == (preview with { Sound = false, Tastes = false }) && changed == 1 && fx.BassBoost == 0 && fx.FxPresets.Count > 1 && !t.IsBanned(c), "réglages du son et goûts laissés de côté sur demande, effets enregistrés repris");
            var backup = File.ReadAllText(Path.Combine(Store.Dir, "bibliotheque.avant-import.json"));
            Ok(JsonSerializer.Serialize(JsonSerializer.Deserialize<Store.Model>(backup)) == before, "sauvegarde exacte avant la fusion");
            Ok(s.IsLiked(b.Id) && m.Liked.Select(x => x.Id).SequenceEqual(new[] { a.Id, local.Id, b.Id }) && m.Liked[0] == a, "aimés ajoutés à la fin et index mis à jour");
            Ok(m.Playlists.Count == 3 && p.Name == "Ici" && p.Note == "Chez moi" && p.Tracks.Select(x => x.Id).SequenceEqual(new[] { local.Id, a.Id, b.Id }) &&
               p.Tracks[1] == a && p.Pending.Count == 2 && p.Missing.SequenceEqual(new[] { "A", "B" }) && m.Playlists[1].Missing.Count == 1, "identifiants, ordre, noms identiques et titres en attente ou absents");
            var q = m.Playlists.Single(x => x.Id == "q");
            Ok(q.Name == p.Name && q.Cover != null && File.ReadAllBytes(Path.Combine(folder, q.Cover)).SequenceEqual(new byte[] { 1, 2, 3 }) &&
               File.ReadAllText(other) == "locale", "couverture copiée sans écraser celle de l'appareil");
            Ok(m.History.Count == 300 && m.History[0] == local && m.History[^1].Id == b.Id && m.History.DistinctBy(x => x.Id).Count() == 300 &&
               m.Plays[a.Id] == 14 && m.Plays[b.Id] == 9 && m.Known[a.Id] == a && m.Known.ContainsKey(b.Id), "historique local prioritaire, compteurs maximum et fiches manquantes");
            Ok(m.Touches.Count == 2 && m.Touches[Pair(a, b)] == touch && m.Touches[Pair(b, c)].Style == Moves.Cut &&
               m.Saved.Count == 2 && m.Saved[0].Title == "Mon album", "retouches et cartes déjà présentes conservées");
            var next = Transfer.Merge(bundle, covers, s, t, true, true); s.Flush();
            Ok(next == new Transfer.Summary(0, 0, 0, 0, 0, true, true) && t.IsBanned(c) && fx.BassBoost == 1.8 && fx.Speed == .8 &&
               fx.Reverb == .4 && fx.Eq[3] == 4 && fx.BassStyle == 1 && fx.Crossfade == 9 && !fx.Normalize && fx.Dj && fx.DjWhere == 2 &&
               fx.DjMoves == 7 && fx.FxPresets.Count == 2 && fx.FxPresets[0].Bass == .5 && fx.FxPresets[1].Eq?[3] == 4, "goûts, réglages du son et préréglages par nom");
            Ok(fx.Volume == .7 && fx.CacheGb == 2 && !fx.OfflineMode && fx.WifiOnly && m.Queue.Count + m.Searches.Count + m.OfflineSingles.Count + m.OfflinePages.Count == 0, "réglages et téléchargements locaux intacts");
            var snapshot = JsonSerializer.Serialize(m); var tastes = JsonSerializer.Serialize(t.M);
            stream.Position = 0; var again = Transfer.Read(stream, out var images);
            Ok(Transfer.Compare(again, s) == next && Transfer.Merge(again, images, s, t, true, true) == next &&
               JsonSerializer.Serialize(m) == snapshot && JsonSerializer.Serialize(t.M) == tastes && Directory.GetFiles(folder).Length == 2, "relire et fusionner deux fois ne change rien");
            s.Flush(); Ok(new Store().IsLiked(b.Id), "les aimés survivent au redémarrage");
        }
        finally { s.Flush(); }
    }

    static MemoryStream Zip(string json, Action<ZipArchive>? extra = null)
    {
        var stream = new MemoryStream();
        using (var z = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            using (var entry = z.CreateEntry("bibliotheque.json", CompressionLevel.NoCompression).Open()) entry.Write(Encoding.UTF8.GetBytes(json));
            extra?.Invoke(z);
        }
        stream.Position = 0; return stream;
    }

    static void Refused(MemoryStream file, string what)
    {
        using (file)
        {
            try { Transfer.Read(file, out _); Ok(false, what + " accepté"); }
            catch (FormatException e) { Ok(e.Message.Length > 0, what + " refusé"); }
        }
    }

    static void Zeros(ZipArchive z, string name, int n)
    {
        using var entry = z.CreateEntry(name, CompressionLevel.Fastest).Open(); var zeros = new byte[65536];
        while (n > 0) { int k = Math.Min(zeros.Length, n); entry.Write(zeros, 0, k); n -= k; }
    }

    static void Traps()
    {
        const string empty = """{"Format":1,"Liked":[]}""";
        Refused(new MemoryStream(Encoding.UTF8.GetBytes("pas un zip")), "fichier ordinaire");
        foreach (var json in new[] { "{", "{}", """{"Liked":[]}""", """{"Format":1,"Autre":true}""", """{"Format":0,"Liked":[]}""",
            """{"Format":2}""", """{"Format":1,"Playlists":[{"Name":"Sans identifiant"}]}""" })
            Refused(Zip(json), "JSON " + json);
        var broken = Zip("""{"Format":1,"Liked":[{"Id":"abcdefghi_-"}]}""");
        var bytes = broken.GetBuffer(); int pos = bytes.AsSpan().IndexOf("abcdefghi_-"u8); bytes[pos] = (byte)'X';
        Refused(broken, "contenu altéré mais JSON toujours valide");
        foreach (var name in new[] { "../piege.png", "couvertures/../piege.png", @"couvertures/..\piege.png", "couvertures/C:piege.png",
            "couvertures/CON.jpg", "couvertures/a.png.exe", "couvertures/a.png:flux", "bibliotheque.json" })
            Refused(Zip(empty, z => z.CreateEntry(name)), name);
        Refused(Zip(empty, z => { for (int i = 0; i < 2000; i++) z.CreateEntry($"couvertures/{i}.jpg"); }), "ZIP de 2 001 entrées");
        Refused(Zip(empty, z => Zeros(z, "couvertures/x.webp", 8_000_001)), "couverture trop grosse");
        Refused(Zip(empty, z => { for (int i = 0; i < 25; i++) Zeros(z, $"couvertures/{i}.png", 8_000_000); }), "total décompressé trop grand");
        var huge = new MemoryStream();
        using (var z = new ZipArchive(huge, ZipArchiveMode.Create, true)) Zeros(z, "bibliotheque.json", 60_000_001);
        huge.Position = 0; Refused(huge, "bibliothèque trop grosse");
        Refused(Zip("{\"Format\":1,\"Playlists\":[" + string.Join(",", Enumerable.Repeat("{\"Id\":\"p\"}", 1001)) + "]}"), "plus de 1 000 playlists");
        Refused(Zip("{\"Format\":1,\"Liked\":[" + string.Join(",", Enumerable.Repeat("null", 200001)) + "]}"), "plus de 200 000 titres");
        string title = new string('a', 199) + "😀";
        using var tricky = Zip($$$"""
            {"Format":1,"Liked":[null,{"Id":"abcdefghi_-","Title":"{{{title}}}","Artist":null,"Seconds":-100,"Thumb":"file:///x"},
             {"Id":"1234567890!"},{"Id":"abcdefghijk\n"},{"Id":"../abcde123"},{"Id":null}],"Saved":null,
             "History":null,"Known":{"abcdefghi_-":{"Id":"12345678901"}},"Plays":{"../":10,"abcdefghi_-":-99},
             "Playlists":[null,{"Id":"liste","Cover":"../piege.png","Tracks":null,"Missing":null,"Pending":[null,{"Title":"A","Seconds":1e309}]}],
             "Touches":{"../":{},"abcdefghi_->abcdefghi_-":{"From":-1,"Style":1}},"Tastes":{"Songs":null,"Mix":null,"Others":null,"Muted":null},
             "Sound":{"BassBoost":99,"Speed":-1,"Reverb":1e309,"Crossfade":999,"DjWhere":-2,"DjMoves":255,"BassStyle":222,
             "Eq":[-30,55,1e309],"FxPresets":[null,{"Name":"X","Bass":99,"Speed":1e309,"Style":-4,"Reverb":99}]}}
            """);
        var b = Transfer.Read(tricky, out var covers); var song = b.Liked.Single(); var p = b.Playlists.Single(); var fx = b.Sound!;
        Ok(song.Title.Length == 199 && song.Artist == "" && song.Thumb == null && song.Seconds == 0 && b.Known.Count + b.Touches.Count == 0 &&
           b.Plays.Single().Value == 0 && p.Pending.Single().Seconds == 0, "identifiants stricts, durées finies, emoji entier");
        Ok(fx.BassBoost == Fx.MaxBass && fx.Speed == Fx.MinSpeed && fx.Reverb == 0 && fx.Crossfade == 12 && fx.DjWhere == 0 && fx.DjMoves == 63 &&
           fx.BassStyle == Fx.Styles.Count - 1 && fx.Eq.Length == 10 && fx.Eq[0] == -12 && fx.Eq[1] == 12 && fx.Eq.All(double.IsFinite) &&
           fx.FxPresets.Single() is { Bass: Fx.MaxBass, Speed: 1, Style: 0, Reverb: 1 }, "bornes du son, y compris les préréglages");
        var s = new Store(); var t = TasteOf(s);
        try
        {
            Transfer.Merge(b, covers, s, t, true, true);
            Ok(p.Cover == null && s.M.Playlists.Single().Cover == null && !File.Exists(Path.Combine(Store.Dir, "piege.png")) &&
               s.IsLiked(song.Id) && b.Tastes!.Songs.Count == 0, "listes nulles et nom de couverture piégé dans le JSON");
        }
        finally { s.Flush(); }
    }
}
