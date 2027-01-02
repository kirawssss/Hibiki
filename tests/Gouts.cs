using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Threading.Tasks;
using Hibiki.Core;
/// <summary>Auditeurs simulés sur un catalogue inventé, sans réseau.</summary>
static class Gouts
{
    sealed class World
    {
        public readonly List<Track> All = new(); public readonly Random R; public int Calls; readonly Dictionary<string, int> _g = new();
        public World(int seed) { R = new Random(seed); for (int g = 0; g < 8; g++) for (int a = 0; a < 12; a++) for (int s = 0; s < 30; s++) { var t = new Track { Id = $"{g}-{a}-{s}", Title = $"morceau {g}{a:00}{s:00}", Artist = $"artiste {g}x{a:00}", Seconds = 200 }; All.Add(t); _g[t.Id] = g; } }
        public int G(Track t) => _g[t.Id];
        // Radio : huit titres sur dix du même genre, le reste ailleurs.
        public Task<List<Track>> Radio(string id) { Calls++; int g = _g[id]; var same = All.Where(t => G(t) == g && t.Id != id).OrderBy(_ => R.Next()).Take(40); var far = All.Where(t => G(t) != g).OrderBy(_ => R.Next()).Take(10); return Task.FromResult(same.Concat(far).OrderBy(_ => R.Next()).Select(t => t.Copy()).ToList()); }
    }
    static (Taste t, Store s, World w, DateTime[] now) New(int seed, int history, params int[] loves)
    {
        Store.Dir = Path.Combine(Path.GetTempPath(), "hibiki-tests", "g" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Store.Dir); var w = new World(seed); var s = new Store(); foreach (var t in w.All.Where(t => loves.Contains(w.G(t))).OrderBy(_ => w.R.Next()).Take(history)) s.Played(t.Copy());
        var now = new[] { new DateTime(2027, 1, 1, 8, 0, 0) }; var x = new Taste(s, w.Radio, seed); x.Now = () => now[0]; return (x, s, w, now);
    }
    public static async Task<int> Run()
    {
        int bad = 0; void Ok(bool c, string m) { if (!c) bad++; Console.WriteLine((c ? "ok    " : "ECHEC ") + m); } const int N = 25;
        // 1. Départ avec 20 titres : ce qui est proposé plaît-il ?
        double good = 0; int tot = 0, calls = 0; for (int i = 0; i < N; i++) { var (t, s, w, _) = New(i, 20, 1, 4); await t.Refresh(); good += t.M.Mix.Count(x => w.G(x) is 1 or 4); tot += t.M.Mix.Count; calls = Math.Max(calls, w.Calls); } Ok(good / tot >= .7 && tot == 30 * N && calls <= 6, $"départ avec 20 écoutes : {good / tot:0 %} de titres au goût de l'auditeur, {tot / N} titres, {calls} demandes");
        // 2. Huit heures d'affilée, avec ce que l'auditeur passe ou écoute.
        double share = 0, liked = 0; int rep = 0, near = 0, maxCalls = 0, n2 = 0;
        for (int i = 0; i < N; i++)
        {
            var (t, s, w, now) = New(100 + i, 20, 2); var q = new List<Track> { s.M.History[0].Copy() }; int at = 0, lo = 0; var last = new Dictionary<string, DateTime>();
            while (now[0].Hour < 16 && now[0].Day == 1) { if (q.Count - at <= 2) q.AddRange(await t.Continue(q, 6)); if (at >= q.Count) break; var c = q[at++]; var k = t.Key(c); if (last.ContainsKey(k)) rep++; if (at > 1 && q[at - 2].Artist == c.Artist) near++; bool like = w.G(c) == 2; now[0] = now[0].AddSeconds(like ? 200 : 9); last[k] = now[0]; t.Heard(c, like ? 200 : 9, 200, like ? Leave.Ended : Leave.Skipped); n2++; if (like) lo++; }
            liked += lo; maxCalls = Math.Max(maxCalls, w.Calls);
        }
        Ok(rep == 0 && near <= n2 * .01, $"huit heures : {n2 / N} titres par journée, {rep} répétition, {near} fois le même artiste d'affilée"); Ok(liked / n2 >= .75, $"huit heures : {liked / n2:0 %} de titres aimés"); Ok(maxCalls <= 30, $"huit heures : {maxCalls} demandes à YouTube au maximum");
        // 3. Un mois d'écoute : les favoris reviennent, mais pas tout le temps.
        { var (t, s, w, now) = New(7, 20, 3); foreach (var f in w.All.Where(x => w.G(x) == 3).Take(15)) s.M.Liked.Add(f.Copy()); var cnt = new Dictionary<string, int>(); int total = 0, perDay = 0;
          for (int d = 0; d < 30; d++) { now[0] = new DateTime(2027, 1, 1, 18, 0, 0).AddDays(d); await t.Refresh(true); var today = new Dictionary<string, int>(); foreach (var c in t.M.Mix.Take(25)) { bool like = w.G(c) == 3; t.Heard(c, like ? 200 : 9, 200, like ? Leave.Ended : Leave.Skipped); now[0] = now[0].AddSeconds(like ? 200 : 9); var k = t.Key(c); cnt[k] = cnt.GetValueOrDefault(k) + 1; today[k] = today.GetValueOrDefault(k) + 1; total++; } perDay = Math.Max(perDay, today.Values.DefaultIfEmpty().Max()); }
          Ok(perDay == 1 && cnt.Values.Max() <= 15 && cnt.Count >= 100, $"un mois : {total} écoutes, {cnt.Count} morceaux différents, le plus joué {cnt.Values.Max()} fois, {perDay} fois par jour au plus"); }
        // 4. Réglage connus / découvertes.
        double[] got = new double[2]; for (int e = 0; e < 2; e++) { int a = 0, b = 0; for (int i = 0; i < N; i++) { var (t, s, w, _) = New(200 + i, 60, 1, 4); s.Settings.Discovery = e; await t.Refresh(); a += t.M.MixNew; b += t.M.Mix.Count; } got[e] = a / (double)b; } Ok(Math.Abs(got[0] - .1) <= .06 && Math.Abs(got[1] - .5) <= .06, $"découvertes : {got[0]:0 %} au minimum, {got[1]:0 %} au maximum");
        // 5. Changement de goût.
        double turn = 0; for (int i = 0; i < N; i++) { var (t, s, w, now) = New(300 + i, 30, 1); foreach (var x in s.M.History.ToList()) t.Heard(x, 200, 200, Leave.Ended); now[0] = now[0].AddDays(30); foreach (var x in w.All.Where(x => w.G(x) == 6).OrderBy(_ => w.R.Next()).Take(20)) t.Heard(x.Copy(), 200, 200, Leave.Ended); now[0] = now[0].AddHours(24); await t.Refresh(true); turn += t.M.Mix.Count(x => w.G(x) == 6) / (double)t.M.Mix.Count; } Ok(turn / N >= .6, $"goût qui change : {turn / N:0 %} du nouveau style après 20 écoutes");
        // 6. Hors ligne avec douze titres.
        { var (t, s, w, now) = New(9, 0); s.M.OfflineSingles = w.All.Take(300).Where((_, i) => i % 25 == 0).ToList(); var ids = s.M.OfflineSingles.Select(x => x.Id).ToHashSet(); t.Offline = () => true; t.Usable = x => ids.Contains(x.Id); var q = new List<Track> { s.M.OfflineSingles[0] }; int gap = 99; for (int i = 0; i < 100; i++) { if (q.Count - i <= 2) q.AddRange(await t.Continue(q, 6)); int prev = i == 0 ? -1 : q.FindLastIndex(i - 1, x => x.Id == q[i].Id); if (i > 0 && prev >= 0) gap = Math.Min(gap, i - prev); now[0] = now[0].AddSeconds(200); t.Heard(q[i], 200, 200, Leave.Ended); } Ok(q.Count >= 100 && q.All(x => ids.Contains(x.Id)) && w.Calls == 0 && gap >= 5, $"hors ligne : {q.Count} titres enchaînés avec 12 téléchargés, aucune demande, au moins {gap} titres entre deux reprises"); }
        // 7. Versions d'un même morceau.
        { var (t, _, _, _) = New(1, 0); int id = 0; Track T(string a, string b) => new() { Id = "v" + id++, Title = a, Artist = b }; (Track, Track)[] yes = { (T("VHS", "Mattyeux et Videoclub"), T("VHS (sped up version)", "Videoclub et Mattyeux")), (T("Get Lucky", "Daft Punk"), T("Get Lucky (Radio Edit - feat. Pharrell Williams and Nile Rodgers)", "Daft Punk, Pharrell Williams et Nile Rodgers")), (T("STAY (Official Video)", "The Kid LAROI et Justin Bieber"), T("STAY", "The Kid LAROI")), (T("Creep - Live at Reading", "Radiohead"), T("Creep", "Radiohead")), (T("Blinding Lights", "The Weeknd"), T("Blinding Lights [Remix]", "The Weeknd et ROSALÍA")), (T("Été avec toi", "Adèle Castillon"), T("Ete avec toi slowed + reverb", "Adele Castillon")), (T("Bohemian Rhapsody - 2011 Remaster", "Queen"), T("Bohemian Rhapsody", "Queen")), (T("夜に駆ける", "YOASOBI"), T("夜に駆ける (Live)", "YOASOBI")) };
          (Track, Track)[] no = { (T("Live Forever", "Oasis"), T("Forever", "Oasis")), (T("Intro", "The xx"), T("Intro", "Alt-J")), (T("One More Time", "Daft Punk"), T("One More Night", "Maroon 5")), (T("Part I", "Artiste"), T("Part II", "Artiste")), (T("Video Games", "Lana Del Rey"), T("Games", "Lana Del Rey")), (T("Remix to Ignition", "R"), T("Ignition", "R")), (T("夜に駆ける", "YOASOBI"), T("群青", "YOASOBI")) };
          var miss = yes.Where(p => t.Key(p.Item1) != t.Key(p.Item2)).Select(p => p.Item2.Title).ToList(); var wrong = no.Where(p => t.Key(p.Item1) == t.Key(p.Item2)).Select(p => p.Item1.Title).ToList(); Ok(miss.Count == 0 && wrong.Count == 0, $"versions : {yes.Length - miss.Count}/{yes.Length} reconnues, {wrong.Count} confusion {string.Join(" ; ", miss.Concat(wrong))}"); }
        // 8. Signaux : sauts, pauses, plafond, bannissement, relecture du fichier.
        { var (t, s, w, now) = New(3, 0); var a = w.All[0]; var b = w.All[20]; var c = w.All[40]; for (int i = 0; i < 9; i++) t.Heard(a, 200, 200, Leave.Ended); t.Heard(b, 5, 200, Leave.Skipped); t.Heard(c, 5, 200, Leave.Other); bool caps = Math.Abs(t.M.Songs[t.Key(a)].Weight - 4) < .01, skip = t.Resting(t.Key(b)) && t.M.Songs[t.Key(b)].Weight < 0, neutral = !t.Resting(t.Key(c)); t.Ban(a, true); var again = new Taste(s, w.Radio, 1) { Now = () => now[0].AddDays(90) }; Ok(caps && skip && neutral && again.IsBanned(a) && again.Resting(again.Key(a)), "signaux : plafond par jour, titre passé, arrêt neutre, « ne plus recommander » gardé après redémarrage"); }
        // 9. Après écoute, « Pour toi » se renouvelle sans nouvelle demande ; oublier pendant une demande ne laisse rien revenir.
        { var (t, s, w, now) = New(5, 30, 2); await t.Refresh(); int c0 = w.Calls; var heard = t.M.Mix.Take(8).ToList(); foreach (var x in heard) t.Heard(x, 200, 200, Leave.Ended); await t.Refresh(); var keys = t.M.Mix.Select(t.Key).ToList(); Ok(w.Calls == c0 && t.M.Mix.Count == 30 && keys.Distinct().Count() == 30 && !heard.Any(x => keys.Contains(t.Key(x))), "« Pour toi » remplace ce qui vient d'être entendu, sans demande");
          var gate = new TaskCompletionSource<List<Track>>(); var slow = new Taste(s, _ => gate.Task, 2); slow.M.Day = default; slow.Radios.Clear(); var job = slow.Refresh(true); slow.Forget(); gate.SetResult(w.All.Take(20).ToList()); await job; Ok(slow.Radios.Count == 0 && slow.M.Mix.Count == 0 && slow.M.Songs.Count == 0, "oublier pendant une demande : rien ne revient"); }
        // 10. Montré mais jamais écouté : ça ne doit pas revenir tout de suite, même en renouvelant chaque jour.
        {
            double again = 0, same = 0; int n = 0; for (int i = 0; i < N; i++)
            {
                var (t, s, w, now) = New(600 + i, 40, 1, 3); await t.Refresh(); var before = t.M.Mix.Select(t.Key).ToHashSet(); var ever = before.ToHashSet(); t.Seen(Choice.Mix);
                for (int d = 0; d < 6; d++) { now[0] = now[0].AddHours(24); await t.Refresh(); t.Seen(Choice.Mix); var l = t.M.Mix.Select(t.Key).ToList(); again += l.Count(before.Contains); n += l.Count; before = l.ToHashSet(); if (l.Count != 30 || l.Distinct().Count() != 30) same++; }
            }
            Ok(again / n < .1 && same == 0, $"montré sans être écouté : {again / n:0.0 %} de titres repris d'une sélection à la suivante, toujours 30 titres");
            var (t2, s2, w2, now2) = New(650, 40, 1); await t2.Refresh(); var left = t2.M.Mix.ToList(); now2[0] = now2[0].AddHours(24); await t2.Refresh(); Ok(left.All(x => !t2.Overseen(t2.Key(x))), "jamais affiché : aucune pénalité"); t2.Seen(Choice.Mix); var one = t2.M.Mix[3]; t2.Heard(one, 200, 200, Leave.Ended); now2[0] = now2[0].AddHours(24); await t2.Refresh(); Ok(!t2.Overseen(t2.Key(one)), "montré puis écouté : aucune pénalité");
        }
        // 11. Les autres choix tiennent leur promesse.
        {
            int wrong = 0, few = 0, near2 = 0; double sur = 0, tot2 = 0; for (int i = 0; i < N; i++)
            {
                var (t, s, w, now) = New(700 + i, 40, 1, 3); foreach (var x in s.M.Liked.Take(20)) t.Heard(x, 200, 200, Leave.Ended); now[0] = now[0].AddHours(30); var mine = s.M.Liked.Concat(s.M.History).Select(t.Key).ToHashSet(); var arts = s.M.Liked.Concat(s.M.History).Select(x => x.Artist).ToHashSet();
                foreach (Choice c in Enum.GetValues<Choice>()) { var l = await t.Select(c); if (l.Count < 20) few++; foreach (var x in l) { bool own = mine.Contains(t.Key(x)); if (c == Choice.Known && !own || c == Choice.New && own || c == Choice.Never && t.M.Songs.TryGetValue(t.Key(x), out var g) && g.Plays.Count > 0) wrong++; if (c == Choice.Surprise) { tot2++; if (arts.Contains(x.Artist)) sur++; } } for (int k = 1; k < l.Count; k++) if (l[k].Artist == l[k - 1].Artist) near2++; var b = await t.Select(c); if (!b.SequenceEqual(l)) wrong++; }
            }
            Ok(wrong == 0, $"choix de « Pour toi » : {wrong} titre hors sujet"); Ok(few == 0 && sur == 0, $"choix de « Pour toi » : {few} liste trop courte, {sur} artiste connu dans « Surprends-moi » sur {tot2}");
        }
        // 12. Artiste mis de côté, puis transfert des goûts.
        {
            var (t, s, w, now) = New(800, 40, 1); await t.Refresh(); var a = t.M.Mix[0]; t.Mute(a, 30); bool gone = t.M.Mix.All(x => x.Artist != a.Artist); for (int d = 0; d < 5; d++) { now[0] = now[0].AddDays(5); await t.Refresh(true); gone &= t.M.Mix.All(x => x.Artist != a.Artist); } Ok(gone && t.IsMuted(a), "artiste mis de côté : absent pendant 30 jours"); now[0] = now[0].AddDays(6); t.Pick(5); Ok(!t.IsMuted(a) && t.M.Muted.Count == 0, "puis il peut revenir");
            foreach (var x in w.All.Where(x => w.G(x) == 1).Take(10)) t.Heard(x, 200, 200, Leave.Ended); t.Ban(w.All[0], true); var (o, _, _, now3) = New(801, 0); now3[0] = now[0]; o.Absorb(t.M); int c1 = o.M.Songs.Count; var w1 = o.M.Songs.Values.Sum(x => x.Weight); int p1 = o.M.Songs.Values.Sum(x => x.Plays.Count); o.Absorb(t.M); Ok(c1 > 0 && o.M.Songs.Count == c1 && o.M.Songs.Values.Sum(x => x.Weight) == w1 && o.M.Songs.Values.Sum(x => x.Plays.Count) == p1 && o.IsBanned(w.All[0]), $"goûts repris d'un autre appareil ({c1} titres), deux fois sans rien changer");
        }
        Console.WriteLine(bad == 0 ? "GOUTS : TOUT EST BON" : bad + " ECHEC(S)"); return bad;
    }
}
