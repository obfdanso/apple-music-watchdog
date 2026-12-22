using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace AppleMusicWatchdog;

// The tray icon, shown while "Keep running in the tray when closed" is on, and its menu.
sealed class TrayIcon : IDisposable {
    readonly NotifyIcon icon = new NotifyIcon();
    bool hinted;

    public TrayIcon(MainWindow window, Watchdog watchdog, WatchSession session) {
        var menu = new ContextMenuStrip();
        ToolStripItem Add(string text, Action action) {
            var item = menu.Items.Add(text);
            item.Click += (s, e) => window.Try(action);
            return item;
        }
        var open = Add("Open Apple Music Watchdog", window.ShowFromTray);
        open.Font = new Font(open.Font, FontStyle.Bold);
        var mini = Add("Mini Player", window.ToggleMini);
        menu.Items.Add(new ToolStripSeparator());
        var song = menu.Items.Add("");
        song.Enabled = false;
        var play = Add("Play", () => window.Press(MediaButton.PlayPause));
        var next = Add("Next", () => window.Press(MediaButton.Next));
        var previous = Add("Previous", () => window.Press(MediaButton.Previous));
        menu.Items.Add(new ToolStripSeparator());
        var toggle = Add("Start Watching", () => { session.Toggle(); window.UpdateTray(); });
        menu.Items.Add(new ToolStripSeparator());
        Add("Quit", window.Quit);
        menu.Opening += (s, e) => {
            bool hasApp = watchdog.Status != PlayerStatus.NotRunning;
            string title = watchdog.Song.Title != "" ? watchdog.Song.Title : hasApp ? "Nothing playing" : "Apple Music isn't open";
            if (title.Length > 48) title = title.Substring(0, 47) + "...";
            song.Text = title.Replace("&", "&&");   // a single & would underline the next letter
            toggle.Text = watchdog.Active ? "Stop Watching" : "Start Watching";
            mini.Text = window.MiniMode ? "Full Window" : "Mini Player";
            play.Text = watchdog.Status == PlayerStatus.Playing ? "Pause" : "Play";
            play.Enabled = next.Enabled = previous.Enabled = hasApp;
        };
        icon.ContextMenuStrip = menu;
        icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) window.Try(window.ShowFromTray); };
    }

    public void SetIcon(byte[] data) {
        var old = icon.Icon;
        icon.Icon = new Icon(new MemoryStream(data), SystemInformation.SmallIconSize);
        old?.Dispose();
    }

    public void Update(bool visible, bool watching) {
        icon.Visible = visible;
        icon.Text = watching ? "Apple Music Watchdog: watching" : "Apple Music Watchdog: not watching";
    }

    // Said once, the first time the window hides.
    public void Hint() {
        if (hinted) return;
        hinted = true;
        icon.ShowBalloonTip(4000, "Apple Music Watchdog", "Still running here. Click the icon to open it, or right-click to quit.", ToolTipIcon.None);
    }

    public void Dispose() {
        icon.Visible = false;
        icon.ContextMenuStrip.Dispose();
        icon.Dispose();
    }
}
