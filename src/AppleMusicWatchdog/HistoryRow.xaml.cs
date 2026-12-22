using System;
using System.Windows;
using System.Windows.Controls;

namespace AppleMusicWatchdog;

// One fix in the Fix history.
partial class HistoryRow : Grid {
    public HistoryRow(Fix fix, bool first) {
        InitializeComponent();
        Line.Visibility = first ? Visibility.Collapsed : Visibility.Visible;
        (Icon.Text, What.Text) = fix.Kind switch {
            FixKind.PausePlay => ("\uE769", "Paused and played"),
            FixKind.RestartSong => ("\uE72C", "Restarted the song"),
            FixKind.NextSong => ("\uE893", "Skipped to the next song"),
            FixKind.RestartApp => ("\uE895", "Restarted Apple Music"),
            FixKind.Play => ("\uE768", "Pressed play"),
            _ => ("\uE90F", "Fixed"),
        };
        SongName.Text = (fix.Title == "" ? "Unknown song" : $"\u201C{fix.Title}\u201D") + (fix.Artist == "" ? "" : $" \u00B7 {fix.Artist}");
        When.Text = fix.At.Date == DateTime.Today ? $"{fix.At:HH:mm} \u00B7 {Format.Ago(DateTime.Now - fix.At)}" : $"{fix.At:ddd d MMM, HH:mm}";
        string color;
        (Result.Text, color) = fix.Result switch {
            FixResult.Worked => ("Sound came back", "c_Green"),
            FixResult.Paused => ("Paused during the fix", "c_Secondary"),
            _ => ("Still silent", "c_Amber"),
        };
        Result.SetResourceReference(TextBlock.ForegroundProperty, color);
    }
}
