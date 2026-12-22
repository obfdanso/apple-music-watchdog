using System;
using Xunit;

namespace AppleMusicWatchdog.Tests;

public sealed class TimerTests : IDisposable {
    readonly PretendAppleMusic music = new PretendAppleMusic();
    public void Dispose() => music.Dispose();

    public TimerTests() {
        music.Settings.StopAfterEnabled = true;
        music.Settings.StopAfterHours = 0;
        music.Settings.StopAfterMinutes = 45;
        music.MixerVolume = 0.8;
    }

    [Fact]
    public void Counts_down_from_when_you_start_watching() {
        music.Session.Start();
        Assert.Equal(music.Now.AddMinutes(45), music.Session.Deadline);
    }

    [Fact]
    public void Has_no_countdown_while_it_is_switched_off() {
        music.Settings.StopAfterEnabled = false;
        music.Session.Start();
        Assert.Null(music.Session.Deadline);
    }

    [Theory]
    [InlineData(-15, 0, 5)]
    [InlineData(90, 1, 30)]
    [InlineData(9999, 23, 55)]
    public void Keeps_between_5_minutes_and_23_hours_55(int minutes, int hours, int rest) {
        music.Session.SetTimer(minutes);
        Assert.Equal(hours, music.Settings.StopAfterHours);
        Assert.Equal(rest, music.Settings.StopAfterMinutes);
    }

    [Fact]
    public void Fades_out_pauses_and_puts_the_volume_back() {
        music.Session.Start();
        music.Wait(44.75 * 60);
        Assert.InRange(music.MixerVolume, 0.1, 0.3);   // halfway through the fade
        Assert.Empty(music.Calls);
        music.Wait(20);
        Assert.Equal("pause", music.Pressed);
        Assert.Equal(0.8, music.MixerVolume, 3);
        Assert.Equal(-1, music.Settings.RestoreVolume);
        Assert.False(music.Watchdog.Active);
        Assert.NotNull(music.Session.EndedAt);
    }

    [Fact]
    public void Leaves_the_music_playing_with_pausing_switched_off() {
        music.Settings.PauseWhenDone = false;
        music.Session.Start();
        music.Wait(46 * 60);
        Assert.Empty(music.Calls);
        Assert.Equal(0.8, music.MixerVolume, 3);
        Assert.False(music.Watchdog.Active);
    }

    [Fact]
    public void Pauses_again_before_turning_the_volume_up_if_Apple_Music_did_not_pause() {
        music.Session.Start();
        music.IgnoresPause = true;
        music.Wait(45 * 60 + 2);
        Assert.Equal("pause,pause", music.Pressed);
    }

    [Fact]
    public void More_time_brings_the_volume_back_up() {
        music.Session.Start();
        music.Wait(44.75 * 60);
        music.Session.Extend(15);
        Assert.Equal(0.8, music.MixerVolume, 3);
        music.Wait(60);
        Assert.True(music.Watchdog.Active);
    }

    [Fact]
    public void Puts_the_volume_back_later_if_Apple_Music_closed_during_the_fade() {
        music.Session.Start();
        music.Wait(44.75 * 60);
        music.IsOpen = false;
        music.Session.Stop();
        Assert.Equal(0.8, music.Settings.RestoreVolume, 3);
        music.IsOpen = true;
        music.Wait(1);
        Assert.Equal(0.8, music.MixerVolume, 3);
        Assert.Equal(-1, music.Settings.RestoreVolume);
    }
}
