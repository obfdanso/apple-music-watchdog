using System;
using System.IO;
using System.Linq;
using Xunit;

namespace AppleMusicWatchdog.Tests;

public sealed class WatchdogTests : IDisposable {
    readonly PretendAppleMusic music = new PretendAppleMusic();
    public void Dispose() => music.Dispose();
    FixResult LastResult => music.History.Fixes[0].Result;

    [Fact]
    public void Leaves_music_with_sound_alone() {
        music.Wait(60);
        Assert.Empty(music.Calls);
    }

    [Fact]
    public void Leaves_a_short_silence_alone() {
        music.Loudness = 0; music.Wait(3);
        music.Loudness = 0.3f; music.Wait(10);
        Assert.Empty(music.Calls);
    }

    [Fact]
    public void Does_nothing_until_you_start_watching() {
        music.Watchdog.Active = false;
        music.Loudness = 0; music.Wait(60);
        Assert.Empty(music.Calls);
    }

    [Fact]
    public void Leaves_paused_music_alone() {
        music.Playback = PlayerStatus.Paused;
        music.Loudness = 0; music.Wait(60);
        Assert.Empty(music.Calls);
    }

    [Fact]
    public void Pauses_and_plays_after_4_seconds_of_silence() {
        music.GoSilentUntilFixed();
        music.Loudness = 0.3f; music.Wait(5);
        Assert.Equal("pause,play", music.Pressed);
        Assert.Equal(FixResult.Worked, LastResult);
        Assert.Empty(music.Notifications);
    }

    [Fact]
    public void Tries_harder_each_time_restarting_Apple_Music_once_at_the_end() {
        music.Loudness = 0; music.Wait(200);
        Assert.StartsWith("pause,play,pause,play,previous,next,close,open,play,pause,play", music.Pressed);
        // Still silent over half an hour later: it doesn't restart it again.
        music.Now = music.Now.AddMinutes(31); music.Wait(60);
        Assert.Single(music.Calls, "open");
        Assert.Contains("Couldn't get the sound back", music.Notifications);
    }

    [Fact]
    public void Restarts_Apple_Music_again_for_a_new_silence_after_half_an_hour() {
        music.Loudness = 0; music.Wait(200);
        music.Loudness = 0.3f; music.Wait(10);
        music.Now = music.Now.AddMinutes(31);
        music.Loudness = 0; music.Wait(200);
        Assert.Equal(2, music.Calls.Count(call => call == "open"));
    }

    [Fact]
    public void Never_restarts_Apple_Music_when_that_is_switched_off() {
        music.Settings.RestartAppleMusic = false;
        music.Loudness = 0; music.Wait(200);
        Assert.DoesNotContain("close", music.Calls);
    }

    [Fact]
    public void Presses_play_if_pausing_went_through_but_Apple_Music_gave_an_error() {
        music.PauseError = "Apple Music didn't respond";
        music.Loudness = 0; music.Wait(6);
        Assert.Contains("pause", music.Calls);
        Assert.Equal(PlayerStatus.Playing, music.Playback);
    }

    [Fact]
    public void Presses_play_when_it_closes_halfway_through_a_fix() {
        music.Loudness = 0;
        while (music.Watchdog.Phase != Phase.Paused) music.Wait(0.5);
        music.Watchdog.Finish();
        Assert.Equal("pause,play", music.Pressed);
    }

    [Fact]
    public void Your_buttons_take_over_from_a_fix() {
        music.Loudness = 0;
        while (music.Watchdog.Phase != Phase.Paused) music.Wait(0.5);
        music.Watchdog.Press(MediaButton.Next);
        Assert.Equal(Phase.Watching, music.Watchdog.Phase);
        Assert.Equal("pause,next", music.Pressed);
    }

    [Fact]
    public void Waits_for_the_internet_then_fixes_the_sound() {
        music.Online = false; music.Loudness = 0; music.Wait(30);
        Assert.Empty(music.Calls);
        Assert.Equal(Phase.Offline, music.Watchdog.Phase);
        music.Online = true; music.Wait(10);
        Assert.Equal("pause,play", music.Pressed);
    }

    [Theory]
    [InlineData(false, "play")]
    [InlineData(true, "")]
    public void Presses_play_if_Apple_Music_stopped_while_offline_unless_told_not_to(bool respectPause, string pressed) {
        music.Settings.RespectPause = respectPause;
        music.Online = false; music.Loudness = 0; music.Wait(30);
        music.Playback = PlayerStatus.Paused; music.Wait(5);
        music.Online = true; music.Wait(10);
        Assert.Equal(pressed, music.Pressed);
    }

    [Fact]
    public void Keeps_a_fix_you_paused_as_paused_after_you_press_play() {
        music.GoSilentUntilFixed();
        music.Playback = PlayerStatus.Paused; music.Wait(10);
        music.Playback = PlayerStatus.Playing; music.Loudness = 0.3f; music.Wait(5);
        Assert.Equal(FixResult.Paused, LastResult);
    }

    [Fact]
    public void Waits_for_a_song_that_is_still_loading() {
        music.GoSilentUntilFixed();
        music.Playback = PlayerStatus.Changing; music.Wait(5);
        music.Playback = PlayerStatus.Playing; music.Loudness = 0.3f; music.Wait(5);
        Assert.Equal(FixResult.Worked, LastResult);
    }

    [Fact]
    public void Counts_sound_that_comes_back_a_little_late() {
        music.GoSilentUntilFixed(); music.Wait(5);
        Assert.Equal(FixResult.Failed, LastResult);
        music.Loudness = 0.3f; music.Wait(2);
        Assert.Equal(FixResult.Worked, LastResult);
    }

    [Fact]
    public void History_is_still_there_after_a_restart_until_it_is_cleared() {
        music.GoSilentUntilFixed(); music.Wait(5);
        var fix = Assert.Single(music.OpenHistory().Fixes);
        Assert.Equal("Song", fix.Title);
        Assert.Equal(FixKind.PausePlay, fix.Kind);
        music.History.Clear();
        Assert.Empty(music.OpenHistory().Fixes);
    }

    [Fact]
    public void Reads_the_history_the_PowerShell_version_saved() {
        File.WriteAllText(Path.Combine(music.Folder, "fixes.json"),
            "[{\"At\":\"2026-11-14T03:12:40.1234567+00:00\",\"Kind\":\"NextSong\",\"Title\":\"\u590f\u5929\",\"Artist\":\"A\",\"Result\":\"Failed\"}]", System.Text.Encoding.UTF8);
        var fix = Assert.Single(music.OpenHistory().Fixes);
        Assert.Equal("\u590f\u5929", fix.Title);
        Assert.Equal(FixKind.NextSong, fix.Kind);
        Assert.Equal(FixResult.Failed, fix.Result);
    }

    [Fact]
    public void Keeps_fixing_the_sound_while_another_program_has_the_log_open() {
        music.Log.Write("first");
        using (File.Open(music.Log.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) music.GoSilentUntilFixed();
        Assert.Equal("pause,play", music.Pressed);
    }

    [Fact]
    public void Log_keeps_song_names_in_other_alphabets() {
        music.Log.Write("\u590f\u5929");
        Assert.EndsWith("\u590f\u5929", File.ReadAllLines(music.Log.FilePath).Last());
    }

    [Fact]
    public void Log_starts_a_new_file_at_1_MB() {
        File.WriteAllText(music.Log.FilePath, new string('x', 1100 * 1024));
        music.Log.Write("after");
        Assert.True(new FileInfo(music.Log.FilePath).Length < 1024);
        Assert.True(File.Exists(music.Log.FilePath + ".old"));
    }
}
