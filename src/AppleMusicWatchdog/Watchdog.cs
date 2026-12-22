using System;

namespace AppleMusicWatchdog;

public enum Phase { Watching, Checking, Offline, Paused, Resumed, Restarting, Launching }

public enum MediaButton { PlayPause, Previous, Next }

// Notices when Apple Music says it's playing but no sound comes out, and gets the sound
// back. Step is called twice a second; a fix is spread over several calls (pause, then
// play 1.5s later, then check the level 3s after that), so the window stays responsive.
public sealed class Watchdog {
    // The ways to get the sound back, gentlest first. Each time one doesn't work, the next
    // silence gets the next one; once the sound comes back, it starts from the top again.
    // After these it restarts Apple Music (at most every half hour, and only if that's
    // switched on), then keeps to pausing and playing.
    static readonly FixKind[] FixSteps = { FixKind.PausePlay, FixKind.PausePlay, FixKind.RestartSong, FixKind.NextSong };

    readonly IMusicApp app;
    readonly IConnection connection;
    readonly Settings settings;
    readonly Log log;
    readonly Action<string, string> notify;
    readonly Func<DateTime> clock;

    IMusicSession fixSession;
    DateTime phaseAt;               // when the current fix moves to its next step
    DateTime songAt;                // when to read the song again
    DateTime restartedAt;           // when the watchdog last restarted Apple Music
    bool restartTried;              // whether it has restarted it since the sound last came back
    DateTime? backAt;               // when Apple Music came back after a restart
    string appId = "";              // to open it again after a restart
    DateTime probeAt;               // when to check the internet again while it's down
    DateTime offlineSince;
    DateTime? stoppedAt;            // when Apple Music stopped playing while the internet was down
    PlayerStatus lastStatus;
    Fix lastFix;
    Song brokenSong = new Song();   // the song that went silent
    string lastError = "";

    public Watchdog(IMusicApp app, IConnection connection, Settings settings, Log log, FixHistory history,
                    Action<string, string> notify, Func<DateTime> clock = null) {
        this.app = app;
        this.connection = connection;
        this.settings = settings;
        this.log = log;
        this.notify = notify;
        this.clock = clock ?? (() => DateTime.Now);
        History = history;
    }

    public double Threshold { get; set; } = 0.0005;
    public bool Active { get; set; }
    public FixHistory History { get; }
    public Phase Phase { get; private set; }
    public FixKind FixKind { get; private set; }
    public PlayerStatus Status { get; private set; }
    public float Level { get; private set; } = -1;
    public Song Song { get; private set; } = new Song();
    public Timeline Timeline { get; private set; }
    public DateTime? SilentSince { get; private set; }
    public DateTime CooldownUntil { get; private set; }
    public int Fixes { get; private set; }
    public int FailedFixes { get; private set; }    // in a row
    public bool PausedByYou { get; private set; }
    public double FadeFrom { get; set; } = -1;      // the volume before the timer started fading it out

    public void Step() {
        var now = clock();
        try {
            var session = app.FindSession();
            Status = session?.Status ?? PlayerStatus.NotRunning;
            bool playing = Status == PlayerStatus.Playing;
            // Paused (or stopped) since the last check, and not by the watchdog itself?
            if (lastStatus == PlayerStatus.Playing && session != null && !playing && Phase is not (Phase.Paused or Phase.Restarting or Phase.Launching)) PausedByYou = true;
            if (playing) PausedByYou = false;
            lastStatus = Status;
            Level = app.Level;
            PutVolumeBack();
            app.KeepAwake(Active && playing && settings.KeepAwake);
            ReadSong(session, now);

            switch (Phase) {
                case Phase.Checking: StepChecking(session, playing, now); break;
                case Phase.Offline: StepOffline(session, playing, now); break;
                case Phase.Paused:
                    if (now >= phaseAt) {
                        // Already playing again if you pressed play yourself in the meantime.
                        if (!playing) fixSession.Play();
                        Phase = Phase.Resumed;
                        phaseAt = now.AddSeconds(3);
                    }
                    break;
                case Phase.Restarting:
                    if (now >= phaseAt) {
                        app.Open(appId);
                        Phase = Phase.Launching;
                        phaseAt = now.AddSeconds(60);   // give up if it hasn't opened by then
                        backAt = null;
                    }
                    break;
                case Phase.Launching: StepLaunching(session, now); break;
                case Phase.Resumed: StepResumed(playing, now); break;
                default: StepWatching(playing, now); break;
            }
            lastError = "";
        }
        catch (Exception e) { Recover(e); }
    }

    // A fade-out was cut short (the PC shut down, say), or Apple Music was closed when the
    // volume should have been put back: do it now it's open.
    void PutVolumeBack() {
        if (settings.RestoreVolume < 0 || FadeFrom >= 0 || Level < 0 || !app.SetVolume(settings.RestoreVolume)) return;
        settings.RestoreVolume = -1;
        settings.Save();
        log.Write("Put the volume back after an unfinished fade-out");
    }

    void ReadSong(IMusicSession session, DateTime now) {
        if (session == null) {
            Song = new Song();
            Timeline = default;
            return;
        }
        if (now >= songAt) {
            try { Song = session.ReadSong(); } catch (Exception) { Song = new Song(); }
            songAt = now.AddSeconds(3);
        }
        try { Timeline = session.ReadTimeline(); } catch (Exception) { Timeline = default; }
    }

    // About to fix: first, is the internet working?
    void StepChecking(IMusicSession session, bool playing, DateTime now) {
        bool? online = connection.Result();
        if (!Active || !playing || Level >= Threshold) {
            // Sorted itself out (or you stopped watching) in the meantime.
            connection.Stop();
            Phase = Phase.Watching;
        }
        else if (online == true) {
            Phase = Phase.Watching;
            StartFix(session, ChooseFix(session, now), now, $"Silent for {SecondsSince(SilentSince, now):N0}s while 'Playing'");
        }
        else if (online == false) {
            log.Write("Silent, and Apple Music can't be reached. Waiting for the connection to come back.");
            notify("Apple Music can't connect", "No sound, and the internet seems to be down. The watchdog will fix the sound once it's back.");
            Phase = Phase.Offline;
            offlineSince = now;
            probeAt = now.AddSeconds(5);
            stoppedAt = null;
        }
    }

    // Waiting for the internet. Checks again every 5 seconds, then fixes the sound straight away.
    void StepOffline(IMusicSession session, bool playing, DateTime now) {
        if (playing) stoppedAt = null;
        else if (session != null) stoppedAt ??= now;
        bool? online = null;
        if (connection.Checking) {
            online = connection.Result();
            if (online == false) probeAt = now.AddSeconds(5);
        }
        else if (now >= probeAt) connection.Start();

        if (!Active || (playing && Level >= Threshold)) {
            // You stopped watching, or the sound came back by itself.
            if (Active) log.Write("Sound came back");
            connection.Stop();
            Phase = Phase.Watching;
            SilentSince = null;
        }
        else if (online == true) {
            log.Write($"The connection is back after {(now - offlineSince).TotalSeconds:N0}s");
            Phase = Phase.Watching;
            if (playing) StartFix(session, ChooseFix(session, now), now, "Still silent after the connection came back");
            else if (session != null && stoppedAt is DateTime stopped && (now - stopped).TotalMinutes < 10) {
                // It can't tell whether you paused it or Apple Music gave up, so with "Stay
                // paused when I pause" on, it leaves it paused.
                if (settings.RespectPause) log.Write("Apple Music was paused while the connection was down. Leaving it paused.");
                else StartFix(session, FixKind.Play, now, "Apple Music stopped while the connection was down");
            }
        }
    }

    // Once Apple Music is back, give it a few seconds to load the song before pressing play.
    void StepLaunching(IMusicSession session, DateTime now) {
        if (session != null) backAt ??= now;
        if (session != null && (now - backAt.Value).TotalSeconds >= 5) {
            session.Play();
            fixSession = session;
            Phase = Phase.Resumed;
            phaseAt = now.AddSeconds(5);
        }
        else if (now >= phaseAt) {
            log.Write("Apple Music didn't open again");
            CompleteFix(FixResult.Failed, now);
        }
    }

    void StepResumed(bool playing, DateTime now) {
        // A song that's still loading gets up to 10 seconds more.
        bool loading = Status == PlayerStatus.Changing;
        if (now < phaseAt.AddSeconds(loading ? 10 : 0)) return;
        if (playing || loading) {
            log.Write($"After resume: level={Level:N4}");
            CompleteFix(playing && Level >= Threshold ? FixResult.Worked : FixResult.Failed, now);
        }
        else {
            // Paused or stopped in the meantime (by you, say), so there's nothing to judge.
            log.Write("Apple Music stopped playing during the fix");
            CompleteFix(FixResult.Paused, now);
        }
    }

    void StepWatching(bool playing, DateTime now) {
        if (playing && Level >= Threshold) {
            if (lastFix is { Result: FixResult.Failed } && (now - lastFix.At).TotalSeconds < 60) {
                // The sound came back a little after the last fix was checked.
                lastFix.Result = FixResult.Worked;
                log.Write($"Sound came back {(now - lastFix.At).TotalSeconds:N0}s after the fix");
                History.Save();
            }
            FailedFixes = 0;
            restartTried = false;
        }
        if (Active && playing && Level < Threshold) SilentSince ??= now;
        else SilentSince = null;

        if (SilentSince != null && SecondsSince(SilentSince, now) >= settings.SilentSeconds && now >= CooldownUntil) {
            connection.Start();
            Phase = Phase.Checking;
        }
    }

    // Which fix to try next, given how many in a row haven't worked.
    FixKind ChooseFix(IMusicSession session, DateTime now) {
        bool all = FailedFixes >= FixSteps.Length;
        // If the last restart was under half an hour ago, it waits, and restarts on a later
        // attempt once the half hour is up.
        if (all && !restartTried && settings.RestartAppleMusic && (now - restartedAt).TotalMinutes >= 30) {
            restartTried = true;
            return FixKind.RestartApp;
        }
        var kind = all ? FixKind.PausePlay : FixSteps[FailedFixes];
        // "Skip back" only restarts the song a few seconds in; earlier, it goes to the previous song.
        if (kind == FixKind.RestartSong && (!session.CanGoBack || Timeline.Position < 5)) kind = FixKind.NextSong;
        if (kind == FixKind.NextSong && !session.CanSkip) kind = FixKind.PausePlay;
        return kind;
    }

    void StartFix(IMusicSession session, FixKind kind, DateTime now, string reason) {
        Fixes++;
        FixKind = kind;
        fixSession = session;
        brokenSong = Song;
        SilentSince = null;
        string doing = kind switch {
            FixKind.PausePlay => "Pausing and resuming",
            FixKind.RestartSong => "Restarting the song",
            FixKind.NextSong => "Skipping to the next song",
            FixKind.RestartApp => "Restarting Apple Music",
            _ => "Pressing play",
        };
        log.Write($"{reason} ('{(Song.Title == "" ? "?" : Song.Title)}'). {doing} (fix #{Fixes}).");
        switch (kind) {
            case FixKind.PausePlay:
                // Set first: if the pause goes through but Apple Music doesn't answer, play still gets pressed.
                Phase = Phase.Paused;
                phaseAt = now.AddSeconds(1.5);
                session.Pause();
                return;
            case FixKind.RestartApp:
                // Close it (it may not respond), open it again 2s later, then press play.
                appId = session.AppId;
                restartedAt = now;
                Phase = Phase.Restarting;
                phaseAt = now.AddSeconds(2);
                app.Close();
                return;
            case FixKind.RestartSong: session.Previous(); break;
            case FixKind.NextSong: session.Next(); break;
            default: session.Play(); break;
        }
        Phase = Phase.Resumed;
        phaseAt = now.AddSeconds(4);
    }

    // Notes whether the sound came back, so the next fix can try something else if it didn't.
    void CompleteFix(FixResult result, DateTime now) {
        lastFix = new Fix { At = now, Kind = FixKind, Title = brokenSong.Title, Artist = brokenSong.Artist, Result = result };
        History.Add(lastFix);
        if (result == FixResult.Worked) {
            FailedFixes = 0;
            restartTried = false;
        }
        else if (result == FixResult.Failed) FailedFixes++;

        string song = brokenSong.Title == "" ? "" : $" ({brokenSong.Title})";
        if (result == FixResult.Worked && FixKind != FixKind.PausePlay) {
            string did = FixKind switch {
                FixKind.RestartSong => "Restarted the song",
                FixKind.NextSong => "Skipped to the next song",
                FixKind.RestartApp => "Restarted Apple Music",
                _ => "Pressed play after the internet came back",
            };
            notify("The sound is back", did + song + ".");
        }
        else if (result == FixResult.Failed && FailedFixes == FixSteps.Length + 1) {
            notify("Couldn't get the sound back", $"Nothing the watchdog tried has worked{song}. It will keep trying about every {Math.Max(settings.CooldownSeconds, settings.SilentSeconds)} seconds.");
        }
        ForgetFix();
        CooldownUntil = now.AddSeconds(settings.CooldownSeconds);
    }

    void Recover(Exception error) {
        // Log each new error once rather than twice a second.
        string message = error.GetBaseException().Message;
        if (message != lastError) log.Write("Error: " + message);
        lastError = message;
        // The media controls can go stale if Apple Music restarts; get fresh ones.
        try { app.Reconnect(); } catch (Exception) { }
        SilentSince = null;
        // Restarting Apple Music is exactly when errors like this happen. Carry on, or it
        // would be left closed (or open but not playing).
        if (Phase is Phase.Restarting or Phase.Launching && (clock() - restartedAt).TotalSeconds < 90) return;
        // Paused for a fix: press play before giving up on it, so the music isn't left paused.
        if (Phase == Phase.Paused) try { fixSession.Play(); } catch (Exception) { }
        CancelFix();
    }

    // Stops whatever fix or check is under way, without pressing anything.
    public void CancelFix() {
        ForgetFix();
        connection.Stop();
    }

    void ForgetFix() {
        Phase = Phase.Watching;
        FixKind = FixKind.None;
        fixSession = null;
    }

    public void StopWatching() {
        Active = false;
        SilentSince = null;
        // A connection check or a wait for the internet is for a fix that won't happen now.
        if (Phase is Phase.Checking or Phase.Offline) CancelFix();
        app.KeepAwake(false);
    }

    // The previous, play/pause and next buttons.
    public void Press(MediaButton button) {
        var session = app.FindSession();
        if (session == null) return;
        // You're taking over, so a fix under way stops here.
        if (Phase is not (Phase.Restarting or Phase.Launching)) CancelFix();
        SilentSince = null;
        if (button == MediaButton.Previous) session.Previous();
        else if (button == MediaButton.Next) session.Next();
        else if (session.Status == PlayerStatus.Playing) session.Pause();
        else session.Play();
        songAt = DateTime.MinValue;   // read the song again straight away
        Step();
    }

    // Leaves things as they should be when the watchdog closes halfway through something.
    public void Finish() {
        try {
            if (Phase == Phase.Paused) {
                fixSession.Play();
                log.Write("Pressed play again before stopping");
            }
            else if (Phase == Phase.Restarting) {
                app.Open(appId);
                log.Write("Opened Apple Music again before stopping");
            }
        }
        catch (Exception e) { log.Error(e); }
        connection.Stop();
        app.KeepAwake(false);
    }

    static double SecondsSince(DateTime? time, DateTime now) => time is DateTime start ? (now - start).TotalSeconds : 0;
}
