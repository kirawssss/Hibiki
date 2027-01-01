using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Hibiki.Core;

/// <summary>Une version plus récente publiée sur GitHub.</summary>
public sealed record Release(Version Version, string Notes, string Page, string Url, long Size, string Sha256);

/// <summary>Cherche et télécharge les nouvelles versions. Rien n'est installé ici : c'est toujours l'utilisateur qui décide.</summary>
public static class Updater
{
    /// <summary>Adresse d'essai, présente seulement dans les versions compilées pour tester la mise à jour.</summary>
    public static readonly string? Test = typeof(Updater).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "MajEssai")?.Value;
    static string Api => Test != null ? Test + "/latest" : "https://api.github.com/repos/kirawssss/Hibiki/releases/latest";
    static string Files => Test != null ? Test + "/" : "https://github.com/kirawssss/Hibiki/";
    static readonly HttpClient Http = Client();
    static HttpClient Client() { var h = new HttpClient(new SocketsHttpHandler()) { Timeout = TimeSpan.FromMinutes(15) }; h.DefaultRequestHeaders.UserAgent.ParseAdd("Hibiki"); return h; }

    public static Version Current { get { var v = typeof(Updater).Assembly.GetName().Version!; return new(v.Major, v.Minor, v.Build); } }

    /// <summary>La dernière version si elle est plus récente et contient <paramref name="asset"/>, sinon null.</summary>
    public static async Task<Release?> Look(string asset, CancellationToken ct = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); limit.CancelAfter(TimeSpan.FromSeconds(20));
        return Parse(await Http.GetStringAsync(Api, limit.Token).ConfigureAwait(false), asset, Current);
    }

    public static Release? Parse(string json, string asset, Version current)
    {
        var r = JsonNode.Parse(json); if (r == null || (bool?)r["draft"] == true || (bool?)r["prerelease"] == true) return null;
        if (!Version.TryParse(((string?)r["tag_name"] ?? "").TrimStart('v', 'V'), out var v) || v.Build < 0 || v <= current) return null;
        var a = r["assets"]?.AsArray().FirstOrDefault(x => (string?)x!["name"] == asset); if (a == null) return null;
        string sha = (string?)a["digest"] ?? "", url = (string?)a["browser_download_url"] ?? ""; long size = (long?)a["size"] ?? 0;
        if (!Regex.IsMatch(sha, "^sha256:[0-9a-fA-F]{64}$")) { Log.Write($"Mise à jour {v} ignorée : pas d'empreinte"); return null; }
        if (!url.StartsWith(Files, StringComparison.Ordinal) || size is <= 0 or > 300_000_000) { Log.Write($"Mise à jour {v} ignorée : fichier inattendu"); return null; }
        return new(v, Clean((string?)r["body"] ?? ""), (string?)r["html_url"] ?? "", url, size, sha[7..].ToLowerInvariant());
    }

    /// <summary>Notes de version sans la mise en forme de GitHub.</summary>
    static string Clean(string s)
    {
        s = Regex.Replace(s.Replace("\r", ""), @"\[([^\]]+)\]\([^)]+\)", "$1"); s = Regex.Replace(s, @"(\*\*|`)", ""); s = Regex.Replace(s, @"(?m)^#+\s*", ""); s = Regex.Replace(s, @"(?m)^\s*[-*]\s+", "•  ");
        int cut = s.IndexOf("\n---", StringComparison.Ordinal); if (cut >= 0) s = s[..cut]; // sous le trait : les consignes d'installation
        s = Regex.Replace(s, @"\n{3,}", "\n\n").Trim(); return s.Length > 1500 ? s[..1500] + "…" : s;
    }

    /// <summary>Télécharge dans <paramref name="dir"/> et vérifie l'empreinte. Un fichier déjà complet est réutilisé.</summary>
    public static async Task<string> Download(Release r, string dir, string asset, CancellationToken ct = default)
    {
        Directory.CreateDirectory(dir); var file = Path.Combine(dir, asset); if (Valid(file, r)) return file; var part = file + ".part";
        using (var m = await Http.GetAsync(r.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            m.EnsureSuccessStatusCode(); await using var from = await m.Content.ReadAsStreamAsync(ct).ConfigureAwait(false); await using var to = File.Create(part); var b = new byte[81920]; long n = 0; int k;
            while ((k = await from.ReadAsync(b, ct).ConfigureAwait(false)) > 0) { if ((n += k) > r.Size) throw new InvalidDataException("Fichier plus gros que prévu"); await to.WriteAsync(b.AsMemory(0, k), ct).ConfigureAwait(false); }
        }
        if (!Valid(part, r)) { File.Delete(part); throw new InvalidDataException("L'empreinte du fichier ne correspond pas"); }
        File.Move(part, file, true); return file;
    }

    /// <summary>À refaire juste avant d'installer : le fichier a pu changer entre-temps.</summary>
    public static bool Valid(string file, Release r)
    {
        try { if (!File.Exists(file) || new FileInfo(file).Length != r.Size) return false; using var s = File.OpenRead(file); return Convert.ToHexString(SHA256.HashData(s)).Equals(r.Sha256, StringComparison.OrdinalIgnoreCase); }
        catch (IOException) { return false; }
    }
}
