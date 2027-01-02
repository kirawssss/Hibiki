// Le cœur de Hibiki (Core, Audio) est partagé avec la version Windows. Ces petites classes portent
// les mêmes noms que celles de Windows pour que ce code se compile tel quel sur téléphone.
using System;
using System.Threading.Tasks;
using Ava = Avalonia.Threading;

namespace System.Windows.Threading
{
    public enum DispatcherPriority { Normal }

    public sealed class Dispatcher
    {
        public static Dispatcher Ui { get; } = new();
        public void BeginInvoke(Action a) => Ava.Dispatcher.UIThread.Post(a);
        public Task InvokeAsync(Action a) => Ava.Dispatcher.UIThread.InvokeAsync(a).GetTask();
        public bool CheckAccess() => Ava.Dispatcher.UIThread.CheckAccess();
        public T Invoke<T>(Func<T> f) => Ava.Dispatcher.UIThread.Invoke(f);
    }

    public sealed class DispatcherTimer
    {
        readonly Ava.DispatcherTimer _t;
        public DispatcherTimer(DispatcherPriority p, Dispatcher d) { _t = new Ava.DispatcherTimer(); _t.Tick += (s, e) => Tick?.Invoke(s, e); }
        public DispatcherTimer(TimeSpan every, DispatcherPriority p, EventHandler tick, Dispatcher d) : this(p, d) { Interval = every; Tick += tick; Start(); }
        public event EventHandler? Tick;
        public TimeSpan Interval { get => _t.Interval; set => _t.Interval = value; }
        public void Start() => _t.Start();
        public void Stop() => _t.Stop();
    }
}

namespace Windows.Networking.Connectivity
{
    public enum NetworkConnectivityLevel { None, LocalAccess, ConstrainedInternetAccess, InternetAccess }
    public sealed class ConnectionProfile { public NetworkConnectivityLevel GetNetworkConnectivityLevel() => Hibiki.Device.It.Online ? NetworkConnectivityLevel.InternetAccess : NetworkConnectivityLevel.None; }
    public static class NetworkInformation
    {
        public static event Action<object?>? NetworkStatusChanged;
        public static ConnectionProfile GetInternetConnectionProfile() => new();
        internal static void Raise() => NetworkStatusChanged?.Invoke(null);
    }
}

namespace Hibiki
{
    /// <summary>Ce que chaque système (Android, iPhone) fournit à l'appli. Les valeurs par défaut servent aux essais sur PC.</summary>
    public class Device
    {
        public static Device It { get; set; } = new();
        /// <summary>Ouvre la sortie son et tire l'audio avec <c>engine.Mix(Span&lt;float&gt;)</c> : 48 kHz, stéréo entrelacé, depuis un fil audio. Dispose ferme la sortie.</summary>
        public virtual IDisposable OpenSound(Audio.Engine engine) => throw new NotSupportedException();
        /// <summary>Appelé une fois, sur le fil de l'interface : notification, écran verrouillé, écouteurs, lecture en arrière-plan.</summary>
        public virtual void Attach(Core.Player player) { }
        public virtual bool Online => true;
        /// <summary>Vrai en données mobiles.</summary>
        public virtual bool Metered => false;
        /// <summary>Vrai quand le téléphone est en économie d'énergie.</summary>
        public virtual bool Saving => false;
        /// <summary>Nom de l'icône actuelle, parmi <see cref="Icons.All"/>.</summary>
        public virtual string Icon => Icons.Default;
        public virtual Task<bool> SetIcon(string key) => Task.FromResult(false);
        public virtual void Tick() { }
        /// <summary>Nom du fichier de mise à jour de ce système dans une release.</summary>
        public virtual string UpdateFile => "Hibiki.apk";
        /// <summary>Vrai si le système laisse l'appli proposer l'installation elle-même (Android, pas l'iPhone).</summary>
        public virtual bool CanInstall => false;
        /// <summary>Demande au système d'installer le fichier. Le système affiche sa propre confirmation. Lève une exception en cas d'échec.</summary>
        public virtual Task Install(string file) => throw new NotSupportedException();
        /// <summary>Ouvre le panneau de partage du système pour un fichier. Sert là où l'appli ne peut pas choisir où enregistrer (iPhone).</summary>
        public virtual bool Share(string file) => false;
        /// <summary>À appeler par le système quand la connexion change (n'importe quel fil).</summary>
        public static void NetworkChanged() => Windows.Networking.Connectivity.NetworkInformation.Raise();
        /// <summary>À appeler quand l'appli passe à l'écran ou en arrière-plan (fil de l'interface).</summary>
        public static bool Visible { get => _visible; set { if (_visible == value) return; _visible = value; VisibleChanged?.Invoke(); if (!value) Hub.Flush(); } }
        static bool _visible = true; public static event Action? VisibleChanged;
    }

    public static class Icons
    {
        public const string Default = "violet";
        public static readonly (string key, string name)[] All = { ("violet", "Violet"), ("nuit", "Nuit"), ("noir", "Noir"), ("blanc", "Blanc"), ("rouge", "Rouge"), ("rose", "Rose"), ("orange", "Orange"), ("or", "Or"), ("vert", "Vert"), ("bleu", "Bleu") };
    }
}
