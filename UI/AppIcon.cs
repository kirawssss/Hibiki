using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Hibiki.Core;

namespace Hibiki.UI;

/// <summary>Couleur de l'icône sur Windows : fenêtres, barre des tâches et raccourcis qui lancent ce Hibiki.</summary>
public static class AppIcon
{
    public const string Default = "violet";
    public static readonly (string key, string name)[] All = { (Default, "Violet"), ("nuit", "Nuit"), ("noir", "Noir"), ("blanc", "Blanc"), ("rouge", "Rouge"), ("rose", "Rose"), ("orange", "Orange"), ("or", "Or"), ("vert", "Vert"), ("bleu", "Bleu") };
    /// <summary>Dossiers où chercher les raccourcis ; remplacés pendant les essais.</summary>
    internal static string[]? Places;

    public static string Known(string? key) => All.Any(i => i.key == key) ? key! : Default;
    public static BitmapSource Image(string key) { key = Known(key); var b = new BitmapImage(new Uri($"pack://application:,,,/res/icone{(key == Default ? "" : "-" + key)}.png")); b.Freeze(); return b; }

    /// <summary>Change les raccourcis. Renvoie le nombre de raccourcis modifiés ; un raccourci protégé est laissé tel quel.</summary>
    public static int Shortcuts(string key)
    {
        string exe = Environment.ProcessPath ?? "", icon = exe + ",0"; if (exe.Length == 0) return 0; key = Known(key); int n = 0;
        // Un fichier par couleur : Windows garde en mémoire l'image liée à un nom.
        if (key != Default) { var file = Path.Combine(Path.GetFullPath(Store.Dir), $"icone-{key}.ico"); if (!File.Exists(file)) { var tmp = file + ".tmp"; File.WriteAllBytes(tmp, Ico(Image(key))); File.Move(tmp, file, true); } icon = file + ",0"; }
        if (Type.GetTypeFromProgID("WScript.Shell") is not { } type) return 0; object shell = Activator.CreateInstance(type)!;
        try
        {
            foreach (var path in Find())
                try
                {
                    var l = Call(shell, "CreateShortcut", BindingFlags.InvokeMethod, path)!;
                    try { if (!string.Equals(Call(l, "TargetPath", BindingFlags.GetProperty) as string, exe, StringComparison.OrdinalIgnoreCase)) continue; Call(l, "IconLocation", BindingFlags.SetProperty, icon); Call(l, "Save", BindingFlags.InvokeMethod); n++; var p = Marshal.StringToHGlobalUni(path); SHChangeNotify(0x2000, 5, p, IntPtr.Zero); Marshal.FreeHGlobal(p); }
                    finally { Marshal.FinalReleaseComObject(l); }
                }
                catch (Exception e) { Log.Write("Icône du raccourci", e); }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
        if (n > 0) SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); return n;
    }
    static object? Call(object o, string name, BindingFlags how, params object[] a) => o.GetType().InvokeMember(name, how, null, o, a);
    static IEnumerable<string> Find()
    {
        string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f); var at = Places ?? new[] { F(Environment.SpecialFolder.DesktopDirectory), F(Environment.SpecialFolder.Programs), Path.Combine(F(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar") };
        var o = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = true }; return at.Where(d => d.Length > 0 && Directory.Exists(d)).SelectMany(d => Directory.EnumerateFiles(d, "*Hibiki*.lnk", o)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Fichier .ico avec toutes les tailles utiles, chacune en PNG.</summary>
    internal static byte[] Ico(BitmapSource src)
    {
        var sizes = new[] { 16, 20, 24, 32, 48, 64, 128, 256 }; var parts = sizes.Select(n =>
        {
            var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality); using (var dc = v.RenderOpen()) dc.DrawImage(src, new Rect(0, 0, n, n)); var r = new RenderTargetBitmap(n, n, 96, 96, PixelFormats.Pbgra32); r.Render(v); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(r)); using var m = new MemoryStream(); e.Save(m); return m.ToArray();
        }).ToArray();
        using var o = new MemoryStream(); using var w = new BinaryWriter(o); w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length); int at = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++) { byte n = (byte)(sizes[i] == 256 ? 0 : sizes[i]); w.Write(n); w.Write(n); w.Write((short)0); w.Write((short)1); w.Write((short)32); w.Write(parts[i].Length); w.Write(at); at += parts[i].Length; } foreach (var p in parts) w.Write(p); w.Flush(); return o.ToArray();
    }
    [DllImport("shell32.dll")] static extern void SHChangeNotify(int what, uint flags, IntPtr a, IntPtr b);
}
