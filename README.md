<p align="center"><img src="mobile/icones/violet.png" width="128" alt="Hibiki icon"></p>

<h1 align="center">Hibiki</h1>

<p align="center">A free, lightweight music player for Windows, Android and iPhone.</p>

Hibiki streams audio from YouTube and wraps it in a fast, animated, native interface. No account, no ads, and your library stays on your device.

> The app's interface is currently in French only.

## Features

- **Smooth playback**: crossfade between songs, volume normalization, preloading of the next track, 10-band equalizer
- **Recommendations that don't loop**: a local algorithm mixes songs you like with new ones, and lets recently played songs rest
- **Offline mode**: download songs, albums and playlists
- **Playlists**: create, reorder, and import public playlists from Spotify or YouTube
- **Synced lyrics**: tap a line to jump to it
- **Background playback** with lock screen, notification and headset controls
- **Sleep timer**, queue editing, listening history
- **Ten app icons** to choose from on phones

## Status

| Platform | Requirements | State |
|---|---|---|
| Windows | Windows 10 (2004) or later, 64-bit | In daily use |
| Android | Android 7 or later, 64-bit ARM | Tested on an emulator |
| iPhone | iOS 15 or later | Launches on a simulator; playback not tested yet |

There is no packaged release yet: for now, build Hibiki from source.

## Building

### Windows

Requires the .NET 8 SDK or later.

```
dotnet build Hibiki.csproj -c Release
```

If [yt-dlp](https://github.com/yt-dlp/yt-dlp) is on your `PATH`, Hibiki uses it as a fallback when a song can't be opened.

### Android

Requires the .NET 10 SDK with the `android` workload, JDK 21 and Android SDK platform 36.

```
dotnet build mobile/android/Hibiki.Android.csproj -c Release
```

The build is signed with a debug key unless you put your own in `mobile/signature/`, which is never committed.

### iPhone

Requires a Mac. Run the **Hibiki for iOS** workflow from the Actions tab: it produces an unsigned `.ipa` to install with AltStore or Sideloadly.

## Project layout

| Folder | Contents |
|---|---|
| `Core/`, `Audio/` | Catalog, library, recommendations and audio engine, shared by every platform |
| `UI/` | Windows interface (WPF) |
| `mobile/Hibiki/` | Phone interface (Avalonia) |
| `mobile/android/`, `mobile/ios/` | Platform-specific code |
| `tests/`, `mobile/essai/` | Automated checks |

## Credits

Built with [YoutubeExplode](https://github.com/Tyrrrz/YoutubeExplode), [Avalonia](https://github.com/AvaloniaUI/Avalonia), [NAudio](https://github.com/naudio/NAudio), [Concentus](https://github.com/lostromb/concentus) and Microsoft's [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons). Lyrics come from [LRCLIB](https://lrclib.net).

## Disclaimer

Hibiki is an unofficial personal project, not affiliated with or endorsed by YouTube, Google or Spotify. Music belongs to its respective owners. You are responsible for complying with the terms of the services you use and the laws of your country.
