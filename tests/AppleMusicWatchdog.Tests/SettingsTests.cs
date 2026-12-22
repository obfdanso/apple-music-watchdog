using System;
using System.IO;
using Xunit;

namespace AppleMusicWatchdog.Tests;

public sealed class SettingsTests : IDisposable {
    readonly string path = Path.Combine(Path.GetTempPath(), $"watchdog-{Guid.NewGuid():N}.json");
    public void Dispose() => File.Delete(path);

    Settings Load(string json) {
        File.WriteAllText(path, json);
        return Settings.Load(path);
    }

    [Fact]
    public void Replaces_values_that_make_no_sense() {
        var settings = Load("{ \"SilentSeconds\": \"abc\", \"CooldownSeconds\": 99999, \"KeepAwake\": \"false\", \"Theme\": \"Pink\", \"RestoreVolume\": 7, \"SettingsVersion\": 2 }");
        Assert.Equal(4, settings.SilentSeconds);
        Assert.Equal(3600, settings.CooldownSeconds);
        Assert.False(settings.KeepAwake);
        Assert.Equal("System", settings.Theme);
        Assert.Equal(-1, settings.RestoreVolume);
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("")]
    [InlineData("[1, 2]")]
    public void Starts_with_the_defaults_when_the_file_is_broken(string json) => Assert.Equal(4, Load(json).SilentSeconds);

    [Fact]
    public void Moves_the_old_12_second_default_to_4() {
        Assert.Equal(4, Load("{ \"SilentSeconds\": 12 }").SilentSeconds);
        Assert.Equal(12, Load("{ \"SilentSeconds\": 12, \"SettingsVersion\": 2 }").SilentSeconds);
    }

    [Fact]
    public void Does_not_save_values_given_on_the_command_line() {
        var settings = Load("{ \"SilentSeconds\": 7, \"SettingsVersion\": 2 }");
        settings.UseForThisRun(30, null, allowSleep: true);
        Assert.Equal(30, settings.SilentSeconds);
        settings.Theme = "Dark";
        settings.Save();
        var saved = Settings.Load(path);
        Assert.Equal(7, saved.SilentSeconds);
        Assert.True(saved.KeepAwake);
        Assert.Equal("Dark", saved.Theme);
    }

    [Fact]
    public void Keeps_everything_you_change() {
        var settings = new Settings(path) { SilentSeconds = 9, StopAfterEnabled = true, StopAfterHours = 2, FadeOut = false, RestoreVolume = 0.35, MiniLeft = -120.5 };
        settings.Save();
        settings.Save();   // over the first one
        var saved = Settings.Load(path);
        Assert.Equal(9, saved.SilentSeconds);
        Assert.True(saved.StopAfterEnabled);
        Assert.Equal(2, saved.StopAfterHours);
        Assert.False(saved.FadeOut);
        Assert.Equal(0.35, saved.RestoreVolume);
        Assert.Equal(-120.5, saved.MiniLeft);
        Assert.Null(saved.MiniTop);
    }
}
