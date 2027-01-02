using System;
using System.IO;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Media;
using Android.Media.Session;
using Android.Net.Wifi;
using Android.OS;
using Hibiki.Core;
using Hibiki.UI;
using D = Android.Resource.Drawable;

namespace Hibiki;

[Service(Name = "app.hibiki.lecteur.LectureService", Exported = false,
    ForegroundServiceType = ForegroundService.TypeMediaPlayback)]
public sealed class LectureService : Service
{
    const string Canal = "lecture";
    const int Id = 1;
    static LectureService? instance;
    static bool demande;
    readonly Handler ui = new(Looper.MainLooper!);
    MediaSession session = null!;
    NotificationManager notifications = null!;
    PowerManager.WakeLock cpu = null!;
    WifiManager.WifiLock? wifi;
    PendingIntent ouvrir = null!;
    Bitmap? image;
    Track? titre;
    bool premierPlan, arretPrevu;
    static Player P => Hub.Player;

    internal static bool Demarrer(Context contexte)
    {
        if (instance != null || demande) return true;
        if (MainActivity.Ecran == null) return false;
        try
        {
            var intent = new Intent(contexte, typeof(LectureService));
            var nom = OperatingSystem.IsAndroidVersionAtLeast(26)
                ? contexte.StartForegroundService(intent) : contexte.StartService(intent);
            return demande = nom != null;
        }
        catch (Exception e) when (e is Java.Lang.IllegalStateException or Java.Lang.SecurityException)
        {
            Log.Write("Démarrage de la lecture", e);
            return false;
        }
    }

    internal static void Actualiser() => instance?.Afficher();

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnCreate()
    {
        base.OnCreate();
        notifications = (NotificationManager)GetSystemService(NotificationService)!;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
            notifications.CreateNotificationChannel(new NotificationChannel(Canal, "Lecture", NotificationImportance.Low));

        cpu = ((PowerManager)GetSystemService(PowerService)!).NewWakeLock(WakeLockFlags.Partial, "Hibiki:Lecture")!;
        wifi = (ApplicationContext!.GetSystemService(WifiService) as WifiManager)?.CreateWifiLock(Android.Net.WifiMode.FullHighPerf, "Hibiki:Lecture");
        ouvrir = PendingIntent.GetActivity(this, 0, new Intent(this, typeof(MainActivity)), PendingIntentFlags.Immutable)!;
        session = new MediaSession(this, "Hibiki");
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
            session.SetFlags(MediaSessionFlags.HandlesMediaButtons | MediaSessionFlags.HandlesTransportControls);
        session.SetCallback(new Commandes(), ui);
        session.SetSessionActivity(ouvrir);
        session.Active = true;
        instance = this;
        demande = false;
    }

    sealed class Commandes : MediaSession.Callback
    {
        public override void OnPlay() => P.Resume();
        public override void OnPause() => ((Appareil)Device.It).Pause();
        public override void OnStop() { OnPause(); instance?.Arreter(); }
        public override void OnSkipToPrevious() => P.Previous();
        public override void OnSkipToNext() => P.Next();
        public override void OnSeekTo(long pos) => P.Seek(pos / 1000d);
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        try { if (!premierPlan) Afficher(); }
        catch (Exception e) when (e is Java.Lang.IllegalStateException or Java.Lang.SecurityException)
        {
            // L'activité a pu quitter l'écran pendant la création du service.
            Log.Write("Passage au premier plan", e);
            instance = null;
            ((Appareil)Device.It).Pause();
            StopSelf();
            return StartCommandResult.NotSticky;
        }
        switch (intent?.Action)
        {
            case "avant": P.Previous(); break;
            case "pause": ((Appareil)Device.It).Pause(); break;
            case "lire": P.Resume(); break;
            case "apres": P.Next(); break;
        }
        return StartCommandResult.NotSticky;
    }

    PendingIntent Bouton(string action) => PendingIntent.GetService(this, 0,
        new Intent(this, typeof(LectureService)).SetAction(action), PendingIntentFlags.Immutable)!;

    Notification NotificationLecture()
    {
        var b = OperatingSystem.IsAndroidVersionAtLeast(26) ? new Notification.Builder(this, Canal) : new Notification.Builder(this);
        b.SetSmallIcon(Resource.Mipmap.musique);
        b.SetContentTitle(titre?.Title ?? "Hibiki");
        b.SetContentText(titre?.Artist ?? "");
        if (image != null) b.SetLargeIcon(image);
        b.SetContentIntent(ouvrir);
        b.SetVisibility(NotificationVisibility.Public);
        b.SetOnlyAlertOnce(true);
        b.SetShowWhen(false);
        b.SetOngoing(P.WantPlay);
        b.AddAction(D.IcMediaPrevious, "Précédent", Bouton("avant"));
        if (P.WantPlay) b.AddAction(D.IcMediaPause, "Pause", Bouton("pause"));
        else b.AddAction(D.IcMediaPlay, "Lecture", Bouton("lire"));
        b.AddAction(D.IcMediaNext, "Suivant", Bouton("apres"));
        b.SetStyle(new Notification.MediaStyle().SetMediaSession(session.SessionToken)!.SetShowActionsInCompactView(0, 1, 2));
        return b.Build();
    }

    void Afficher()
    {
        if (titre != P.Current)
        {
            titre = P.Current;
            image?.Dispose();
            image = null;
            if (titre?.Thumb != null) _ = Pochette(titre);
        }
        var meta = new MediaMetadata.Builder();
        meta.PutString(MediaMetadata.MetadataKeyTitle!, titre?.Title);
        meta.PutString(MediaMetadata.MetadataKeyArtist!, titre?.Artist);
        meta.PutString(MediaMetadata.MetadataKeyAlbum!, titre?.Album);
        meta.PutLong(MediaMetadata.MetadataKeyDuration!, (long)(P.Duration * 1000));
        if (image != null) meta.PutBitmap(MediaMetadata.MetadataKeyAlbumArt!, image);
        session.SetMetadata(meta.Build());
        Etat();

        var note = NotificationLecture();
        if (premierPlan) notifications.Notify(Id, note);
        else
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(29)) StartForeground(Id, note, ForegroundService.TypeMediaPlayback);
            else StartForeground(Id, note);
            premierPlan = true;
        }

        bool joue = P.WantPlay; // y compris pendant le chargement du titre suivant, écran éteint
        if (joue != cpu.IsHeld) { if (joue) cpu.Acquire(); else cpu.Release(); }
        if (wifi != null && joue != wifi.IsHeld) { if (joue) wifi.Acquire(); else wifi.Release(); }

        // Laisser les commandes accessibles quelques minutes après une pause.
        if (!P.WantPlay && !arretPrevu)
        {
            arretPrevu = true;
            ui.PostDelayed(Arreter, 300000);
        }
        else if (P.WantPlay && arretPrevu)
        {
            arretPrevu = false;
            ui.RemoveCallbacks(Arreter);
        }
    }

    void Etat()
    {
        ui.RemoveCallbacks(Etat);
        bool attente = P.Loading || P.Engine.Starving;
        var code = !P.WantPlay ? PlaybackStateCode.Paused : attente ? PlaybackStateCode.Buffering : PlaybackStateCode.Playing;
        var etat = new PlaybackState.Builder();
        etat.SetActions(PlaybackState.ActionPlay | PlaybackState.ActionPause | PlaybackState.ActionPlayPause |
            PlaybackState.ActionSkipToPrevious | PlaybackState.ActionSkipToNext | PlaybackState.ActionSeekTo | PlaybackState.ActionStop);
        etat.SetState(code, (long)(P.Position * 1000), code == PlaybackStateCode.Playing ? (float)P.Engine.Speed : 0f, SystemClock.ElapsedRealtime());
        session.SetPlaybackState(etat.Build());
        if (P.WantPlay) ui.PostDelayed(Etat, 2000);
    }

    async Task Pochette(Track morceau)
    {
        try
        {
            // Le cache partagé inclut les images des titres hors ligne.
            var source = await Images.Get(morceau.Thumb, 384);
            if (source == null || titre != morceau || instance != this) return;
            var dessin = await Task.Run(() =>
            {
                using var flux = new MemoryStream();
                source.Save(flux, Avalonia.Media.Imaging.JpegBitmapEncoderOptions.Default);
                return BitmapFactory.DecodeByteArray(flux.GetBuffer(), 0, (int)flux.Length);
            });
            if (titre != morceau || instance != this) { dessin?.Dispose(); return; }
            image?.Dispose();
            image = dessin;
            Afficher();
        }
        catch (Exception e) { Log.Write("Pochette de la notification", e); }
    }

    public override void OnTaskRemoved(Intent? rootIntent)
    {
        if (!P.WantPlay) Arreter();
        base.OnTaskRemoved(rootIntent);
    }

    void Arreter()
    {
        if (instance != this || P.WantPlay) return;
        ((Appareil)Device.It).Pause();
        instance = null;
        StopForeground(StopForegroundFlags.Remove);
        StopSelf();
    }

    public override void OnDestroy()
    {
        if (instance == this) instance = null;
        ui.RemoveCallbacksAndMessages(null);
        if (cpu.IsHeld) cpu.Release();
        if (wifi?.IsHeld == true) wifi.Release();
        session.Active = false;
        session.Release();
        image?.Dispose();
        if (!demande && P.WantPlay) ((Appareil)Device.It).Pause();
        base.OnDestroy();
    }
}


