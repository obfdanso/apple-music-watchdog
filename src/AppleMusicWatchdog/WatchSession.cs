using System;

namespace AppleMusicWatchdog;

// Starting and stopping watching, and the timer: its countdown, the fade-out, and what
// happens when the time is up.
public sealed class WatchSession {
    const int FadeSeconds = 30;
    readonly Watchdog watchdog;
    readonly IMusicApp app;
    readonly Settings settings;
    readonly Log log;
    readonly Func<DateTime> clock;
    DateTime fadeStart;
    DateTime? restoreAt;   // when to put the volume back after pausing
    bool pauseRetried;

    public WatchSession(Watchdog watchdog, IMusicApp app, Settings settings, Log log, Func<DateTime> clock = null) {
        this.watchdog = watchdog;
        this.app = app;
        this.settings = settings;
        this.log = log;
        this.clock = clock ?? (() => DateTime.Now);
    }

    public DateTime? Deadline { get; private set; }
    public DateTime? EndedAt { get; private set; }
    public DateTime ActiveSince { get; private set; }
    public bool Fading => watchdog.FadeFrom >= 0;
    public int TimerMinutes => Math.Max(1, settings.StopAfterHours * 60 + settings.StopAfterMinutes);

    public void Start() {
        watchdog.Active = true;
        ActiveSince = clock();
        ResetTimer();
        log.Write("Started watching");
    }

    public void Stop(string reason = "Stopped watching") {
        // Puts the volume back straight away, unless the timer is about to (TimeIsUp).
        if (restoreAt == null) StopFade();
        watchdog.StopWatching();
        Deadline = null;
        log.Write(reason);
    }

    public void Toggle() {
        if (watchdog.Active) Stop();
        else Start();
    }

    // Starts the countdown from now, if the timer is on.
    public void ResetTimer() {
        StopFade();
        EndedAt = null;
        Deadline = watchdog.Active && settings.StopAfterEnabled ? clock().AddMinutes(TimerMinutes) : null;
    }

    public void SetTimer(int minutes) {
        minutes = Math.Min(23 * 60 + 55, Math.Max(5, minutes));
        settings.StopAfterHours = minutes / 60;
        settings.StopAfterMinutes = minutes % 60;
        settings.Save();
        ResetTimer();
    }

    // More time this once, without changing the timer's length.
    public void Extend(int minutes) {
        if (Deadline == null) return;
        StopFade();   // if it had started fading out, the volume goes back up
        Deadline = Deadline.Value.AddMinutes(minutes);
        log.Write($"Timer extended to {Deadline:HH:mm}");
    }

    // Called twice a second: starts the fade, ends the session, and puts the volume back,
    // each when it's time.
    public void Step() {
        var now = clock();
        bool playing = watchdog.Status == PlayerStatus.Playing;
        if (Deadline is DateTime end) {
            if (now >= end) TimeIsUp();
            else if (settings.PauseWhenDone && settings.FadeOut && !Fading && playing && now >= end.AddSeconds(-FadeSeconds)) StartFade();
        }
        if (restoreAt is DateTime restore && now >= restore) {
            if (playing && !pauseRetried) {
                // Still playing after the fade: try pausing once more before turning the
                // volume back up, rather than blasting the music at full volume.
                pauseRetried = true;
                restoreAt = now.AddSeconds(1.5);
                app.FindSession()?.Pause();
                log.Write("Apple Music was still playing after the timer. Pausing it again.");
            }
            else StopFade();
        }
    }

    void StartFade() {
        double volume = app.Volume;
        if (volume <= 0) return;
        watchdog.FadeFrom = volume;
        fadeStart = clock();
        // Saved, so the volume can still be put back if the PC shuts down mid-fade.
        settings.RestoreVolume = volume;
        settings.Save();
        log.Write("Fading out");
    }

    // Called ten times a second while fading.
    public void StepFade() {
        if (!Fading || Deadline is not DateTime end) return;
        double length = (end - fadeStart).TotalSeconds;
        double left = length > 0 ? Math.Max(0, 1 - (clock() - fadeStart).TotalSeconds / length) : 0;
        // Squared, so it sounds like an even fade rather than a sudden drop at the end.
        app.SetVolume(watchdog.FadeFrom * left * left);
    }

    // Ends a fade and puts the volume back.
    public void StopFade() {
        restoreAt = null;
        if (!Fading) return;
        bool restored = app.SetVolume(watchdog.FadeFrom);
        watchdog.FadeFrom = -1;
        // If Apple Music isn't open, the saved volume stays, and the watchdog puts it back
        // once it is.
        if (!restored) return;
        settings.RestoreVolume = -1;
        settings.Save();
    }

    void TimeIsUp() {
        string count = watchdog.Fixes switch { 0 => "no fixes needed", 1 => "fixed once", int n => $"fixed {n} times" };
        if (Fading) {
            // Put the volume back a moment after pausing, once it's quiet.
            restoreAt = clock().AddSeconds(1.5);
            pauseRetried = false;
        }
        Stop($"Time is up. Stopped watching ({count})");
        EndedAt = clock();
        if (!settings.PauseWhenDone) return;
        // Don't let a fix that's under way press play again afterwards.
        watchdog.CancelFix();
        var session = app.FindSession();
        // Anything but already paused or stopped (it may be between songs, say).
        if (session == null || session.Status is PlayerStatus.Paused or PlayerStatus.Stopped or PlayerStatus.Closed) return;
        session.Pause();
        log.Write("Paused Apple Music");
    }
}
