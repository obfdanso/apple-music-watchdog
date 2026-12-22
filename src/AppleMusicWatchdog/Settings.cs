using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;

namespace AppleMusicWatchdog;

// The saved settings (settings.json). Values that make no sense, say from editing the
// file by hand, become the default or the nearest allowed value.
public sealed class Settings {
    public int SilentSeconds = 4;
    public int CooldownSeconds = 20;
    public bool KeepAwake = true;
    public bool StopAfterEnabled;
    public int StopAfterHours = 1;
    public int StopAfterMinutes;
    public bool PauseWhenDone = true;
    public bool FadeOut = true;
    public bool CloseToTray;
    public bool RestartAppleMusic = true;   // as a last resort, when nothing else brings the sound back
    public bool RespectPause;               // never press play on music that's paused
    public bool Notify = true;
    public string Theme = "System";         // "System" (follow Windows), "Light" or "Dark"
    public double RestoreVolume = -1;       // Apple Music's volume before a fade, until it's put back
    public double? MiniLeft;                // where the mini player was last
    public double? MiniTop;

    readonly string path;
    // Values from the command line, for this run only: what was given, and what was saved before.
    readonly Dictionary<string, KeyValuePair<object, object>> given = new Dictionary<string, KeyValuePair<object, object>>();

    public Settings(string path) {
        this.path = path;
    }

    public static Settings Load(string path) {
        var settings = new Settings(path);
        if (!File.Exists(path)) return settings;
        try {
            if (new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path)) is Dictionary<string, object> saved) settings.Read(saved);
        }
        catch (Exception) {
            // Can't be read: start with the defaults.
        }
        return settings;
    }

    void Read(Dictionary<string, object> saved) {
        string Text(string name) => saved.TryGetValue(name, out var value) && value != null ? Convert.ToString(value, CultureInfo.InvariantCulture).Trim() : null;
        int Number(string name, int minimum, int maximum, int standard) {
            if (!int.TryParse(Text(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int number)) number = standard;
            return Math.Min(maximum, Math.Max(minimum, number));
        }
        bool Switch(string name, bool standard) => Text(name) is string text ? text.Equals("true", StringComparison.OrdinalIgnoreCase) || text == "1" : standard;
        double? Real(string name) => double.TryParse(Text(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ? number : (double?)null;

        SilentSeconds = Number("SilentSeconds", 3, 600, SilentSeconds);
        // From before the default wait went from 12 seconds to 4. Every setting used to be
        // saved, defaults included, so 12 most likely means the old default.
        if (Text("SettingsVersion") == null && SilentSeconds == 12) SilentSeconds = 4;
        CooldownSeconds = Number("CooldownSeconds", 0, 3600, CooldownSeconds);
        StopAfterHours = Number("StopAfterHours", 0, 23, StopAfterHours);
        StopAfterMinutes = Number("StopAfterMinutes", 0, 59, StopAfterMinutes);
        KeepAwake = Switch("KeepAwake", KeepAwake);
        StopAfterEnabled = Switch("StopAfterEnabled", StopAfterEnabled);
        PauseWhenDone = Switch("PauseWhenDone", PauseWhenDone);
        FadeOut = Switch("FadeOut", FadeOut);
        CloseToTray = Switch("CloseToTray", CloseToTray);
        RestartAppleMusic = Switch("RestartAppleMusic", RestartAppleMusic);
        RespectPause = Switch("RespectPause", RespectPause);
        Notify = Switch("Notify", Notify);
        Theme = Text("Theme") is "Light" or "Dark" ? Text("Theme") : "System";
        RestoreVolume = Real("RestoreVolume") is double volume && volume <= 1 ? volume : -1;
        MiniLeft = Real("MiniLeft");
        MiniTop = Real("MiniTop");
    }

    public void UseForThisRun(int? silentSeconds, int? cooldownSeconds, bool allowSleep) {
        if (silentSeconds is int silent) {
            given["SilentSeconds"] = new KeyValuePair<object, object>(silent, SilentSeconds);
            SilentSeconds = silent;
        }
        if (cooldownSeconds is int cooldown) {
            given["CooldownSeconds"] = new KeyValuePair<object, object>(cooldown, CooldownSeconds);
            CooldownSeconds = cooldown;
        }
        if (allowSleep) {
            given["KeepAwake"] = new KeyValuePair<object, object>(false, KeepAwake);
            KeepAwake = false;
        }
    }

    public void Save() {
        var values = new Dictionary<string, object> {
            ["SilentSeconds"] = SilentSeconds, ["CooldownSeconds"] = CooldownSeconds, ["KeepAwake"] = KeepAwake,
            ["StopAfterEnabled"] = StopAfterEnabled, ["StopAfterHours"] = StopAfterHours, ["StopAfterMinutes"] = StopAfterMinutes,
            ["PauseWhenDone"] = PauseWhenDone, ["FadeOut"] = FadeOut, ["CloseToTray"] = CloseToTray,
            ["RestartAppleMusic"] = RestartAppleMusic, ["RespectPause"] = RespectPause, ["Notify"] = Notify, ["Theme"] = Theme,
            ["RestoreVolume"] = RestoreVolume, ["MiniLeft"] = MiniLeft, ["MiniTop"] = MiniTop, ["SettingsVersion"] = 2,
        };
        // Still the command-line value: keep what was saved before.
        foreach (var item in given) if (Equals(values[item.Key], item.Value.Key)) values[item.Key] = item.Value.Value;
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        SafeFile.Write(path, new JavaScriptSerializer().Serialize(values));
    }
}

static class SafeFile {
    // Writes a new file and swaps it in, so losing power halfway can't leave half a file.
    public static void Write(string path, string text) {
        string fresh = path + ".new";
        File.WriteAllText(fresh, text);
        if (File.Exists(path)) File.Replace(fresh, path, null);
        else File.Move(fresh, path);
    }
}
