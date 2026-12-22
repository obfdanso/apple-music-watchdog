using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Windows.Storage.Streams;

namespace AppleMusicWatchdog;

// The song's album art: loading it, blurring it, and finding the colours that fill the window.
static class Artwork {
    public static BitmapSource Read(IRandomAccessStreamReference reference) {
        var buffer = new MemoryStream();
        using (var stream = WindowsMusicApp.Wait(reference.OpenReadAsync()))
        using (var source = stream.AsStreamForRead()) source.CopyTo(buffer);
        buffer.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = buffer;
        image.EndInit();
        image.Freeze();
        return image;
    }

    // Drawn once per song as a small picture that gets stretched to fit. A live blur effect
    // looks the same but is redrawn on every frame while scrolling, which makes it stutter.
    public static BitmapSource Blur(BitmapSource image) {
        const double size = 200, zoom = 1.3;   // drawn larger, so the blur doesn't fade out at the edges
        var art = new Border {
            Width = size * zoom, Height = size * zoom,
            Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill },
            Effect = new BlurEffect { Radius = 12 },
        };
        Canvas.SetLeft(art, -size * (zoom - 1) / 2);
        Canvas.SetTop(art, -size * (zoom - 1) / 2);
        var frame = new Canvas { Children = { art } };
        frame.Measure(new Size(size, size));
        frame.Arrange(new Rect(0, 0, size, size));
        var bitmap = new RenderTargetBitmap((int)size, (int)size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        bitmap.Freeze();
        return bitmap;
    }

    // The most common colour, and the most common one that's clearly different (or the first
    // again if there isn't one). Bright, colourful pixels count for more, so a colourful
    // cover isn't summed up by its grey background, but a black-and-white cover still gives
    // greys. Near-black or near-white only leads if there's no real colour in a good share
    // of the cover, so a cover that's mostly shadow still gets its colour.
    public static (Color Main, Color Other) FindColors(BitmapSource image) {
        var small = new TransformedBitmap(image, new ScaleTransform(32.0 / image.PixelWidth, 32.0 / image.PixelHeight));
        var pixels = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
        var bytes = new byte[pixels.PixelWidth * pixels.PixelHeight * 4];
        pixels.CopyPixels(bytes, pixels.PixelWidth * 4, 0);
        // Group similar colours: 8 levels each of red, green and blue.
        double[] weight = new double[512], red = new double[512], green = new double[512], blue = new double[512];
        for (int i = 0; i < bytes.Length; i += 4) {
            int b = bytes[i], g = bytes[i + 1], r = bytes[i + 2];
            double w = 1 + 3 * (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b))) / 255.0;
            int group = r >> 5 << 6 | g >> 5 << 3 | b >> 5;
            weight[group] += w;
            red[group] += r * w;
            green[group] += g * w;
            blue[group] += b * w;
        }
        Color Average(int n) => Color.FromRgb((byte)(red[n] / weight[n]), (byte)(green[n] / weight[n]), (byte)(blue[n] / weight[n]));
        // The heaviest group that passes the test, or -1.
        int Heaviest(double atLeast, Func<Color, bool> test) {
            int best = -1;
            for (int i = 0; i < 512; i++) {
                if (weight[i] > 0 && weight[i] >= atLeast && (best < 0 || weight[i] > weight[best]) && test(Average(i))) best = i;
            }
            return best;
        }
        bool Extreme(Color c) => Math.Max(c.R, Math.Max(c.G, c.B)) < 48 || Math.Min(c.R, Math.Min(c.G, c.B)) > 225;

        int first = Heaviest(0, _ => true);
        if (Extreme(Average(first))) {
            int colorful = Heaviest(weight[first] * 0.15, c => !Extreme(c));
            if (colorful >= 0) first = colorful;
        }
        var main = Average(first);
        int second = Heaviest(weight[first] * 0.05, c => Math.Sqrt(Math.Pow(c.R - main.R, 2) + Math.Pow(c.G - main.G, 2) + Math.Pow(c.B - main.B, 2)) > 64);
        return (main, second >= 0 ? Average(second) : main);
    }

    // An artwork colour turned into a background that text stays readable on: dark and not
    // too vivid for the dark theme, pale for the light one. Keeps the colour's hue.
    public static Color ToPageColor(Color color, bool dark) {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double lightness = (max + min) / 2, chroma = max - min, hue = 0, saturation = 0;
        if (chroma >= 0.06) {   // near-grey stays grey, not faintly tinted
            saturation = Math.Min(1, chroma / (1 - Math.Abs(2 * lightness - 1)));
            hue = max == r ? (g - b) / chroma % 6 : max == g ? (b - r) / chroma + 2 : (r - g) / chroma + 4;
            if (hue < 0) hue += 6;
        }
        lightness = dark ? Math.Min(0.32, Math.Max(0.14, 0.06 + 0.8 * lightness)) : 0.80 + 0.12 * lightness;
        saturation = Math.Min(dark ? 0.6 : 0.5, saturation);
        // Back to red, green and blue.
        double c = (1 - Math.Abs(2 * lightness - 1)) * saturation;
        double x = c * (1 - Math.Abs(hue % 2 - 1));
        double m = lightness - c / 2;
        var (red, green, blue) = (int)hue switch {
            0 => (c, x, 0.0), 1 => (x, c, 0.0), 2 => (0.0, c, x), 3 => (0.0, x, c), 4 => (x, 0.0, c), _ => (c, 0.0, x),
        };
        return Color.FromRgb((byte)(255 * (red + m)), (byte)(255 * (green + m)), (byte)(255 * (blue + m)));
    }
}
