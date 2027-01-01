using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Hibiki.Core;

/// <summary>
/// Remplace Hibiki.exe (Windows). L'ancienne version devient « Hibiki.ancien.exe » et joue le gardien :
/// elle lance la nouvelle, attend qu'elle se déclare prête, et se remet en place sinon. Le dossier donnees n'est jamais touché.
/// </summary>
public static class Installer
{
    public const string Try = "--essai-maj", Guard = "--garde-maj", Failed = "--maj-ratee"; const int Alive = 42;
    static string Exe => Environment.ProcessPath!;
    static string Dir => Path.GetDirectoryName(Exe)!;
    public static string Folder => Path.Combine(Store.Dir, "maj");
    static string Old => Path.Combine(Dir, "Hibiki.ancien.exe");
    static string Main => Path.Combine(Dir, "Hibiki.exe");
    static string Ready => Path.Combine(Folder, "prete");

    /// <summary>Traite les lancements spéciaux. Vrai si ce processus n'est pas l'appli elle-même.</summary>
    public static bool Handle(string[] args)
    {
        if (args.Length == 0) return false;
        if (args[0] == Try) { Environment.Exit(Alive); return true; }
        if (args[0] == Guard && args.Length > 1 && int.TryParse(args[1], out var pid)) { Watch(pid); Environment.Exit(0); return true; }
        return false;
    }

    /// <summary>Met la nouvelle version en place. En cas d'erreur l'ancienne reste, et l'exception dit pourquoi. Ensuite, l'appli doit se fermer.</summary>
    public static async Task Install(string file, Release r)
    {
        if (!Path.GetFileName(Exe).Equals("Hibiki.exe", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Hibiki.exe a été renommé");
        if (!await Task.Run(() => Updater.Valid(file, r))) throw new InvalidDataException("Le fichier téléchargé a changé");
        // Premier essai à part : .NET présent, fichier lisible, rien de bloqué par l'antivirus.
        var i = new ProcessStartInfo(file, Try) { UseShellExecute = false }; i.Environment["DOTNET_DISABLE_GUI_ERRORS"] = "1";
        using (var p = Process.Start(i)!)
        {
            using var t = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { await p.WaitForExitAsync(t.Token); } catch (OperationCanceledException) { p.Kill(); throw new InvalidOperationException("La nouvelle version ne répond pas"); }
            if (p.ExitCode != Alive) throw new InvalidOperationException($"La nouvelle version ne démarre pas ({p.ExitCode})");
        }
        File.Delete(Ready); File.Move(Main, Old, true);
        try { File.Copy(file, Main); Process.Start(new ProcessStartInfo(Old, $"{Guard} {Environment.ProcessId}") { UseShellExecute = false })!.Dispose(); }
        catch { File.Delete(Main); File.Move(Old, Main); throw; }
    }

    static void Watch(int pid)
    {
        // L'appli enregistre la bibliothèque en se fermant : on attend sa vraie fin.
        try { using var p = Process.GetProcessById(pid); if (!p.WaitForExit(60_000)) return; } catch (ArgumentException) { }
        string why;
        try
        {
            var i = new ProcessStartInfo(Main) { UseShellExecute = false }; i.Environment["DOTNET_DISABLE_GUI_ERRORS"] = "1";
            using var n = Process.Start(i)!; var c = Stopwatch.StartNew();
            while (c.Elapsed.TotalSeconds < 45) { if (File.Exists(Ready)) return; if (n.WaitForExit(250)) break; }
            if (File.Exists(Ready)) return; why = n.HasExited ? $"arrêt au démarrage ({n.ExitCode})" : "pas de réponse"; if (!n.HasExited) { n.Kill(); n.WaitForExit(5000); }
        }
        catch (Exception e) { why = e.Message; }
        Log.Write("Nouvelle version retirée : " + why);
        for (int k = 0; k < 20; k++) try { File.Delete(Main); File.Move(Exe, Main); Process.Start(new ProcessStartInfo(Main, Failed) { UseShellExecute = false })!.Dispose(); return; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(300); }
    }

    /// <summary>La fenêtre tourne depuis quelques secondes : cette version est bonne, on peut ranger l'ancienne.</summary>
    public static void Good()
    {
        try
        {
            if (!File.Exists(Old)) return; File.WriteAllText(Ready, "");
            for (int k = 0; k < 20; k++) { Thread.Sleep(500); try { File.Delete(Old); break; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } } // le gardien se termine
            Directory.Delete(Folder, true);
        }
        catch (Exception e) { Log.Write("Rangement après mise à jour", e); }
    }

    /// <summary>Une version refusée une fois n'est pas reproposée en boucle.</summary>
    public static Version? Refused { get { try { return Version.TryParse(File.ReadAllText(Path.Combine(Store.Dir, "maj-refusee.txt")), out var v) ? v : null; } catch { return null; } } set { try { File.WriteAllText(Path.Combine(Store.Dir, "maj-refusee.txt"), value?.ToString() ?? ""); } catch (IOException) { } } }
}
