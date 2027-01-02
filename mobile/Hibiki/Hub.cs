using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using Hibiki.Audio;
using Hibiki.Core;
using Hibiki.UI;

namespace Hibiki;

/// <summary>Tout ce qui vit plus longtemps que l'écran : la musique continue quand l'appli est fermée.</summary>
public static class Hub
{
    public static Store Store { get; private set; } = null!; public static StreamCache Cache { get; private set; } = null!; public static Engine Engine { get; private set; } = null!;
    public static Player Player { get; private set; } = null!; public static Offline Offline { get; private set; } = null!; public static Taste Taste { get; private set; } = null!; public static ImportQueue Imports { get; private set; } = null!;
    public static Settings S => Store.Settings; public static bool Ready { get; private set; }

    /// <param name="dir">Dossier privé de l'appli.</param>
    public static void Start(string dir, bool silent = false)
    {
        if (Ready) return; Ready = true;
        bool first = !File.Exists(Path.Combine(dir, "bibliotheque.json")); Store.Dir = dir; Store = new Store();
        if (first) S.CacheGb = 1; S.Volume = 1; // le volume est celui du téléphone
        Imports = new ImportQueue(Store); var ui = Dispatcher.Ui; Store.OnUi = f => ui.CheckAccess() ? f() : ui.Invoke(f);
        Cache = new StreamCache { LimitGb = () => S.CacheGb }; Engine = new Engine(silent); Player = new Player(Store, Cache, Engine, ui); Offline = new Offline(Store, Cache, ui) { MayFetch = () => !S.WifiOnly || !Device.It.Metered };
        YtMusic.Blocked = () => Offline.Active; Player.Offline = () => Offline.Active; Player.Usable = t => !Offline.Active || Cache.OnDisk(t.Id);
        Taste = new Taste(Store, id => YtMusic.Radio(id)) { Usable = t => Player.Usable(t), Offline = () => Offline.Active }; Player.Taste = Taste;
        // Mode DJ sur téléphone : peu de titres d'avance, et aucun en données mobiles ou en économie d'énergie.
        Player.Ahead = 3; Player.Lead = 2.5; Player.MayCompare = () => !Device.It.Metered && !Device.It.Saving;
        Windows.Networking.Connectivity.NetworkInformation.NetworkStatusChanged += _ => ui.BeginInvoke(Offline.Resume);
        Device.It.Attach(Player); ui.BeginInvoke(() => { Offline.Start(); _ = Task.Run(Images.TrimDisk); if (!silent) _ = Task.Run(LookForUpdate); });
    }

    /// <summary>Nouvelle version prête à proposer, avec son fichier vérifié (null sur iPhone : on ouvre la page).</summary>
    public static (Release r, string? file)? Update { get; private set; } public static event Action? UpdateReady;
    static async Task LookForUpdate()
    {
        try
        {
            await Task.Delay(5000); var dir = Path.Combine(Store.Dir, "maj"); if (Offline.Active) return; var d = Device.It; var r = await Updater.Look(d.UpdateFile);
            if (r == null) { if (Directory.Exists(dir)) Directory.Delete(dir, true); return; }
            string? file = null; if (d.CanInstall) { if (S.WifiOnly && d.Metered) return; file = await Updater.Download(r, dir, d.UpdateFile); } // en données mobiles : au prochain lancement en Wi-Fi
            Update = (r, file); Dispatcher.Ui.BeginInvoke(() => UpdateReady?.Invoke());
        }
        catch (Exception e) { Log.Write("Recherche de mise à jour", e); }
    }
    public static void DropUpdate() => Update = null;

    /// <summary>L'appli quitte l'écran : le système peut l'arrêter à tout moment, donc on enregistre tout de suite.</summary>
    public static void Flush() { if (!Ready) return; Player.SaveQueue(); Store.Flush(); }
}
