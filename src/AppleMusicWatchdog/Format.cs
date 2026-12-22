using System;

namespace AppleMusicWatchdog;

static class Format {
    // 1:05, or 1:02:03 for long tracks.
    public static string SongTime(double seconds) {
        var time = TimeSpan.FromSeconds(Math.Floor(seconds));
        return time.TotalHours >= 1 ? Countdown(time) : $"{(int)time.TotalMinutes}:{time:ss}";
    }

    public static string Countdown(TimeSpan time) {
        if (time < TimeSpan.Zero) time = TimeSpan.Zero;
        return $"{(int)time.TotalHours}:{time:mm\\:ss}";
    }

    public static string Seconds(int seconds) =>
        seconds < 60 ? $"{seconds} sec" : seconds % 60 == 0 ? $"{seconds / 60} min" : $"{seconds / 60} min {seconds % 60} sec";

    public static string Minutes(int minutes) =>
        minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} hr" : $"{minutes / 60} hr {minutes % 60} min";

    public static string Ago(TimeSpan time) =>
        time.TotalMinutes < 1 ? "just now" : time.TotalMinutes < 60 ? $"{(int)time.TotalMinutes} min ago" : $"{(int)time.TotalHours} hr ago";

    // The next value a - or + button moves to. Steps get bigger as the value grows, so long
    // times don't take dozens of clicks. Each step applies below its limit.
    public static int NextStep(int value, int minimum, int maximum, bool up, params (int Below, int Step)[] steps) {
        int probe = up ? value : value - 1;
        int step = steps[steps.Length - 1].Step;
        foreach (var item in steps) {
            if (probe >= item.Below) continue;
            step = item.Step;
            break;
        }
        int next = up ? value / step * step + step : (value + step - 1) / step * step - step;
        return Math.Min(maximum, Math.Max(minimum, next));
    }
}
