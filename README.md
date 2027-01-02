<p align="center"><img src="mobile/icones/violet.png" width="128" alt="Hibiki icon"></p>

<h1 align="center">Hibiki</h1>

<p align="center">A free, lightweight music player for Windows, Android and iPhone.</p>

Hibiki streams audio from YouTube and wraps it in a fast, animated, native interface. No account, no ads, and your library stays on your device.

> The app's interface is currently in French only.

## Download

Get the latest version from the [releases page](https://github.com/kirawssss/Hibiki/releases/latest).

- **Windows**: put `Hibiki.exe` in a folder of its own and run it. It needs the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (x64). Your library is stored next to it, in `donnees`.
- **Android**: open `Hibiki.apk` and allow installs from your browser or file manager when Android asks.
- **iPhone**: `Hibiki.ipa` is unsigned. Install it with AltStore or Sideloadly.

## Updates

Hibiki checks for a new version when it starts. On Windows and Android, it downloads the new version in the background, verifies its SHA-256 checksum, then offers to install it: nothing is installed until you say so. On Windows, the previous version is restored if the new one fails to start. On iPhone, Hibiki only tells you that a new version is out.

## Features

- **Smooth playback**: crossfade between songs, volume normalization, preloading of the next track, 10-band equalizer
- **DJ mode**: picks the upcoming song that follows best, then goes from one to the other like a DJ: beat-matched mix, filter, clean cut, echo, loop roll or vinyl brake. Songs can start and stop anywhere, and "Mix now" jumps on the next strong beat. Hibiki recognizes verses, choruses and drops: it waits for the end of a chorus and avoids two voices at once. On phones, it downloads nothing extra on mobile data or battery saver
- **Transition editor** (Windows): see both waveforms with their song sections, bars, volume and bass curves, change the move, length or position, listen to it, and keep your version for those two songs
- **Effects in the player**: a bass gauge from subtle to fully distorted (0 to 300 %) with six styles (Remix, Classic, Sub, Punch, 808, Distortion), one-tap speed up, slowed + reverb and nightcore, and your own saved effects, equalizer included
- **Spotify import**: paste one or more public playlist links, or open a CSV, JSON or ZIP export to bring over private playlists, liked songs and lists of more than 100 songs
- **Recommendations that don't loop**: a local algorithm mixes songs you like with new ones, lets recently played songs rest, and stops suggesting what you keep ignoring. Pick a mood: never played, to discover, safe bets, or surprise me
- **Move your library** between your PC and your phone with a simple file: no account, and nothing is overwritten
- **Instant search** in your own library while you type
- **Offline mode**: download songs, albums and playlists
- **Playlists**: create, reorder, and import public playlists from Spotify or YouTube
- **Synced lyrics**: tap a line to jump to it
- **Background playback** with lock screen, notification and headset controls
- **Sleep timer**, queue editing, listening history
- **Ten app icons** to choose from

## Status

| Platform | Requirements | State |
|---|---|---|
| Windows | Windows 10 (2004) or later, 64-bit | In daily use |
| Android | Android 7 or later, 64-bit ARM | Tested on an emulator |
| iPhone | iOS 15 or later | Launches on a simulator; playback not tested yet |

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
| `tests/`, `mobile/essai/`, `outils/essai-maj.py` | Automated checks |

## Credits

Built with [YoutubeExplode](https://github.com/Tyrrrz/YoutubeExplode), [Avalonia](https://github.com/AvaloniaUI/Avalonia), [NAudio](https://github.com/naudio/NAudio), [Concentus](https://github.com/lostromb/concentus) and Microsoft's [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons). Lyrics come from [LRCLIB](https://lrclib.net).

## Disclaimer

Hibiki is an unofficial personal project, not affiliated with or endorsed by YouTube, Google or Spotify. Music belongs to its respective owners. You are responsible for complying with the terms of the services you use and the laws of your country.
