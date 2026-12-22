using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace AppleMusicWatchdog;

// The small window that stays on top. It takes the main window's place, and shares its
// colours, styles and shortcuts; the main window keeps it up to date.
partial class MiniPlayer : Window {
    readonly Settings settings;
    bool placed, closing;

    public MiniPlayer(MainWindow main, Settings settings) {
        this.settings = settings;
        InitializeComponent();
        Resources = main.Resources;
        MiniExpand.Click += (s, e) => main.ShowFull();
        // Drag it anywhere; double-click for the full window.
        MiniCard.MouseLeftButtonDown += (s, e) => {
            if (e.ClickCount == 2) main.ShowFull();
            else if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };
        MiniCard.MouseEnter += (s, e) => Motion.Fade(MiniExpand, 1, 150);
        MiniCard.MouseLeave += (s, e) => Motion.Fade(MiniExpand, 0, 250);
        PreviewKeyDown += main.OnShortcut;
        // Closing it (Alt+F4) goes back to the full window, unless the watchdog is closing.
        Closing += (object s, CancelEventArgs e) => {
            if (closing) return;
            e.Cancel = true;
            main.ShowFull();
        };
    }

    public void Open() {
        if (!placed) Place();
        Show();
        Activate();
        Motion.Fade(MiniRoot, 1, 220, 0);
    }

    // Where it was last, if that's still on a screen (one may have been unplugged).
    void Place() {
        var screens = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (settings.MiniLeft is double left && settings.MiniTop is double top && screens.Contains(new Rect(left, top, Width, Height))) {
            Left = left;
            Top = top;
        }
        else {
            // Bottom right, above the taskbar.
            Left = SystemParameters.WorkArea.Right - Width - 8;
            Top = SystemParameters.WorkArea.Bottom - Height - 8;
        }
        placed = true;
    }

    public void SavePosition() {
        if (!placed) return;
        settings.MiniLeft = System.Math.Round(Left);
        settings.MiniTop = System.Math.Round(Top);
        settings.Save();
    }

    public void CloseForGood() {
        closing = true;
        Close();
    }
}
