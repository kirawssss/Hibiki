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
        base.OnStartup(e);
        string? capture = e.Args.Length >= 2 && e.Args[0] == "--capture" ? e.Args[1] : null;
        if (capture != null) Store.Dir = Path.Combine(capture, "donnees");
        else
        {
            // Une seule fenêtre : relancer l'appli ramène celle qui existe déjà.
            _one = new Mutex(true, "Hibiki.Lecteur", out bool first);
            _show = new EventWaitHandle(false, EventResetMode.AutoReset, "Hibiki.Lecteur.Montrer");
            if (!first) { _show.Set(); Shutdown(); return; }
        }
        DispatcherUnhandledException += (_, x) => { Log.Write("Erreur", x.Exception); Log.Write(x.Exception.StackTrace ?? ""); x.Handled = MainWindow?.IsLoaded == true; };
        TaskScheduler.UnobservedTaskException += (_, x) => { Log.Write("Tâche", x.Exception); x.SetObserved(); };
        var w = new MainWindow(capture != null);
        MainWindow = w;
        if (_show != null) new Thread(() => { while (_show.WaitOne()) Dispatcher.BeginInvoke(w.BringBack); }) { IsBackground = true }.Start();
        w.Show();
        if (capture != null) _ = Capture.Run(w, capture, e.Args.Length > 2);
    }
}
