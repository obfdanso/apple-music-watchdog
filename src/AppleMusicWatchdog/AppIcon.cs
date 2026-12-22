using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AppleMusicWatchdog;

// The app icon, a white rounded tile with the watchdog symbol in black, or the other way
// round for a dark taskbar; and the Start menu shortcut that carries it.
static class AppIcon {
    static string IconPath => Path.Combine(Program.DataFolder, "watchdog.ico");
    public static string ShortcutPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Apple Music Watchdog.lnk");

    // As .ico file data, at every size Windows asks for.
    public static byte[] Create(bool dark) {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };
        var images = sizes.Select(size => Draw(size, dark)).ToArray();
        var stream = new MemoryStream();
        var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);              // reserved
        writer.Write((ushort)1);              // type: icon
        writer.Write((ushort)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++) {
            writer.Write((byte)sizes[i]);     // 256 becomes 0, which means 256
            writer.Write((byte)sizes[i]);
            writer.Write((ushort)0);          // no palette, reserved
            writer.Write((ushort)1);          // colour planes
            writer.Write((ushort)32);         // bits per pixel
            writer.Write((uint)images[i].Length);
            writer.Write((uint)offset);
            offset += images[i].Length;
        }
        foreach (var image in images) writer.Write(image);
        return stream.ToArray();
    }

    static byte[] Draw(int size, bool dark) {
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen()) {
            var edge = new Pen(new SolidColorBrush(dark ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(40, 0, 0, 0)), 1);
            drawing.DrawRoundedRectangle(dark ? Brushes.Black : Brushes.White, edge, new Rect(0.5, 0.5, size - 1, size - 1), size * 0.22, size * 0.22);
            var glyph = new FormattedText("\uE9D9", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe Fluent Icons, Segoe MDL2 Assets"), size * 0.56, dark ? Brushes.White : Brushes.Black, 1);
            drawing.DrawText(glyph, new Point((size - glyph.Width) / 2, (size - glyph.Height) / 2));
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
        var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    // The shortcut shares the window's taskbar identity, so pinning the window pins the
    // shortcut. Windows also needs it to show notifications.
    public static void SaveShortcut(byte[] icon) {
        Directory.CreateDirectory(Program.DataFolder);
        if (!File.Exists(IconPath) || !File.ReadAllBytes(IconPath).SequenceEqual(icon)) File.WriteAllBytes(IconPath, icon);
        string exe = Assembly.GetExecutingAssembly().Location;
        WindowsShell.SaveShortcut(ShortcutPath, exe, "", Path.GetDirectoryName(exe), IconPath, "Keeps Apple Music playing when it goes silent", Program.AppId);
    }
}
