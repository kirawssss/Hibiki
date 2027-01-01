using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Hibiki.Core;
using SkiaSharp;

namespace Hibiki.UI;

/// <summary>Pochettes : demandées à la bonne taille, décodées hors du fil de l'interface, gardées en mémoire et sur disque.</summary>
public static class Images
{
    static readonly Dictionary<string, LinkedListNode<(string key, Bitmap img)>> Map = new(); static readonly LinkedList<(string key, Bitmap img)> Order = new();
    static readonly Dictionary<string, Task<Bitmap?>> Busy = new(); static readonly SemaphoreSlim Gate = new(6);
    static string Dir => Path.Combine(Store.Dir, "pochettes");
    static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)));

    public static string? Sized(string? url, int px)
    {
        if (url == null || (!url.Contains("googleusercontent.com") && !url.Contains("ggpht.com"))) return url;
        int eq = url.LastIndexOf('='); if (eq < 0) return url; var opt = url[eq..];
        if (Regex.IsMatch(opt, @"^=w\d+-h\d+")) return url[..eq] + Regex.Replace(opt, @"^=w\d+-h\d+", $"=w{px}-h{px}");
        return Regex.IsMatch(opt, @"^=s\d+") ? url[..eq] + "=s" + px : url;
    }

    public static Bitmap? Cached(string? url, int px)
    {
        if (Sized(url, px) is not { } u || !Map.TryGetValue(u + "|" + px, out var n)) return null; Order.Remove(n); Order.AddFirst(n); return n.Value.img;
    }

    /// <summary>À appeler depuis le fil de l'interface.</summary>
    public static async Task<Bitmap?> Get(string? url, int px)
    {
        if (Cached(url, px) is { } hit) return hit; var u = Sized(url, px); if (u == null) return null; var key = u + "|" + px;
        if (!Busy.TryGetValue(key, out var t)) Busy[key] = t = Task.Run(async () => { try { return await Bytes(u).ConfigureAwait(false) is { } d ? Bitmap.DecodeToHeight(new MemoryStream(d), px) : null; } catch (Exception e) { Log.Write("Pochette", e); return null; } });
        var img = await t; Busy.Remove(key);
        if (img != null && !Map.ContainsKey(key)) { Map[key] = Order.AddFirst((key, img)); while (Order.Count > 90) { Map.Remove(Order.Last!.Value.key); Order.RemoveLast(); } }
        return img;
    }

    static async Task<byte[]?> Bytes(string url)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Path.IsPathRooted(url)) return await File.ReadAllBytesAsync(url).ConfigureAwait(false);
            var file = Path.Combine(Dir, Hash(url)); foreach (var f in new[] { file, Kept(url) }) if (File.Exists(f)) return await File.ReadAllBytesAsync(f).ConfigureAwait(false);
            if (YtMusic.Blocked()) return null; var data = await YtMusic.Http.GetByteArrayAsync(url).ConfigureAwait(false);
            Directory.CreateDirectory(Dir); try { await File.WriteAllBytesAsync(file, data).ConfigureAwait(false); } catch (IOException) { } return data;
        }
        finally { Gate.Release(); }
    }

    static string Kept(string url) { int eq = url.LastIndexOf('='); return Path.Combine(Store.Dir, "hors-ligne", "images", Hash(eq > 0 && url.Contains("google") ? url[..eq] : url)); }

    /// <summary>Garde la pochette d'un titre hors ligne, en une seule taille.</summary>
    public static async Task Keep(string? url)
    {
        if (url == null || File.Exists(Kept(url))) return;
        try { var d = await YtMusic.Http.GetByteArrayAsync(Sized(url, 600)).ConfigureAwait(false); Directory.CreateDirectory(Path.GetDirectoryName(Kept(url))!); await File.WriteAllBytesAsync(Kept(url), d).ConfigureAwait(false); }
        catch (Exception e) { Log.Write("Pochette hors ligne", e); }
    }

    public static void TrimDisk()
    {
        try { var d = new DirectoryInfo(Dir); if (!d.Exists) return; var files = d.GetFiles(); if (files.Length < 2500) return; foreach (var f in files.OrderBy(f => f.LastWriteTimeUtc).Take(files.Length - 1800)) f.Delete(); }
        catch (Exception e) { Log.Write("Nettoyage des pochettes", e); }
    }

    /// <summary>Les miniatures vidéo 4:3 ont des bandes noires en haut et en bas : on les coupe.</summary>
    public static ImageBrush Brush(Bitmap b, string url)
    {
        var i = new ImageBrush(b) { Stretch = Stretch.UniformToFill }; var s = b.PixelSize; if (url.Contains("ytimg") && Math.Abs(s.Width / (double)s.Height - 4 / 3.0) < .03) i.SourceRect = new RelativeRect(0, .127, 1, .746, RelativeUnit.Relative); return i;
    }

    // ---- couleurs tirées de la pochette ----

    public static readonly (Color a, Color b) Plain = (Color.Parse("#A78BFA"), Color.Parse("#F08BF4"));
    public static async Task<(Color a, Color b)> Mood(string? url) { try { return Sized(url, 120) is { } u && await Task.Run(() => Bytes(u)) is { } d ? await Task.Run(() => Make(d)) : Plain; } catch (Exception e) { Log.Write("Couleurs", e); return Plain; } }

    static (Color, Color) Make(byte[] data)
    {
        using var full = SKBitmap.Decode(data); if (full == null) return Plain; using var s = full.Resize(new SKImageInfo(48, 48, SKColorType.Bgra8888), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)); if (s == null) return Plain;
        var score = new double[24]; var sum = new double[24, 3];
        foreach (var c in s.Pixels)
        {
            c.ToHsl(out var h, out var ss, out var l); double k = ss * ss / 1e4 * Math.Max(0, 1 - Math.Abs(l / 100 - .55) * 1.9); int b = (int)(h / 15) % 24; score[b] += k; sum[b, 0] += c.Red * k; sum[b, 1] += c.Green * k; sum[b, 2] += c.Blue * k;
        }
        int best = Array.IndexOf(score, score.Max()); if (score[best] < 18) return (Color.Parse("#D8D2EA"), Color.Parse("#C4B5FD"));
        new SKColor((byte)(sum[best, 0] / score[best]), (byte)(sum[best, 1] / score[best]), (byte)(sum[best, 2] / score[best])).ToHsl(out var hh, out var sat, out _);
        sat = Math.Clamp(sat * 1.1f, 45, 90); float li = hh is > 210 and < 290 ? 76 : 68; Color C(float h) { var c = SKColor.FromHsl(h % 360, sat, li); return Color.FromRgb(c.Red, c.Green, c.Blue); } return (C(hh), C(hh + 42));
    }
}

/// <summary>Pochette arrondie qui se charge toute seule.</summary>
public sealed class Cover : Border
{
    string? _url; readonly int _px; readonly Glyph _empty;
    public Cover(string? url, double size, double radius = 10, int px = 160, string glyph = Ico.Music)
    {
        _px = px; if (size > 0) Width = Height = size; CornerRadius = new(radius); Background = Ui.Soft; ClipToBounds = true; Child = _empty = new Glyph(glyph, Math.Max(20, size * .4), Ui.Ink3) { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }; Url = url;
    }
    public string? Url { get => _url; set { if (_url == value && _url != null) return; _url = value; Load(); } }
    async void Load()
    {
        var u = _url; _empty.IsVisible = u == null; if (u == null) { Background = Ui.Soft; return; }
        if (Images.Cached(u, _px) is { } hit) { Background = Images.Brush(hit, u); return; }
        var b = await Images.Get(u, _px); if (_url != u) return; if (b == null) { _empty.IsVisible = true; Background = Ui.Soft; return; }
        var br = Images.Brush(b, u); br.Opacity = 0; Background = br; Ui.Tween(this, 240, k => br.Opacity = k);
    }
}
