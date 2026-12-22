# Apple Music Watchdog

[![Tests](https://github.com/obfdanso/apple-music-watchdog/actions/workflows/tests.yml/badge.svg)](https://github.com/obfdanso/apple-music-watchdog/actions/workflows/tests.yml)

Keeps Apple Music for Windows playing when it goes quiet on a shaky internet connection.

![The watchdog's window: the waveform goes flat, the watchdog pauses and plays Apple Music, and the sound comes back](docs/fixing-the-sound.gif)

*The silence here is simulated for the recording. The watchdog, and the pause and play, are real.*

## The problem

When your connection drops for a moment, the Apple Music app on Windows can get stuck: the song still shows as playing and the progress bar may keep moving, but no sound comes out. Pausing and pressing play again brings the audio back. If you're asleep, at work, or across the room, nobody is there to press it, so the music just stops.

## What this does

A small app keeps an eye on Apple Music, either in a window or quietly in the background. If the app says it's playing but no sound has come out of it for 4 seconds in a row, the watchdog pauses and resumes playback for you, the same fix you'd do by hand.

- It only touches Apple Music. Other apps playing or paused in the background are left alone.
- The gap between songs is shorter than 4 seconds, so it doesn't set it off. A song that starts with a few seconds of silence might, which does no harm: the music just pauses and plays.
- If pausing and playing twice doesn't bring the sound back, it restarts the song, then skips to the next one. As a last resort it closes Apple Music, opens it again and presses play (at most once every half hour, and you can turn that off).
- Before each fix it checks that Apple Music's servers can be reached. If the internet is down, it waits for it to come back instead of pausing and playing over and over, then fixes the sound straight away. Between attempts it waits at least 20 seconds.
- While Apple Music is playing, it stops the PC from going to sleep. Otherwise sleep works as normal.
- It logs each fix so you can see in the morning what happened.

It works with any speakers or headphones (Bluetooth, USB or built-in), because it measures the sound Apple Music produces, not the output device.

## Requirements

- Windows 10 or 11
- The [Apple Music app](https://apps.microsoft.com/detail/9pfhdd62mxs1) from the Microsoft Store
- .NET Framework 4.8, which comes with Windows 11 and up-to-date Windows 10. Nothing to install.

## Quick start

1. [Download the installer](https://github.com/obfdanso/apple-music-watchdog/releases/latest/download/AppleMusicWatchdogSetup.exe) and run it. It installs just for you, so it doesn't ask for an administrator.
2. Start playing something in Apple Music.
3. Open **Apple Music Watchdog** from the Start menu.
4. Press **Start Watching**.

That's it. It watches Apple Music until you press **Stop Watching** or close the window.

The app isn't signed, so Windows may say it "protected your PC" when you run the installer. Choose **More info**, then **Run anyway**.

To update, run the newer installer. It stops the watchdog first, and your settings and fix history are kept.

If you'd rather not install it, [download the ZIP](https://github.com/obfdanso/apple-music-watchdog/releases/latest/download/apple-music-watchdog.zip), extract it to a folder where it can stay, and open `AppleMusicWatchdog.exe`. That adds the Start menu shortcut too. If you move the folder, open the app once from its new place, so the shortcut and starting at sign-in follow it.

If you'd rather not have a window, run `watchdog start` instead and it runs in the background until you stop it or restart your PC. To have it start in the background every time you sign in to Windows, turn on **Start when I sign in** in the window's Settings, or open a terminal in the watchdog's folder (see [Commands](#commands)) and run:

```
watchdog install
```

## The window

The window is styled after the Apple Music app. It's light or dark to match Windows, or whichever you pick under **Theme** in Settings. The whole window, sidebar and title bar included, is filled with the colours of the current song's artwork, like Apple Music, with see-through cards. Along the top are previous, play/pause and next buttons that control Apple Music, the current song with its artwork and how far into it you are (hover over it for the times), a mini player button, and a **Start Watching** / **Stop Watching** button. It doesn't start watching until you press that button. The sidebar has two pages:

- **Now Playing:** the song and artwork with a live waveform of the sound coming out of Apple Music. Below that, a bar shows what the watchdog is doing, such as "No sound for 2 sec. Pausing and playing at 4 sec." or "Waiting for the internet to come back". Then how many times it has fixed the music, how long it has been watching, the timer, the **Fix history** (each fix, newest first: what it did, during which song, when, and whether the sound came back), and which device the music is playing through (for example "oraimo Rover, Bluetooth headphones" or "This PC's speakers").
- **Settings:** how long the music can be silent before it pauses and plays, how long to wait before trying again, whether to restart Apple Music as a last resort, **Stay paused when I pause** (see below), notifications, the timer, whether to keep the PC awake while music plays, the theme (System, Light or Dark), whether to start at sign-in, whether closing the window hides it in the tray, and a list of the keyboard shortcuts. Changes take effect straight away.

![The Settings page](docs/settings.png)

For the **timer**, turn on **Stop after a set time** in Settings and pick a duration, or tap one of the presets (15 minutes to 4 hours). The countdown starts when you press **Start Watching**, and shows in Settings with a **+15 min** button for more time. When the time is up it stops watching and, unless you turn that off, pauses Apple Music. With **Fade out first** on, it turns Apple Music down slowly over the last 30 seconds before pausing, then puts the volume back.

The watchdog only fixes songs that Apple Music says are playing, so a song you pause is left alone. The one exception: if Apple Music stops while the internet is down, the watchdog presses play once the connection is back, because it can't tell whether you paused it or Apple Music gave up. Turn on **Stay paused when I pause** and it never presses play on paused music.

With **Notifications** on (the default), Windows shows a silent notification when the internet drops out, when it took more than pausing and playing to get the sound back (for example "Skipped to the next song"), or when nothing worked. They show up once the window has been opened at least once, since Windows needs the Start menu shortcut it adds.

Every fix is also written to the log (see [The log](#the-log)). The **Fix history** on Now Playing keeps the last 50 fixes, also after the window is closed, and **Clear** empties it.

The **mini player** (the button next to Start Watching, or press M) swaps the window for a small one that stays on top of other windows: the artwork, the song and how far into it you are, previous, play/pause and next, and whether the watchdog is watching (click that to start or stop). It's filled with the song's colours too. Drag it anywhere; it opens there next time. Double-click it, press Esc, or use the button in its corner to go back to the full window.

![The mini player](docs/mini-player.png)

**Keyboard shortcuts** work in both windows:

| Key | Does |
| --- | --- |
| Space | Play or pause |
| Left / Right | Previous or next song |
| W | Start or stop watching |
| M | Mini player, or back to the full window |
| Esc | Back to the full window, from the mini player |
| Ctrl+1 / Ctrl+2 | Now Playing or Settings |

Closing the window stops the watchdog. If you'd rather it kept going, turn on **Keep running in the tray when closed** in Settings. Then the close button hides the window in the system tray, off the taskbar, and the watchdog keeps working. Click the tray icon to bring the window back, or right-click it to see the current song, play, pause or skip, open the mini player, start or stop watching, or quit. Opening the shortcut again also brings the window back.

If the watchdog was already running in the background, opening the window takes over from it. Your settings are remembered for next time.

## Commands

Run these from a terminal (Command Prompt or PowerShell) in the watchdog's folder: `%LOCALAPPDATA%\Programs\Apple Music Watchdog` if you used the installer, or the one you extracted. `watchdog` on its own is the same as `watchdog ui`.

| Command              | What it does                                             |
| -------------------- | -------------------------------------------------------- |
| `watchdog ui`        | Open the window                                          |
| `watchdog start`     | Start the watchdog in the background, without a window   |
| `watchdog stop`      | Stop it                                                  |
| `watchdog restart`   | Stop and start again                                     |
| `watchdog status`    | Show whether it's running and the latest log entries     |
| `watchdog check`     | Show Apple Music's status and sound level for 5 seconds  |
| `watchdog install`   | Start it automatically when you sign in to Windows       |
| `watchdog uninstall` | Stop starting it at sign-in, and remove its shortcut     |
| `watchdog log`       | Open the log file                                        |

In PowerShell, type `.\watchdog` instead of `watchdog`.

## Checking that it works on your PC

Play a song and run `watchdog check`. You should see something like:

```
02:30:53  status=Playing  level=0.4752
02:30:54  status=Playing  level=0.2321
```

If `level` stays at `0.0000` while you can clearly hear music, detection isn't working on your setup. Please [open an issue](https://github.com/obfdanso/apple-music-watchdog/issues) with the output.

## The log

Every fix is written to `%LOCALAPPDATA%\AppleMusicWatchdog\watchdog.log`:

```
2026-11-04 03:12:40  Silent for 4s while 'Playing' ('Some Song'). Pausing and resuming (fix #1).
2026-11-04 03:12:45  After resume: level=0.3821
2026-11-04 04:20:02  Silent, and Apple Music can't be reached. Waiting for the connection to come back.
2026-11-04 04:21:37  The connection is back after 95s
2026-11-04 04:21:37  Still silent after the connection came back ('Other Song'). Pausing and resuming (fix #2).
```

A level above zero after the resume means the sound came back. A zero usually means the song was still buffering. If it stays silent, the watchdog tries its next fix after the cooldown. The log rolls over at 1 MB.

## Settings

The defaults suit most people. The easiest way to change them is in the window. They're saved to `%LOCALAPPDATA%\AppleMusicWatchdog\settings.json` and used in the background too (restart it with `watchdog restart` to pick up changes).

You can also give them on the command line. These win over the saved settings, for that run only:

```
watchdog ui -SilentSeconds 20 -CooldownSeconds 30
```

Use `watchdog run` instead of `watchdog ui` for the same without a window.

| Setting            | Default | Meaning                                                           |
| ------------------ | ------- | ----------------------------------------------------------------- |
| `-SilentSeconds`   | 4       | Seconds of silence while "Playing" before it steps in             |
| `-CooldownSeconds` | 20      | Minimum seconds between fixes                                     |
| `-Threshold`       | 0.0005  | Sound level (0 to 1) that counts as silence                       |
| `-AllowSleep`      | off     | Let the PC sleep even while music is playing                      |
| `-LogPath`         | see above | Where to write the log                                          |
| `-CheckHost`       | `amp-api.music.apple.com` | Server it connects to, to check the internet before a fix |

## Good to know

- **Laptop lid:** keeping the PC awake doesn't stop it sleeping when you close the lid. If you want music with the lid shut, set "When I close the lid" to "Do nothing" in Windows power settings.
- **Restarts:** after a restart it only comes back on its own if you turned on **Start when I sign in** (or ran `watchdog install`).
- **Restarting Apple Music:** when the watchdog restarts Apple Music as a last resort, Apple Music may not pick up exactly where it left off and can start a different song.
- **Taskbar:** the window shows up on the taskbar with its own icon: a white tile with a black pulse, or black with a white pulse when the taskbar is dark. If you pin it, the pin opens the window the same way the shortcut does.

## How it works

- **Is Apple Music playing?** Windows exposes each media app's playback state through its media controls (the same ones behind your keyboard's play/pause key). The watchdog reads Apple Music's state there and uses the same controls to pause and play.
- **Is any sound coming out?** The Windows Core Audio API reports a live level meter for each app's audio stream. Apple Music sends its sound through a helper process called `AMPLibraryAgent.exe`, so that's the stream the watchdog measures. The same API sets Apple Music's volume in the Windows volume mixer for the timer's fade-out.
- **Is the internet working?** Before a fix, it tries to connect to one of Apple Music's servers. If that fails, pausing and playing can't help, so it waits and tries again every 5 seconds.

The code is C# and WPF, in [`src/AppleMusicWatchdog`](src/AppleMusicWatchdog):

| File | What's in it |
| --- | --- |
| `Watchdog.cs` | Noticing the silence and fixing it |
| `WatchSession.cs` | Starting and stopping watching, and the timer |
| `MusicApp.cs` | Talking to Apple Music, and checking the internet |
| `AppAudio.cs` | The audio meter, volume and output device |
| `Settings.cs`, `FixHistory.cs`, `Log.cs` | What's saved |
| `MainWindow.xaml`, `MiniPlayer.xaml`, `TrayIcon.cs` | The window, the mini player and the tray icon |
| `Program.cs` | Starting up, and the `watchdog` commands |

## Uninstalling

If you used the installer, uninstall **Apple Music Watchdog** in Windows Settings, under **Apps**. If you used the ZIP, run these and delete the folder:

```
watchdog uninstall
watchdog stop
```

Either way, delete `%LOCALAPPDATA%\AppleMusicWatchdog` too if you want the log, saved settings and icon gone.

## Contributing

Bug reports and pull requests are welcome. If detection doesn't work for you, the output of `watchdog check` and your Windows and Apple Music versions help a lot.

To build it you need the [.NET SDK](https://dotnet.microsoft.com/download) (version 8 or newer). The app ends up in `src\AppleMusicWatchdog\bin\Release\net48`:

```
dotnet build src/AppleMusicWatchdog -c Release
dotnet test tests/AppleMusicWatchdog.Tests
```

The installer is [`installer/setup.iss`](installer/setup.iss). GitHub builds it, and the ZIP, for each version tag.

The tests run the watchdog against a pretend Apple Music, so they don't touch your music.

## License

[MIT](LICENSE)

This project isn't affiliated with or endorsed by Apple. Apple Music is a trademark of Apple Inc.
