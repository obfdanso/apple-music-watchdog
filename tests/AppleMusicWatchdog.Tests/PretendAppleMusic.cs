using System;
using System.Collections.Generic;
using System.IO;

namespace AppleMusicWatchdog.Tests;

// A pretend Apple Music, internet connection and clock, so nothing real is paused,
// closed or waited for.
sealed class PretendAppleMusic : IMusicApp, IMusicSession, IConnection, IDisposable {
    public readonly string Folder = Path.Combine(Path.GetTempPath(), "watchdog-tests", Guid.NewGuid().ToString("N"));
    public readonly List<string> Calls = new List<string>();   // the buttons the watchdog pressed
    public DateTime Now = new DateTime(2026, 1, 1, 12, 0, 0);
    public PlayerStatus Playback = PlayerStatus.Playing;
    public float Loudness = 0.3f;
    public double MixerVolume = 1;
    public bool IsOpen = true;
    public bool Online = true;
    public string PauseError;   // set to make pausing fail after it went through
    public bool IgnoresPause;

    public readonly Settings Settings;
    public readonly Log Log;
    public readonly FixHistory History;
    public readonly Watchdog Watchdog;
    public readonly WatchSession Session;

    public PretendAppleMusic() {
        Directory.CreateDirectory(Folder);
        Settings = new Settings(SettingsPath);
        Log = new Log(Path.Combine(Folder, "watchdog.log"), () => Now);
        History = OpenHistory();
        Watchdog = new Watchdog(this, this, Settings, Log, History, (title, text) => Notifications.Add(title), () => Now) { Active = true };
        Session = new WatchSession(Watchdog, this, Settings, Log, () => Now);
    }

    public string SettingsPath => Path.Combine(Folder, "settings.json");
    public List<string> Notifications { get; } = new List<string>();
    public string Pressed => string.Join(",", Calls);
    public FixHistory OpenHistory() => new FixHistory(Path.Combine(Folder, "fixes.json"), Log);
    public void Dispose() => Directory.Delete(Folder, true);

    // Lets the given number of pretend seconds pass, checking twice a second like the app.
    public void Wait(double seconds) {
        for (int i = 0; i < seconds * 2; i++) {
            Watchdog.Step();
            Session.Step();
            Session.StepFade();
            Now = Now.AddSeconds(0.5);
        }
    }

    // Goes silent, and stops right after the watchdog presses play again.
    public void GoSilentUntilFixed() {
        Loudness = 0;
        for (int i = 0; i < 100 && Watchdog.Phase != Phase.Resumed; i++) Wait(0.5);
        Xunit.Assert.Equal(Phase.Resumed, Watchdog.Phase);
    }

    public IMusicSession FindSession() => IsOpen ? this : null;
    public void Reconnect() { }
    public float Level => IsOpen ? Loudness : -1;
    public float Volume => IsOpen ? (float)MixerVolume : -1;
    public bool SetVolume(double volume) {
        if (IsOpen) MixerVolume = volume;
        return IsOpen;
    }
    public void KeepAwake(bool on) { }
    public void Close() { Calls.Add("close"); IsOpen = false; }
    public void Open(string appId) { Calls.Add("open"); IsOpen = true; Playback = PlayerStatus.Paused; }

    string IMusicSession.AppId => "AppleMusic";
    public PlayerStatus Status => Playback;
    public bool CanGoBack => true;
    public bool CanSkip => true;
    public void Play() { Calls.Add("play"); Playback = PlayerStatus.Playing; }
    public void Pause() {
        Calls.Add("pause");
        if (!IgnoresPause) Playback = PlayerStatus.Paused;
        if (PauseError != null) throw new TimeoutException(PauseError);
    }
    public void Previous() => Calls.Add("previous");
    public void Next() => Calls.Add("next");
    public Song ReadSong() => new Song { Title = "Song", Artist = "Artist" };
    public Timeline ReadTimeline() => new Timeline { Position = 30, PositionAt = Now, Duration = 180 };

    public bool Checking { get; private set; }
    public void Start() => Checking = true;
    public bool? Result() { Checking = false; return Online; }
    public void Stop() => Checking = false;
}
