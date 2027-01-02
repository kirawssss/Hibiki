using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using AVFoundation;
using CoreFoundation;
using Foundation;
using Hibiki.Core;
using MediaPlayer;
using Network;
using UIKit;

namespace Hibiki;

sealed class Appareil : Device
{
    readonly NWPathMonitor _reseau = new();
    readonly List<NSObject> _observateurs = new();
    volatile bool _enLigne = true, _limite;
    Player _lecteur = null!;
    Track? _reprendre;
    MPMediaItemArtwork? _pochette;
    int _version;

    public override bool Online => _enLigne;
    public override bool Metered => _limite;
    public override bool Saving => NSProcessInfo.ProcessInfo.LowPowerModeEnabled;

    public override IDisposable OpenSound(Audio.Engine engine)
    {
        var session = AVAudioSession.SharedInstance();
        if (!session.SetCategory(AVAudioSession.CategoryPlayback, out var erreur) ||
            !session.SetActive(true, out erreur))
            throw new InvalidOperationException($"Session audio indisponible : {erreur}");
        return new Sortie(engine);
    }

    public override void Attach(Player player)
    {
        _lecteur = player;
        var centre = NSNotificationCenter.DefaultCenter;
        _observateurs.Add(centre.AddObserver(UIApplication.DidEnterBackgroundNotification, _ => Visible = false));
        _observateurs.Add(centre.AddObserver(UIApplication.WillEnterForegroundNotification, _ => Visible = true));

        _reseau.SetQueue(DispatchQueue.MainQueue);
        _reseau.SnapshotHandler = chemin =>
        {
            _enLigne = chemin.Status == NWPathStatus.Satisfied;
            _limite = chemin.IsExpensive || chemin.IsConstrained;
            NetworkChanged();
        };
        _reseau.Start();

        _observateurs.Add(AVAudioSession.Notifications.ObserveInterruption((_, e) =>
        {
            bool debut = e.InterruptionType == AVAudioSessionInterruptionType.Began;
            bool autorise = !debut && (e.Option & AVAudioSessionInterruptionOptions.ShouldResume) != 0;
            Dispatcher.UIThread.Post(() =>
            {
                if (debut)
                {
                    _reprendre = player.WantPlay && player.Engine.Playing ? player.Current : null;
                    Suspendre();
                    player.Engine.Reopen(); // Fermer aussi la sortie encore ouverte pendant le fondu.
                }
                else
                {
                    var titre = _reprendre;
                    _reprendre = null;
                    if (autorise && titre != null && titre == player.Current) player.Resume();
                }
            });
        }));
        _observateurs.Add(AVAudioSession.Notifications.ObserveRouteChange((_, e) =>
        {
            if (e.Reason == AVAudioSessionRouteChangeReason.OldDeviceUnavailable)
                Dispatcher.UIThread.Post(Pause);
        }));
        _observateurs.Add(AVAudioSession.Notifications.ObserveMediaServicesWereReset((_, _) =>
            Dispatcher.UIThread.Post(player.Engine.Reopen)));

        var commandes = MPRemoteCommandCenter.Shared;
        Lier(commandes.PlayCommand, player.Resume);
        Lier(commandes.PauseCommand, Pause);
        Lier(commandes.TogglePlayPauseCommand, player.Toggle);
        Lier(commandes.NextTrackCommand, player.Next);
        Lier(commandes.PreviousTrackCommand, player.Previous);
        commandes.ChangePlaybackPositionCommand.Enabled = true;
        _observateurs.Add(commandes.ChangePlaybackPositionCommand.AddTarget(e =>
        {
            double position = ((MPChangePlaybackPositionCommandEvent)e).PositionTime;
            Dispatcher.UIThread.Post(() => player.Seek(position));
            return MPRemoteCommandHandlerStatus.Success;
        }));
        player.TrackChanged += ChangerTitre;
        player.StateChanged += Actualiser;
        ChangerTitre();
    }

    void Pause()
    {
        _reprendre = null;
        Suspendre();
    }

    void Suspendre()
    {
        _lecteur.Pause();
        // Pendant un chargement, le titre précédent peut encore être audible.
        if (_lecteur.Engine.Playing) _lecteur.Engine.Pause();
    }

    void Lier(MPRemoteCommand commande, Action action)
    {
        commande.Enabled = true;
        _observateurs.Add(commande.AddTarget(_ =>
        {
            Dispatcher.UIThread.Post(action);
            return MPRemoteCommandHandlerStatus.Success;
        }));
    }

    async void ChangerTitre()
    {
        int version = ++_version;
        _reprendre = null;
        _pochette = null;
        Actualiser();
        try
        {
            // Le cache commun sait aussi lire les pochettes hors ligne.
            var image = await UI.Images.Get(_lecteur.Current?.Thumb, 600);
            if (image == null || version != _version) return;
            using var flux = new MemoryStream();
            image.Save(flux, JpegBitmapEncoderOptions.Default);
            using var donnees = NSData.FromArray(flux.ToArray());
            if (UIImage.LoadFromData(donnees) is not { } photo) return;
            _pochette = new MPMediaItemArtwork(photo.Size, _ => photo);
            Actualiser();
        }
        catch (Exception e) { Log.Write("Pochette de l'écran verrouillé", e); }
    }

    void Actualiser()
    {
        var p = _lecteur;
        var centre = MPNowPlayingInfoCenter.DefaultCenter;
        if (p.Current is not { } t) { centre.NowPlaying = null!; return; }
        centre.NowPlaying = new MPNowPlayingInfo
        {
            Title = t.Title, Artist = t.Artist, AlbumTitle = t.Album, Artwork = _pochette,
            PlaybackDuration = p.Duration, ElapsedPlaybackTime = p.Position,
            PlaybackRate = p.WantPlay && !p.Loading && p.Engine.Playing ? p.Engine.Speed : 0
        };
    }

    public override string Icon => UIApplication.SharedApplication.AlternateIconName ?? Icons.Default;

    public override Task<bool> SetIcon(string key)
    {
        var app = UIApplication.SharedApplication;
        if (key == Icon) return Task.FromResult(true);
        if (!app.SupportsAlternateIcons || !Array.Exists(Icons.All, i => i.key == key))
            return Task.FromResult(false);
        var resultat = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        app.SetAlternateIconName(key == Icons.Default ? null : key, erreur => resultat.TrySetResult(erreur == null));
        return resultat.Task;
    }

    public override string UpdateFile => "Hibiki.ipa";

    public override bool Share(string file)
    {
        var fenetre = UIApplication.SharedApplication.ConnectedScenes.ToArray().OfType<UIWindowScene>().SelectMany(s => s.Windows).FirstOrDefault(w => w.IsKeyWindow);
        var vue = fenetre?.RootViewController; if (vue?.View == null) return false; while (vue.PresentedViewController is { } dessus) vue = dessus;
        var partage = new UIActivityViewController(new NSObject[] { NSUrl.FromFilename(file) }, null);
        // Sur iPad, ce panneau doit partir d'un endroit précis de l'écran.
        if (partage.PopoverPresentationController is { } bulle) { bulle.SourceView = vue.View!; bulle.SourceRect = new CoreGraphics.CGRect(vue.View!.Bounds.Width / 2, vue.View.Bounds.Height / 2, 1, 1); bulle.PermittedArrowDirections = 0; }
        vue.PresentViewController(partage, true, null); return true;
    }

    public override void Tick()
    {
        using var retour = new UIImpactFeedbackGenerator(UIImpactFeedbackStyle.Light);
        retour.ImpactOccurred();
    }
}
