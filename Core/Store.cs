using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace Hibiki.Core;

/// <summary>Tout ce qui appartient à l'utilisateur : titres aimés, playlists, historique, réglages.</summary>
public sealed class Store
{
    public sealed class Model
    {
        public Settings Settings { get; set; } = new();
        public List<Track> Liked { get; set; } = new();
        public List<Playlist> Playlists { get; set; } = new();
        public List<Card> Saved { get; set; } = new();
        public List<Track> History { get; set; } = new();
        public Dictionary<string, int> Plays { get; set; } = new();
        public List<string> Searches { get; set; } = new();
        public List<Track> Queue { get; set; } = new();
        public int QueueIndex { get; set; } = -1;
        /// <summary>Enchaînements retouchés à la main, rangés par paire de titres « a>b ».</summary>
        public Dictionary<string, Hibiki.Audio.Touch> Touches { get; set; } = new();
        public double Position { get; set; }
        public List<Track> OfflineSingles { get; set; } = new();
        public List<string> Synced { get; set; } = new();
        public List<OfflinePage> OfflinePages { get; set; } = new();
        /// <summary>Fiches des titres écoutés, pour « Tes plus écoutés ».</summary>
        public Dictionary<string, Track> Known { get; set; } = new();
    }

    public static string Dir { get; set; } = Path.Combine(AppContext.BaseDirectory, "donnees");
    static string FilePath => Path.Combine(Dir, "bibliotheque.json");

    public Model M { get; private set; } = new();
    public Settings Settings => M.Settings;
    public event Action? Changed;

    HashSet<string> _liked = new();
    readonly object _io = new();
    readonly Timer _timer;
    static readonly JsonSerializerOptions Opt = new() { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public Store()
    {
        Directory.CreateDirectory(Dir);
        _timer = new Timer(_ => Flush());
        M = Read(FilePath) ?? Read(FilePath + ".bak") ?? new Model();
        _liked = M.Liked.Select(t => t.Id).ToHashSet();
    }

    static Model? Read(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<Model>(File.ReadAllText(path)) : null; }
        catch (Exception e)
        {
            Log.Write("Lecture de " + path, e);
            // On garde le fichier abîmé de côté au lieu de l'écraser à la prochaine sauvegarde.
            try { File.Copy(path, path + ".abime", true); } catch { }
            return null;
        }
    }

    long _stamp, _written;

    /// <summary>À appeler depuis le fil de l'interface : la copie est prise tout de suite, l'écriture est différée.</summary>
    public void Save(bool notify = false)
    {
        _dirty = true;
        _timer.Change(800, Timeout.Infinite);
        if (notify) Changed?.Invoke();
    }
    volatile bool _dirty;
    int _failed; /// <summary>Deux essais ratés de suite : l'utilisateur doit le savoir (fil quelconque).</summary>
    public event Action? SaveFailed;
    public Func<Func<string>, string>? OnUi { get; set; }

    public void Flush()
    {
        if (!_dirty) return;
        long at = 0;
        try
        {
            // La copie se prend avant le verrou : attendre l'interface en le tenant bloquerait la fermeture.
            string Snap() { _dirty = false; at = ++_stamp; return JsonSerializer.Serialize(M, Opt); }
            var text = OnUi != null ? OnUi(Snap) : Snap();
            lock (_io)
            {
                if (at <= _written) return; // une copie plus récente est déjà enregistrée
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, text);
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath + ".bak");
                else File.Move(tmp, FilePath);
                _written = at; _failed = 0;
            }
        }
        catch (Exception e) { _dirty = true; Log.Write("Sauvegarde", e); int n; lock (_io) n = at > 0 && at <= _written ? 0 : ++_failed; if (n == 1) _timer.Change(3000, Timeout.Infinite); else if (n == 2) SaveFailed?.Invoke(); }
    }

    public bool IsLiked(string id) => _liked.Contains(id);

    public bool ToggleLike(Track t)
    {
        bool on = _liked.Add(t.Id);
        if (on) M.Liked.Insert(0, t.Mine());
        else { _liked.Remove(t.Id); M.Liked.RemoveAll(x => x.Id == t.Id); }
        Save(true);
        return on;
    }

    /// <summary>Raccourcit un nom sans couper un emoji en deux.</summary>
    public static string Cut(string s, int max) { s = s.Trim(); if (s.Length <= max) return s; if (char.IsHighSurrogate(s[max - 1])) max--; return s[..max].TrimEnd(); }

    /// <summary>Ajoute des titres aimés venus d'un autre appareil, après ceux d'ici.</summary>
    public int Adopt(IEnumerable<Track> liked) { int n = 0; foreach (var t in liked) if (_liked.Add(t.Id)) { M.Liked.Add(t.Mine()); n++; } return n; }

    public void Played(Track t)
    {
        M.History.RemoveAll(x => x.Id == t.Id);
        M.History.Insert(0, t.Mine());
        if (M.History.Count > 300) M.History.RemoveRange(300, M.History.Count - 300);
        Save();
    }

    /// <summary>Une vraie écoute : au moins trente secondes ou la moitié du titre.</summary>
    public void Counted(Track t)
    {
        M.Plays[t.Id] = M.Plays.GetValueOrDefault(t.Id) + 1; M.Known[t.Id] = t.Mine();
        if (M.Known.Count > 1500) foreach (var k in M.Known.Keys.OrderBy(k => M.Plays.GetValueOrDefault(k)).Take(300).ToList()) { M.Known.Remove(k); M.Plays.Remove(k); }
        Save();
    }

    public List<Track> MostPlayed(int n) => M.History.Concat(M.Known.Values).DistinctBy(t => t.Id).Where(t => M.Plays.GetValueOrDefault(t.Id) > 1).OrderByDescending(t => M.Plays[t.Id]).Take(n).ToList();

    public void Searched(string q)
    {
        M.Searches.RemoveAll(x => x.Equals(q, StringComparison.CurrentCultureIgnoreCase));
        M.Searches.Insert(0, q);
        if (M.Searches.Count > 12) M.Searches.RemoveRange(12, M.Searches.Count - 12);
        Save();
    }
}

public static class Log
{
    static readonly object L = new();
    static string Chain(Exception? e) { var s = ""; for (int i = 0; e != null && i < 4; i++, e = e.InnerException) s += (i == 0 ? " : " : " <- ") + e.GetType().Name + " " + e.Message; return s; }
    public static string Tail(int lines) { try { var l = File.ReadAllLines(Path.Combine(Store.Dir, "journal.txt")); return string.Join("\n", l[Math.Max(0, l.Length - lines)..]); } catch (IOException) { return ""; } }
    public static void Write(string what, Exception? e = null)
    {
        if (!OperatingSystem.IsWindows()) Console.Error.WriteLine($"Hibiki: {what} {e}"); // journal du téléphone
        try
        {
            lock (L)
            {
                var f = Path.Combine(Store.Dir, "journal.txt");
                Directory.CreateDirectory(Store.Dir);
                if (File.Exists(f) && new FileInfo(f).Length > 500_000) File.Delete(f);
                File.AppendAllText(f, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {what}{Chain(e)}\n");
            }
        }
        catch { }
    }
}
