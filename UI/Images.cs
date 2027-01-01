using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Hibiki.Core;

namespace Hibiki.UI;

/// <summary>Pochettes : demandées à la bonne taille, décodées hors du fil de l'interface, gardées en mémoire et sur disque.</summary>
public static class Images
{
    static readonly Dictionary<string, LinkedListNode<(string key, BitmapSource img)>> Map = new();
    static readonly LinkedList<(string key, BitmapSource img)> Order = new();
    static readonly Dictionary<string, Task<BitmapSource?>> Busy = new();
    static readonly SemaphoreSlim Gate = new(8);
    static string Dir => Path.Combine(Store.Dir, "pochettes");

    public static string? Sized(string? url, int px)
    {
        if (url == null) return null;
        if (!url.Contains("googleusercontent.com") && !url.Contains("ggpht.com")) return url;
        int eq = url.LastIndexOf('=');
        if (eq < 0) return url;
        var opt = url[eq..];
        if (Regex.IsMatch(opt, @"^=w\d+-h\d+")) return url[..eq] + Regex.Replace(opt, @"^=w\d+-h\d+", $"=w{px}-h{px}");
        return Regex.IsMatch(opt, @"^=s\d+") ? url[..eq] + "=s" + px : url;
    }

    public static BitmapSource? Cached(string key)
    {
        if (!Map.TryGetValue(key, out var n)) return null;
        Order.Remove(n); Order.AddFirst(n);
        return n.Value.img;
    }

    /// <summary>À appeler depuis le fil de l'interface.</summary>
    public static async Task<BitmapSource?> Get(string? url, int px)
    {
        var u = Sized(url, px); if (u == null) return null;
        var key = u + "|" + px;
        if (Cached(key) is { } hit) return hit;
        if (!Busy.TryGetValue(key, out var t)) Busy[key] = t = Task.Run(() => Load(u, px));
        var img = await t;
        Busy.Remove(key);
        if (img != null && !Map.ContainsKey(key))
        {
            Map[key] = Order.AddFirst((key, img));
            while (Order.Count > 110) { Map.Remove(Order.Last!.Value.key); Order.RemoveLast(); }
        }
        return img;
    }

    static async Task<BitmapSource?> Load(string url, int px)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var file = Path.Combine(Dir, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(url))));
            byte[] data;
            if (Path.IsPathRooted(url)) data = await File.ReadAllBytesAsync(url).ConfigureAwait(false);
            else if (File.Exists(file)) data = await File.ReadAllBytesAsync(file).ConfigureAwait(false);
            else if (File.Exists(Kept(url))) data = await File.ReadAllBytesAsync(Kept(url)).ConfigureAwait(false);
            else if (YtMusic.Blocked()) return null;
            else
            {
                data = await YtMusic.Http.GetByteArrayAsync(url).ConfigureAwait(false);
                Directory.CreateDirectory(Dir);
                try { await File.WriteAllBytesAsync(file, data).ConfigureAwait(false); } catch (IOException) { }
            }
            var b = new BitmapImage();
            b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            b.DecodePixelHeight = px; b.StreamSource = new MemoryStream(data); b.EndInit(); b.Freeze();
            // Les miniatures vidéo 4:3 ont des bandes noires en haut et en bas : on les coupe.
            if (url.Contains("ytimg") && Math.Abs(b.PixelWidth / (double)b.PixelHeight - 4 / 3.0) < .03) { int cut = (int)Math.Ceiling(b.PixelHeight * .127); var c = new CroppedBitmap(b, new Int32Rect(0, cut, b.PixelWidth, b.PixelHeight - 2 * cut)); c.Freeze(); return c; }
            return b;
        }
        catch (Exception e) { Log.Write("Pochette", e); return null; }
        finally { Gate.Release(); }
    }

    static string Kept(string url) { int eq = url.LastIndexOf('='); return Path.Combine(Store.Dir, "hors-ligne", "images", Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(eq > 0 && url.Contains("google") ? url[..eq] : url)))); }

    /// <summary>Garde la pochette d'un titre hors ligne, en une seule taille.</summary>
    public static async Task Keep(string? url)
    {
        if (url == null || File.Exists(Kept(url))) return;
        try { var d = await YtMusic.Http.GetByteArrayAsync(Sized(url, 600)).ConfigureAwait(false); Directory.CreateDirectory(Path.GetDirectoryName(Kept(url))!); await File.WriteAllBytesAsync(Kept(url), d).ConfigureAwait(false); }
        catch (Exception e) { Log.Write("Pochette hors ligne", e); }
    }

    public static void TrimDisk()
    {
        try
        {
            var d = new DirectoryInfo(Dir); if (!d.Exists) return;
            var files = d.GetFiles(); if (files.Length < 4000) return;
            Array.Sort(files, (a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
            for (int i = 0; i < files.Length - 3000; i++) files[i].Delete();
        }
        catch (Exception e) { Log.Write("Nettoyage des pochettes", e); }
    }

    // <Border ui:Images.Src="…" ui:Images.Px="120"/>
    public static readonly DependencyProperty PxProperty = DependencyProperty.RegisterAttached("Px", typeof(int), typeof(Images), new PropertyMetadata(120));
    public static void SetPx(DependencyObject o, int v) => o.SetValue(PxProperty, v);
    public static int GetPx(DependencyObject o) => (int)o.GetValue(PxProperty);
    public static readonly DependencyProperty SrcProperty = DependencyProperty.RegisterAttached("Src", typeof(string), typeof(Images), new PropertyMetadata(null, OnSrc));
    public static void SetSrc(DependencyObject o, string? v) => o.SetValue(SrcProperty, v);
    public static string? GetSrc(DependencyObject o) => (string?)o.GetValue(SrcProperty);
    static readonly Brush Empty = Ui.Frozen("#14FFFFFF");

    static async void OnSrc(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        var b = (Border)o; var url = (string?)e.NewValue; int px = GetPx(o);
        var hit = url == null ? null : Cached(Sized(url, px) + "|" + px);
        if (hit != null) { b.Background = Brush(hit); return; }
        b.Background = Empty;
        if (url == null) return;
        var img = await Get(url, px);
        if (img == null || GetSrc(o) != url) return;
        var br = Brush(img, false); br.Opacity = 0; b.Background = br;
        br.BeginAnimation(System.Windows.Media.Brush.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)));
    }

    static ImageBrush Brush(BitmapSource s, bool freeze = true)
    {
        var b = new ImageBrush(s) { Stretch = Stretch.UniformToFill };
        if (freeze) b.Freeze();
        return b;
    }

    // ---- ambiance tirée de la pochette ----

    public sealed record Mood(BitmapSource Blur, Color Accent, Color Accent2);

    static Mood With(BitmapSource b, Color a) { var (h, s, l) = Hsl(a.R, a.G, a.B); return new(b, a, s < .2 ? Color.FromRgb(0xC4, 0xB5, 0xFD) : FromHsl((h + 42) % 360, Math.Min(.95, s * 1.05), Math.Min(.8, l + .02))); }

    public static async Task<Mood> MoodOf(string? url)
    {
        var src = await Get(url, 120);
        return await Task.Run(() => src == null ? Default() : Make(src));
    }

    public static Mood Default()
    {
        const int N = 160; var f = new float[N * N * 3];
        void Blob(float cx, float cy, float r, float cr, float cg, float cb)
        {
            for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
            {
                float dx = x / (float)N - cx, dy = y / (float)N - cy, k = Math.Max(0, 1 - MathF.Sqrt(dx * dx + dy * dy) / r); k *= k;
                int p = (y * N + x) * 3; f[p] += cb * k; f[p + 1] += cg * k; f[p + 2] += cr * k;
            }
        }
        Blob(.15f, .05f, .8f, 124, 58, 237); Blob(.95f, .2f, .7f, 219, 39, 119); Blob(.5f, 1.05f, .8f, 79, 70, 229);
        return new(Bitmap(f, N), Color.FromRgb(0xA7, 0x8B, 0xFA), Color.FromRgb(0xF0, 0x8B, 0xF4));
    }

    static Mood Make(BitmapSource src)
    {
        const int N = 160;
        var s = new FormatConvertedBitmap(new TransformedBitmap(src, new ScaleTransform(N / (double)src.PixelWidth, N / (double)src.PixelHeight)), PixelFormats.Bgr32, null, 0);
        int w = Math.Min(N, s.PixelWidth), h = Math.Min(N, s.PixelHeight);
        var px = new byte[N * N * 4]; s.CopyPixels(new Int32Rect(0, 0, w, h), px, N * 4, 0);
        // Couleur d'accent : la teinte vive la plus présente.
        var score = new double[24]; var sum = new double[24, 3];
        for (int i = 0; i < px.Length; i += 16)
        {
            var (hh, ss, ll) = Hsl(px[i + 2], px[i + 1], px[i]);
            double k = ss * ss * Math.Max(0, 1 - Math.Abs(ll - 0.55) * 1.9); int b = (int)(hh / 15) % 24;
            score[b] += k; sum[b, 0] += px[i + 2] * k; sum[b, 1] += px[i + 1] * k; sum[b, 2] += px[i] * k;
        }
        int best = Array.IndexOf(score, System.Linq.Enumerable.Max(score));
        var accent = Color.FromRgb(0xD8, 0xD2, 0xEA);
        if (score[best] > 12)
        {
            var (hh, ss, _) = Hsl((byte)(sum[best, 0] / score[best]), (byte)(sum[best, 1] / score[best]), (byte)(sum[best, 2] / score[best]));
            accent = FromHsl(hh, Math.Clamp(ss * 1.1, 0.45, 0.9), hh is > 210 and < 290 ? 0.76 : 0.68);
        }
        var f = new float[N * N * 3];
        for (int i = 0, j = 0; i < px.Length; i += 4, j += 3)
        {
            float g = (px[i] + px[i + 1] * 2 + px[i + 2]) / 4f;
            for (int c = 0; c < 3; c++) f[j + c] = Math.Clamp(g + (px[i + c] - g) * 1.5f, 0, 255) * 0.72f;
        }
        for (int pass = 0; pass < 3; pass++) Box(f, N, 16);
        // Un voile violet garde l'air de famille de Hikari, quelle que soit la pochette.
        for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
        {
            float a = Math.Max(0, 1 - MathF.Sqrt(x * x + y * y) / (N * .95f)), b = Math.Max(0, 1 - MathF.Sqrt((N - x) * (N - x) + (N - y) * (N - y)) / (N * .9f)); a *= a; b *= b; int p = (y * N + x) * 3;
            f[p] = f[p] * .8f + 150 * a * .38f + 110 * b * .3f; f[p + 1] = f[p + 1] * .8f + 48 * a * .38f + 30 * b * .3f; f[p + 2] = f[p + 2] * .8f + 92 * a * .38f + 130 * b * .3f;
        }
        // Une pochette claire donnerait un fond gris : on garde la teinte, pas la clarté.
        double mean = 0; foreach (var v in f) mean += v; mean /= f.Length; if (mean > 62) { float k = (float)(62 / mean); for (int i = 0; i < f.Length; i++) f[i] *= k; }
        return With(Bitmap(f, N), accent);
    }

    static void Box(float[] f, int n, int r)
    {
        var line = new float[n];
        for (int dir = 0; dir < 2; dir++)
            for (int c = 0; c < 3; c++)
                for (int a = 0; a < n; a++)
                {
                    int At(int b) => ((dir == 0 ? a * n + b : b * n + a) * 3) + c;
                    float sum = 0; for (int b = -r; b <= r; b++) sum += f[At(Math.Clamp(b, 0, n - 1))];
                    for (int b = 0; b < n; b++) { line[b] = sum / (2 * r + 1); sum += f[At(Math.Min(n - 1, b + r + 1))] - f[At(Math.Max(0, b - r))]; }
                    for (int b = 0; b < n; b++) f[At(b)] = line[b];
                }
    }

    static BitmapSource Bitmap(float[] f, int n)
    {
        // Agrandi x3 avec un léger bruit : évite les bandes visibles dans les dégradés sombres.
        int m = n * 3; var o = new byte[m * m * 4]; var rng = new Random(7);
        for (int y = 0; y < m; y++) for (int x = 0; x < m; x++)
        {
            float fx = Math.Min(n - 1.001f, x / 3f), fy = Math.Min(n - 1.001f, y / 3f); int ix = (int)fx, iy = (int)fy; fx -= ix; fy -= iy;
            float d = (float)rng.NextDouble() * 2.4f - 1.2f;
            for (int c = 0; c < 3; c++)
            {
                float v = (f[(iy * n + ix) * 3 + c] * (1 - fx) + f[(iy * n + ix + 1) * 3 + c] * fx) * (1 - fy) + (f[((iy + 1) * n + ix) * 3 + c] * (1 - fx) + f[((iy + 1) * n + ix + 1) * 3 + c] * fx) * fy;
                o[(y * m + x) * 4 + c] = (byte)Math.Clamp(v + d, 0, 255);
            }
        }
        var b = BitmapSource.Create(m, m, 96, 96, PixelFormats.Bgr32, null, o, m * 4); b.Freeze(); return b;
    }

    static (double h, double s, double l) Hsl(byte r8, byte g8, byte b8)
    {
        double r = r8 / 255.0, g = g8 / 255.0, b = b8 / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, d = max - min;
        if (d < 1e-6) return (0, 0, l);
        double s = d / (1 - Math.Abs(2 * l - 1)), h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return ((h * 60 + 360) % 360, Math.Min(1, s), l);
    }

    static Color FromHsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        var (r, g, b) = ((int)(h / 60) % 6) switch { 0 => (c, x, 0d), 1 => (x, c, 0d), 2 => (0d, c, x), 3 => (0d, x, c), 4 => (x, 0d, c), _ => (c, 0d, x) };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }
}
