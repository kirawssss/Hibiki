using System;
using System.Linq;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Media;
using Android.Net;
using Android.OS;
using Android.Views;
using Hibiki.Audio;
using Hibiki.Core;
using Thread = System.Threading.Thread;

namespace Hibiki;

sealed class Appareil : Device
{
    readonly Context app;
    readonly ConnectivityManager reseau;
    readonly Focus focus;
    readonly Handler ui = new(Looper.MainLooper!);
    internal volatile float Gain = 1;

    public Appareil(Context contexte)
    {
        app = contexte;
        reseau = (ConnectivityManager)app.GetSystemService(Context.ConnectivityService)!;
        reseau.RegisterDefaultNetworkCallback(new Connexion());
        focus = new Focus(this, (AudioManager)app.GetSystemService(Context.AudioService)!);
        var filtre = new IntentFilter(AudioManager.ActionAudioBecomingNoisy);
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            app.RegisterReceiver(new Deconnexion(), filtre, ReceiverFlags.NotExported);
        else app.RegisterReceiver(new Deconnexion(), filtre);
    }

    sealed class Connexion : ConnectivityManager.NetworkCallback
    {
        public override void OnCapabilitiesChanged(Network network, NetworkCapabilities caps) => NetworkChanged();
        public override void OnLost(Network network) => NetworkChanged();
    }

    public override bool Online => reseau.GetNetworkCapabilities(reseau.ActiveNetwork)?.HasCapability(NetCapability.Internet) == true;
    public override bool Metered => reseau.IsActiveNetworkMetered;
    public override bool Saving => (app.GetSystemService(Context.PowerService) as PowerManager)?.IsPowerSaveMode == true;
    public override void Tick() => MainActivity.Ecran?.Window?.DecorView.PerformHapticFeedback(FeedbackConstants.ClockTick);

    public override bool CanInstall => true;
    public override async Task Install(string file)
    {
        var fin = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); string action = app.PackageName + ".MISE_A_JOUR"; var suivi = new SuiviInstallation(fin);
        var filtre = new IntentFilter(action);
        if (OperatingSystem.IsAndroidVersionAtLeast(33)) app.RegisterReceiver(suivi, filtre, ReceiverFlags.NotExported); else app.RegisterReceiver(suivi, filtre);
        try
        {
            var installeur = app.PackageManager!.PackageInstaller; var p = new PackageInstaller.SessionParams(PackageInstallMode.FullInstall); p.SetAppPackageName(app.PackageName);
            int id = installeur.CreateSession(p); using var session = installeur.OpenSession(id);
            await Task.Run(() => { using var de = System.IO.File.OpenRead(file); using var vers = session.OpenWrite("hibiki", 0, de.Length); de.CopyTo(vers); session.Fsync(vers); });
            // Le système complète l'intention avec son état : elle doit rester modifiable, et n'aller que vers Hibiki.
            var retour = PendingIntent.GetBroadcast(app, id, new Intent(action).SetPackage(app.PackageName), PendingIntentFlags.UpdateCurrent | (OperatingSystem.IsAndroidVersionAtLeast(31) ? PendingIntentFlags.Mutable : 0))!;
            session.Commit(retour.IntentSender); await fin.Task;
        }
        finally { app.UnregisterReceiver(suivi); }
    }

    sealed class SuiviInstallation(TaskCompletionSource fin) : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            var etat = (PackageInstallStatus)(intent?.GetIntExtra(PackageInstaller.ExtraStatus, (int)PackageInstallStatus.Failure) ?? 1);
            if (etat == PackageInstallStatus.PendingUserAction)
            {
#pragma warning disable CA1422
                var demande = (Intent?)intent!.GetParcelableExtra(Intent.ExtraIntent);
#pragma warning restore CA1422
                if (demande == null || MainActivity.Ecran is not { } ecran) { fin.TrySetCanceled(); return; }
                ecran.StartActivity(demande);
            }
            else if (etat == PackageInstallStatus.Success) fin.TrySetResult();
            else if (etat == PackageInstallStatus.FailureAborted) fin.TrySetCanceled();
            else fin.TrySetException(new InvalidOperationException($"{etat} : {intent?.GetStringExtra(PackageInstaller.ExtraStatusMessage)}"));
        }
    }

    ComponentName Alias(string cle) => new(app, app.PackageName + ".icone." + cle);
    bool Active(string cle) => app.PackageManager!.GetComponentEnabledSetting(Alias(cle)) switch
    {
        ComponentEnabledState.Default => cle == Icons.Default,
        ComponentEnabledState.Enabled => true,
        _ => false
    };
    public override string Icon => Icons.All.FirstOrDefault(i => Active(i.key)).key ?? Icons.Default;
    public override Task<bool> SetIcon(string key)
    {
        if (!Icons.All.Any(i => i.key == key)) return Task.FromResult(false);
        try
        {
            var pm = app.PackageManager!;
            if (!Active(key)) pm.SetComponentEnabledSetting(Alias(key), ComponentEnabledState.Enabled, ComponentEnableOption.DontKillApp);
            foreach (var (cle, _) in Icons.All)
                if (cle != key && Active(cle))
                    pm.SetComponentEnabledSetting(Alias(cle), ComponentEnabledState.Disabled, ComponentEnableOption.DontKillApp);
            return Task.FromResult(Icon == key);
        }
        catch (Exception e) { Log.Write("Changement d’icône", e); return Task.FromResult(false); }
    }

    public override void Attach(Player player)
    {
        player.StateChanged += () =>
        {
            if (player.WantPlay)
            {
                if (!LectureService.Demarrer(app) || !focus.Prendre()) { Pause(); return; }
                MainActivity.Ecran?.AutoriserNotifications();
            }
            else if (!focus.Reprendre) focus.Rendre();
            LectureService.Actualiser();
        };
    }

    internal void Pause()
    {
        focus.Reprendre = false;
        Hub.Player.Pause();
        focus.Rendre();
    }

    sealed class Deconnexion : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            if (intent?.Action == AudioManager.ActionAudioBecomingNoisy) ((Appareil)It).Pause();
        }
    }

    static AudioAttributes Musique() => new AudioAttributes.Builder()
        .SetUsage(AudioUsageKind.Media)!.SetContentType(AudioContentType.Music)!.Build()!;

    sealed class Focus(Appareil appareil, AudioManager audio) : Java.Lang.Object, AudioManager.IOnAudioFocusChangeListener
    {
        AudioFocusRequestClass? demande;
        bool pris;
        public bool Reprendre;

        public bool Prendre()
        {
            if (pris && !Reprendre) return true;
            Rendre();
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                demande ??= new AudioFocusRequestClass.Builder(AudioFocus.Gain)
                    .SetAudioAttributes(Musique())!.SetOnAudioFocusChangeListener(this, appareil.ui)!.Build();
                pris = audio.RequestAudioFocus(demande!) == AudioFocusRequest.Granted;
            }
            else pris = audio.RequestAudioFocus(this, Stream.Music, AudioFocus.Gain) == AudioFocusRequest.Granted;
            return pris;
        }

        public void Rendre()
        {
            Reprendre = false;
            appareil.Gain = 1;
            if (!pris) return;
            pris = false;
            if (OperatingSystem.IsAndroidVersionAtLeast(26)) audio.AbandonAudioFocusRequest(demande!);
            else audio.AbandonAudioFocus(this);
        }

        public void OnAudioFocusChange(AudioFocus changement)
        {
            if (!pris) return;
            var p = Hub.Player;
            switch (changement)
            {
                case AudioFocus.Loss: appareil.Pause(); break;
                case AudioFocus.LossTransient:
                    Reprendre |= p.WantPlay;
                    p.Pause();
                    break;
                case AudioFocus.LossTransientCanDuck: appareil.Gain = .2f; break;
                case AudioFocus.Gain:
                    appareil.Gain = 1;
                    if (Reprendre) { Reprendre = false; p.Resume(); }
                    break;
            }
        }
    }

    public override IDisposable OpenSound(Engine engine) => new Sortie(this, engine);

    sealed class Sortie : IDisposable
    {
        readonly AudioTrack piste;
        readonly Thread fil;
        volatile bool fin;

        public Sortie(Appareil appareil, Engine moteur)
        {
            int min = AudioTrack.GetMinBufferSize(48000, ChannelOut.Stereo, Encoding.PcmFloat);
            if (min <= 0) throw new InvalidOperationException("Format audio indisponible");
            using var format = new AudioFormat.Builder().SetSampleRate(48000)!.SetChannelMask(ChannelOut.Stereo)!
                .SetEncoding(Encoding.PcmFloat)!.Build();
            piste = new AudioTrack.Builder().SetAudioAttributes(Musique())!.SetAudioFormat(format!)!
                .SetTransferMode(AudioTrackMode.Stream)!.SetBufferSizeInBytes(Math.Max(min, 1920 * 8))!.Build()!;
            try
            {
                piste.Play();
                fil = new Thread(() => Jouer(appareil, moteur)) { IsBackground = true, Name = "Hibiki audio" };
                fil.Start();
            }
            catch { Liberer(); throw; }
        }

        void Jouer(Appareil appareil, Engine moteur)
        {
            try
            {
                Android.OS.Process.SetThreadPriority(Android.OS.ThreadPriority.Audio);
                float[] bloc = new float[960];
                float gain = appareil.Gain;
                while (!fin)
                {
                    moteur.Mix(bloc);
                    float cible = appareil.Gain;
                    if (gain != 1 || cible != 1)
                    {
                        for (int i = 0; i < bloc.Length; i += 2)
                        {
                            gain += (cible - gain) * .01f;
                            bloc[i] *= gain; bloc[i + 1] *= gain;
                        }
                        gain = cible;
                    }
                    for (int i = 0; i < bloc.Length && !fin;)
                    {
                        int n = piste.Write(bloc, i, bloc.Length - i, WriteMode.Blocking);
                        if (n <= 0) throw new InvalidOperationException("Sortie audio coupée (" + n + ")");
                        i += n;
                    }
                }
            }
            catch (Exception e)
            {
                if (fin) return;
                Log.Write("Sortie audio", e);
                appareil.ui.PostDelayed(() => { if (!fin) moteur.Reopen(); }, 500);
            }
        }

        void Liberer() { piste.Release(); piste.Dispose(); }
        public void Dispose()
        {
            fin = true;
            // Une pause interrompt aussi une écriture bloquée par le pilote.
            try
            {
                if (!fil.Join(50)) { piste.Pause(); fil.Join(); }
                piste.Stop();
            }
            finally { Liberer(); }
        }
    }
}

