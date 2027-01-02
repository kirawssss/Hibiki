using System;
using System.Windows.Threading;
using Windows.Media;
using Windows.Storage.Streams;

namespace Hibiki.Core;

/// <summary>Touches multimédia du clavier et carte « en lecture » de Windows.</summary>
public sealed class MediaKeys
{
    readonly SystemMediaTransportControls _c; readonly Player _p;
    public MediaKeys(IntPtr hwnd, Player p, Dispatcher ui)
    {
        _p = p; _c = SystemMediaTransportControlsInterop.GetForWindow(hwnd);
        _c.IsEnabled = _c.IsPlayEnabled = _c.IsPauseEnabled = _c.IsNextEnabled = _c.IsPreviousEnabled = true;
        _c.ButtonPressed += (_, e) => ui.BeginInvoke(() =>
        {
            switch (e.Button)
            {
                case SystemMediaTransportControlsButton.Play: p.Resume(); break;
                case SystemMediaTransportControlsButton.Pause: p.Pause(); break;
                case SystemMediaTransportControlsButton.Next: p.Next(); break;
                case SystemMediaTransportControlsButton.Previous: p.Previous(); break;
            }
        });
        _c.PlaybackPositionChangeRequested += (_, e) => ui.BeginInvoke(() => p.Seek(e.RequestedPlaybackPosition.TotalSeconds));
        p.TrackChanged += Track; p.StateChanged += State;
        if (p.Current != null) { Track(); State(); }
    }

    void Track()
    {
        if (_p.Current is not { } t) return;
        var d = _c.DisplayUpdater; d.Type = MediaPlaybackType.Music;
        d.MusicProperties.Title = t.Title; d.MusicProperties.Artist = t.Artist; d.MusicProperties.AlbumTitle = t.Album ?? "";
        d.Thumbnail = Uri.TryCreate(UI.Images.Sized(t.Thumb, 300), UriKind.Absolute, out var u) ? RandomAccessStreamReference.CreateFromUri(u) : null;
        d.Update();
    }

    void State()
    {
        _c.PlaybackStatus = _p.WantPlay ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;
        _c.PlaybackRate = _p.Engine.Speed;
        _c.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
        { EndTime = TimeSpan.FromSeconds(_p.Duration), MaxSeekTime = TimeSpan.FromSeconds(_p.Duration), Position = TimeSpan.FromSeconds(_p.Position) });
    }
}
