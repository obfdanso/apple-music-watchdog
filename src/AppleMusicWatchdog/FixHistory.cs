using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace AppleMusicWatchdog;

// What a fix did. The names are saved in fixes.json.
public enum FixKind { None, PausePlay, RestartSong, NextSong, RestartApp, Play }

public enum FixResult { Worked, Failed, Paused }   // Paused: Apple Music was paused during the fix

public sealed class Fix {
    public DateTime At;
    public FixKind Kind;
    public string Title = "";
    public string Artist = "";
    public FixResult Result;
}

// The recent fixes, newest first, kept in fixes.json between runs.
public sealed class FixHistory {
    const int Maximum = 50;
    readonly string path;
    readonly Log log;
    readonly List<Fix> fixes = new List<Fix>();

    public FixHistory(string path, Log log) {
        this.path = path;
        this.log = log;
        if (!File.Exists(path)) return;
        try {
            foreach (Dictionary<string, object> row in (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path))) {
                string Text(string name) => row.TryGetValue(name, out var value) ? value as string ?? "" : "";
                Enum.TryParse(Text("Kind"), out FixKind kind);
                if (!Enum.TryParse(Text("Result"), out FixResult result)) result = FixResult.Failed;
                fixes.Add(new Fix {
                    At = DateTimeOffset.Parse(Text("At"), CultureInfo.InvariantCulture).LocalDateTime,
                    Kind = kind, Title = Text("Title"), Artist = Text("Artist"), Result = result,
                });
            }
        }
        catch (Exception e) { log.Write("Couldn't read the whole fix history: " + e.Message); }
    }

    public IReadOnlyList<Fix> Fixes => fixes;

    // Goes up whenever the history changes, so the window knows to redraw it.
    public int Version { get; private set; }

    public void Add(Fix fix) {
        fixes.Insert(0, fix);
        if (fixes.Count > Maximum) fixes.RemoveRange(Maximum, fixes.Count - Maximum);
        Save();
    }

    public void Clear() {
        fixes.Clear();
        Save();
    }

    public void Save() {
        Version++;
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            SafeFile.Write(path, new JavaScriptSerializer().Serialize(fixes.Select(fix => new Dictionary<string, object> {
                ["At"] = fix.At.ToString("o"), ["Kind"] = fix.Kind.ToString(), ["Title"] = fix.Title, ["Artist"] = fix.Artist, ["Result"] = fix.Result.ToString(),
            })));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.Write("Couldn't save the fix history: " + e.Message); }
    }
}
