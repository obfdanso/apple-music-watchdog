using System;
using System.Diagnostics;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace AppleMusicWatchdog;

public enum PlayerStatus { NotRunning, Closed, Opened, Changing, Stopped, Playing, Paused }

public sealed class Song {
    public string Title = "";
    public string Artist = "";                       // Apple Music sends "Artist - Album" here
    public IRandomAccessStreamReference Artwork;
}

public struct Timeline {
    public double Position;       // seconds into the song when Apple Music last said
    public DateTime PositionAt;   // when it said so
    public double Duration;       // 0 if unknown
}

// Apple Music, as the watchdog sees it. The tests have a pretend one.
public interface IMusicApp {
    IMusicSession FindSession();   // null if Apple Music isn't open
    void Reconnect();
    float Level { get; }           // how loud it is (0 to 1), or -1 if it has no sound open
    float Volume { get; }          // in the Windows volume mixer, or -1
    bool SetVolume(double volume); // false if Apple Music isn't open
    void KeepAwake(bool on);
    void Close();
    void Open(string appId);
}

public interface IMusicSession {
    string AppId { get; }
    PlayerStatus Status { get; }
    bool CanGoBack { get; }
    bool CanSkip { get; }
    void Play();
    void Pause();
    void Previous();
    void Next();
    Song ReadSong();
    Timeline ReadTimeline();
}

public interface IConnection {
    bool Checking { get; }
    void Start();
    bool? Result();   // null while it's still going
    void Stop();
}

// The real one, through Windows' media controls (the same ones behind the keyboard's
// play/pause key) and its audio meters.
public sealed class WindowsMusicApp : IMusicApp {
    // Apple Music plays its sound through AMPLibraryAgent.exe, not AppleMusic.exe.
    public static readonly string[] Processes = { "AMPLibraryAgent", "AppleMusic" };
    GlobalSystemMediaTransportControlsSessionManager manager;

    public WindowsMusicApp() => Reconnect();

    public void Reconnect() => manager = Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());

    public IMusicSession FindSession() {
        var session = manager.GetSessions().FirstOrDefault(s => s.SourceAppUserModelId.IndexOf("AppleMusic", StringComparison.OrdinalIgnoreCase) >= 0
            && s.SourceAppUserModelId != Program.AppId);
        return session == null ? null : new Session(session);
    }

    public float Level => AppAudio.GetPeak(Processes);
    public float Volume => AppAudio.GetVolume(Processes);
    public bool SetVolume(double volume) => AppAudio.SetVolume(Processes, (float)volume) > 0;
    public void KeepAwake(bool on) => AppAudio.SetKeepAwake(on);

    public void Close() {
        foreach (var process in Processes.SelectMany(Process.GetProcessesByName)) {
            using (process) {
                try { process.Kill(); }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }   // already closing
            }
        }
    }

    public void Open(string appId) => Process.Start("explorer.exe", "shell:AppsFolder\\" + appId)?.Dispose();

    // Not forever: if Apple Music never answers, the watchdog would hang with it.
    public static T Wait<T>(IAsyncOperation<T> operation) {
        var task = operation.AsTask();
        if (!task.Wait(5000)) throw new TimeoutException("Apple Music didn't respond");
        return task.Result;
    }

    sealed class Session : IMusicSession {
        readonly GlobalSystemMediaTransportControlsSession session;
        public Session(GlobalSystemMediaTransportControlsSession session) => this.session = session;

        public string AppId => session.SourceAppUserModelId;
        public PlayerStatus Status => (PlayerStatus)Enum.Parse(typeof(PlayerStatus), session.GetPlaybackInfo().PlaybackStatus.ToString());
        public bool CanGoBack => session.GetPlaybackInfo().Controls.IsPreviousEnabled;
        public bool CanSkip => session.GetPlaybackInfo().Controls.IsNextEnabled;
        public void Play() => Wait(session.TryPlayAsync());
        public void Pause() => Wait(session.TryPauseAsync());
        public void Previous() => Wait(session.TrySkipPreviousAsync());
        public void Next() => Wait(session.TrySkipNextAsync());

        public Song ReadSong() {
            var song = Wait(session.TryGetMediaPropertiesAsync());
            return new Song { Title = song.Title ?? "", Artist = song.Artist ?? "", Artwork = song.Thumbnail };
        }

        public Timeline ReadTimeline() {
            var timeline = session.GetTimelineProperties();
            return new Timeline {
                Position = timeline.Position.TotalSeconds,
                PositionAt = timeline.LastUpdatedTime.LocalDateTime,
                Duration = (timeline.EndTime - timeline.StartTime).TotalSeconds,
            };
        }
    }
}

// Checks, in the background, whether Apple Music's servers can be reached. Pausing and
// playing can't help while they can't.
public sealed class Connection : IConnection {
    readonly string host;
    TcpClient client;
    Task task;
    DateTime until;

    public Connection(string host) => this.host = host;

    public bool Checking => client != null;

    public void Start() {
        Stop();
        client = new TcpClient();
        task = client.ConnectAsync(host, 443);
        until = DateTime.UtcNow.AddSeconds(5);
    }

    public bool? Result() {
        if (task == null) return null;
        bool online = false;
        if (task.IsCompleted) {
            online = task.Status == TaskStatus.RanToCompletion;
            _ = task.Exception;   // seen, so .NET doesn't report it as unhandled
        }
        else if (DateTime.UtcNow < until) return null;
        Stop();
        return online;
    }

    public void Stop() {
        client?.Dispose();
        client = null;
        task = null;
    }
}
