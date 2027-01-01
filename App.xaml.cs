using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Hibiki.Core;
using Hibiki.UI;

namespace Hibiki;

public partial class App : Application
{
    Mutex? _one; EventWaitHandle? _show;

    protected override void OnStartup(StartupEventArgs e)
    {
        if (Installer.Handle(e.Args)) return;
#if MAJ_CASSEE
        throw new Exception("version cassée exprès, pour tester le retour en arrière");
#pragma warning disable CS0162
#endif
        base.OnStartup(e);
        string? capture = e.Args.Length >= 2 && e.Args[0] == "--capture" ? e.Args[1] : null;
        if (capture != null) Store.Dir = Path.Combine(capture, "donnees");
        else
        {
            // Une seule fenêtre : relancer l'appli ramène celle qui existe déjà.
            string name = "Hibiki.Lecteur" + (Updater.Test != null ? ".Essai" : "");
            _one = new Mutex(true, name, out bool first);
            _show = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Montrer");
            if (!first) { _show.Set(); Shutdown(); return; }
        }
        DispatcherUnhandledException += (_, x) => { Log.Write("Erreur", x.Exception); Log.Write(x.Exception.StackTrace ?? ""); x.Handled = MainWindow?.IsLoaded == true; };
        TaskScheduler.UnobservedTaskException += (_, x) => { Log.Write("Tâche", x.Exception); x.SetObserved(); };
        var w = new MainWindow(capture != null);
        MainWindow = w;
        if (Updater.Test != null) { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -6000; w.ShowActivated = false; } // essais : hors de l'écran
        if (_show != null) new Thread(() => { while (_show.WaitOne()) Dispatcher.BeginInvoke(w.BringBack); }) { IsBackground = true }.Start();
        w.Show();
        if (capture == null) _ = w.LookForUpdate(e.Args.Length > 0 && e.Args[0] == Installer.Failed);
        if (capture != null) _ = Capture.Run(w, capture, e.Args.Length > 2);
    }
}
