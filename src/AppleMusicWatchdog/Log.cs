using System;
using System.IO;
using System.Text;

namespace AppleMusicWatchdog;

public sealed class Log {
    const long MaxBytes = 1024 * 1024;
    readonly Func<DateTime> clock;

    public Log(string path, Func<DateTime> clock = null) {
        FilePath = Path.GetFullPath(path);
        this.clock = clock ?? (() => DateTime.Now);
    }

    public string FilePath { get; }

    // Another program can have the log open for a moment (a backup, say). Losing a line
    // is better than the watchdog stopping.
    public void Write(string message) {
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            var file = new FileInfo(FilePath);
            if (file.Exists && file.Length > MaxBytes) {
                File.Delete(FilePath + ".old");
                file.MoveTo(FilePath + ".old");
            }
            File.AppendAllText(FilePath, $"{clock():yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}", Encoding.UTF8);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void Error(Exception error) => Write("Error: " + error.GetBaseException().Message);
}
