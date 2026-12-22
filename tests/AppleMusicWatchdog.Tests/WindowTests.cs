using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;

namespace AppleMusicWatchdog.Tests;

public sealed class ThemeTests {
    [Fact]
    public void Both_themes_have_every_color_the_layouts_use() {
        string folder = AppDomain.CurrentDomain.BaseDirectory;
        while (!Directory.Exists(Path.Combine(folder, "src"))) folder = Path.GetDirectoryName(folder);
        var used = Directory.GetFiles(Path.Combine(folder, "src", "AppleMusicWatchdog"), "*.xaml")
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"DynamicResource c_(\w+)").Cast<Match>())
            .Select(match => match.Groups[1].Value).Distinct().ToList();
        Assert.True(used.Count > 5);
        Assert.Empty(used.Except(Theme.Dark.Keys));
        Assert.Equal(Theme.Dark.Keys.OrderBy(name => name), Theme.Light.Keys.OrderBy(name => name));
    }
}

public sealed class ArtworkTests {
    // A picture that's one colour on the left and another on the right.
    static BitmapSource Picture(Color left, Color right) {
        var bytes = new byte[64 * 64 * 4];
        for (int i = 0; i < 64 * 64; i++) {
            var color = i % 64 < 40 ? left : right;
            bytes[i * 4] = color.B;
            bytes[i * 4 + 1] = color.G;
            bytes[i * 4 + 2] = color.R;
            bytes[i * 4 + 3] = 255;
        }
        return BitmapSource.Create(64, 64, 96, 96, PixelFormats.Bgra32, null, bytes, 256);
    }

    [Fact]
    public void Finds_the_two_main_colors() {
        var (main, other) = Artwork.FindColors(Picture(Color.FromRgb(200, 30, 30), Color.FromRgb(30, 30, 200)));
        Assert.True(main.R > 150);
        Assert.True(other.B > 150);
    }

    [Fact]
    public void Prefers_a_real_color_over_a_black_background() =>
        Assert.True(Artwork.FindColors(Picture(Color.FromRgb(5, 5, 5), Color.FromRgb(30, 160, 60))).Main.G > 100);

    [Theory]
    [InlineData("#FF0000")]
    [InlineData("#FFFF00")]
    [InlineData("#0000FF")]
    [InlineData("#FFFFFF")]
    [InlineData("#000000")]
    [InlineData("#808080")]
    public void Makes_a_background_that_text_is_readable_on(string hex) {
        double Brightness(bool dark) {
            var color = Artwork.ToPageColor(Motion.Parse(hex), dark);
            return (0.299 * color.R + 0.587 * color.G + 0.114 * color.B) / 255;
        }
        Assert.True(Brightness(true) < 0.5);
        Assert.True(Brightness(false) > 0.7);
    }
}

public sealed class FormatTests {
    [Theory]
    [InlineData(65, "1:05")]
    [InlineData(3723, "1:02:03")]
    public void Song_times(double seconds, string text) => Assert.Equal(text, Format.SongTime(seconds));

    [Theory]
    [InlineData(4, true, 5)]
    [InlineData(30, true, 35)]
    [InlineData(30, false, 29)]
    [InlineData(3, false, 3)]
    [InlineData(600, true, 600)]
    [InlineData(33, true, 35)]
    public void Buttons_step_further_as_the_value_grows(int value, bool up, int next) =>
        Assert.Equal(next, Format.NextStep(value, 3, 600, up, (30, 1), (120, 5), (601, 30)));
}

public sealed class OptionsTests {
    [Fact]
    public void Opens_the_window_without_a_command() => Assert.Equal("ui", Options.Parse(new string[0]).Command);

    [Fact]
    public void Reads_a_command_and_its_values() {
        var options = Options.Parse(new[] { "Run", "-SilentSeconds", "10", "-AllowSleep" });
        Assert.Equal("run", options.Command);
        Assert.Equal(10, options.SilentSeconds);
        Assert.True(options.AllowSleep);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("-SilentSeconds")]
    [InlineData("-SilentSeconds", "1")]
    [InlineData("-SilentSeconds", "abc")]
    public void Refuses_what_makes_no_sense(params string[] args) => Assert.Throws<FormatException>(() => Options.Parse(args));
}
