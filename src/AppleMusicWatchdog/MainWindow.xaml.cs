using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace AppleMusicWatchdog;

// The watchdog's window, styled after the Apple Music app: a sidebar, a "now playing"
// display along the top, and two pages, Now Playing and Settings. Closing it stops the
// watchdog, or, if you choose, hides it in the system tray while the watchdog keeps working.
partial class MainWindow : Window {
    static readonly int[] Presets = { 15, 30, 45, 60, 120, 240 };
    const int ShortHistory = 5;   // rows shown until "Show all"

    readonly Watchdog watchdog;
    readonly WatchSession session;
    readonly Settings settings;
    readonly Log log;
    readonly EventWaitHandle stopEvent, showEvent;
    readonly MiniPlayer mini;
    readonly TrayIcon tray;
    readonly Waveform wave;
    readonly Motion motion = new Motion();
    readonly DateTime openedAt = DateTime.Now;
    readonly DispatcherTimer ticker = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
    readonly DispatcherTimer fadeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
    readonly LinearGradientBrush pageFill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };

    Dictionary<string, string> colors;
    bool dark, iconDark, quitting, signInReady, wholeHistory;
    int ticks;
    DateTime routeAt;
    string artFor, historyFor;
    (Color Main, Color Other)? artColors;

    public MainWindow(Watchdog watchdog, WatchSession session, Settings settings, Log log, EventWaitHandle stopEvent, EventWaitHandle showEvent) {
        this.watchdog = watchdog;
        this.session = session;
        this.settings = settings;
        this.log = log;
        this.stopEvent = stopEvent;
        this.showEvent = showEvent;
        InitializeComponent();
        // Tall enough to show all of Now Playing, on screens that have the room.
        Height = Math.Max(MinHeight, Math.Min(820, SystemParameters.WorkArea.Height - 40));
        mini = new MiniPlayer(this, settings);
        tray = new TrayIcon(this, watchdog, session);

        SetPalette(instant: true);
        // Like Apple Music, the whole window is filled with the song's colours, sidebar and
        // title bar included.
        pageFill.GradientStops.Add(new GradientStop(Motion.Parse(colors["Background"]), 0));
        pageFill.GradientStops.Add(new GradientStop(Motion.Parse(colors["Background"]), 1));
        Shell.Background = pageFill;
        mini.MiniCard.Background = pageFill;
        pageFill.Changed += (s, e) => SetTitleBarColor();   // follows the top colour as it fades

        wave = new Waveform(new SolidColorBrush(Motion.Parse(colors["Meter"])), 42, new AppAudio.LevelReader(WindowsMusicApp.Processes).Read) { Height = Wave.Height };
        Wave.Children.Add(wave);
        SetIcon();
        ConnectControls();

        SourceInitialized += (s, e) => SetTitleBarColor();
        ContentRendered += (s, e) => OnFirstShown();
        Closing += OnClosing;
        PreviewKeyDown += OnShortcut;
        ticker.Tick += (s, e) => Try(Tick);
        fadeTimer.Tick += (s, e) => Try(session.StepFade);

        watchdog.Step();
        Refresh();
        ticker.Start();
        fadeTimer.Start();
        wave.Start();
    }

    public bool MiniMode { get; private set; }

    // An error in a button or a refresh (say the settings file is locked for a moment)
    // shouldn't stop the watchdog: log it and carry on.
    public void Try(Action action) {
        try { action(); }
        catch (Exception e) { log.Error(e); }
    }

    void Tick() {
        // 'watchdog stop' closes the window for good, even with the tray option on.
        if (stopEvent.WaitOne(0)) { Quit(); return; }
        if (showEvent.WaitOne(0)) ShowFromTray();
        // Following Windows between light and dark: a quick registry read every few seconds.
        if (++ticks % 6 == 0) {
            if (Theme.UseDark(settings) != dark) SetPalette();
            if (Theme.TaskbarIsDark != iconDark) {
                SetIcon();
                AppIcon.SaveShortcut(AppIcon.Create(iconDark));
            }
        }
        watchdog.Step();
        session.Step();
        // No need to redraw while the window is minimised or hidden in the tray.
        if ((IsVisible && WindowState != WindowState.Minimized) || mini.IsVisible) Refresh();
        else UpdateTray();
    }

    async void OnFirstShown() {
        Motion.Fade(Shell, 1, 350, 0);
        try { AppIcon.SaveShortcut(AppIcon.Create(iconDark)); }
        catch (Exception e) { log.Write("Couldn't create the Start menu shortcut: " + e.Message); }
        // Asking Windows takes a moment, so not on the window's own thread.
        try {
            StartAtSignIn.IsChecked = await Task.Run(() => {
                Autostart.FollowMove();
                return Autostart.IsOn;
            });
        }
        catch (Exception e) { log.Write("Couldn't check whether the watchdog starts at sign-in: " + e.Message); }
        signInReady = true;
    }

    // ---- Buttons, switches and shortcuts

    void ConnectControls() {
        void Click(Button button, Action action) => button.Click += (s, e) => Try(action);
        void Change(Button button, Action action) => Click(button, () => { action(); settings.Save(); Refresh(); });
        void Switch(CheckBox box, bool on, Action<bool> set) {
            box.IsChecked = on;
            RoutedEventHandler changed = (s, e) => Try(() => { set(box.IsChecked == true); settings.Save(); Refresh(); });
            box.Checked += changed;
            box.Unchecked += changed;
        }

        NavNow.Checked += (s, e) => ShowPage(PageNow, PageSettings);
        NavSettings.Checked += (s, e) => ShowPage(PageSettings, PageNow);
        SmoothScroll.Enable(PageNow);
        SmoothScroll.Enable(PageSettings);

        foreach (var button in new[] { PreviousButton, mini.MiniPrevious }) Click(button, () => Press(MediaButton.Previous));
        foreach (var button in new[] { PlayButton, mini.MiniPlay }) Click(button, () => Press(MediaButton.PlayPause));
        foreach (var button in new[] { NextButton, mini.MiniNext }) Click(button, () => Press(MediaButton.Next));
        foreach (var button in new[] { ToggleWatch, mini.MiniWatch }) Click(button, ToggleWatching);
        Click(MiniButton, ShowMini);
        Click(HistoryMore, () => { wholeHistory = !wholeHistory; RefreshHistory(); });
        Click(HistoryClear, () => {
            watchdog.History.Clear();
            log.Write("Cleared the fix history");
            RefreshHistory();
        });

        (int, int)[] silent = { (30, 1), (120, 5), (601, 30) }, cooldown = { (60, 5), (600, 30), (3601, 60) };
        Change(SilentDown, () => settings.SilentSeconds = Format.NextStep(settings.SilentSeconds, 3, 600, false, silent));
        Change(SilentUp, () => settings.SilentSeconds = Format.NextStep(settings.SilentSeconds, 3, 600, true, silent));
        Change(CooldownDown, () => settings.CooldownSeconds = Format.NextStep(settings.CooldownSeconds, 0, 3600, false, cooldown));
        Change(CooldownUp, () => settings.CooldownSeconds = Format.NextStep(settings.CooldownSeconds, 0, 3600, true, cooldown));
        Change(HoursDown, () => session.SetTimer(session.TimerMinutes - 60));
        Change(HoursUp, () => session.SetTimer(session.TimerMinutes + 60));
        Change(MinutesDown, () => session.SetTimer(session.TimerMinutes - 5));
        Change(MinutesUp, () => session.SetTimer(session.TimerMinutes + 5));
        foreach (int minutes in Presets) Change(Preset(minutes), () => session.SetTimer(minutes));
        Click(TimerExtend, () => { session.Extend(15); Refresh(); });
        foreach (string theme in new[] { "System", "Light", "Dark" }) Change(ThemeChip(theme), () => { settings.Theme = theme; SetPalette(); });

        Switch(KeepAwake, settings.KeepAwake, on => settings.KeepAwake = on);
        Switch(RestartAppleMusic, settings.RestartAppleMusic, on => settings.RestartAppleMusic = on);
        Switch(RespectPause, settings.RespectPause, on => settings.RespectPause = on);
        Switch(Notify, settings.Notify, on => settings.Notify = on);
        Switch(StopAfter, settings.StopAfterEnabled, on => { settings.StopAfterEnabled = on; session.ResetTimer(); });
        Switch(PauseWhenDone, settings.PauseWhenDone, on => { settings.PauseWhenDone = on; if (!on) session.StopFade(); });
        Switch(FadeOut, settings.FadeOut, on => { settings.FadeOut = on; if (!on) session.StopFade(); });
        Switch(CloseToTray, settings.CloseToTray, on => { settings.CloseToTray = on; UpdateTray(); });
        StartAtSignIn.Checked += (s, e) => SetStartAtSignIn(true);
        StartAtSignIn.Unchecked += (s, e) => SetStartAtSignIn(false);

        // Like Apple Music, the song display shows the times only under the mouse.
        Lcd.MouseEnter += (s, e) => { Motion.Fade(LcdElapsed, 1, 180); Motion.Fade(LcdRemaining, 1, 180); };
        Lcd.MouseLeave += (s, e) => { Motion.Fade(LcdElapsed, 0, 300); Motion.Fade(LcdRemaining, 0, 300); };
        Hero.SizeChanged += (s, e) => Hero.Clip = new RectangleGeometry(new Rect(0, 0, Hero.ActualWidth, Hero.ActualHeight), 24, 24);
    }

    Button Preset(int minutes) => (Button)FindName("Preset" + minutes);
    Button ThemeChip(string theme) => (Button)FindName("Theme" + theme);

    // Start at sign-in is a scheduled task, not a saved setting.
    void SetStartAtSignIn(bool on) {
        if (!signInReady) return;
        try {
            if (on) Autostart.TurnOn();
            else Autostart.TurnOff();
            log.Write(on ? "The watchdog will start when you sign in" : "The watchdog will no longer start when you sign in");
        }
        catch (Exception e) {
            log.Write("Couldn't change starting at sign-in: " + e.Message);
            Program.ShowError("Couldn't change whether the watchdog starts when you sign in: " + e.Message);
            signInReady = false;
            StartAtSignIn.IsChecked = !on;
            signInReady = true;
        }
    }

    public void Press(MediaButton button) {
        watchdog.Press(button);
        Refresh();
    }

    void ToggleWatching() {
        session.Toggle();
        Refresh();
    }

    // Keyboard shortcuts, listed at the bottom of Settings. There's nothing to type into, so
    // single keys are free; they take over Space from whichever button has the focus (Enter
    // still presses it).
    public void OnShortcut(object sender, KeyEventArgs e) {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        Action action = (Keyboard.Modifiers, key) switch {
            (ModifierKeys.None, Key.Space) => () => Press(MediaButton.PlayPause),
            (ModifierKeys.None or ModifierKeys.Control, Key.Left) => () => Press(MediaButton.Previous),
            (ModifierKeys.None or ModifierKeys.Control, Key.Right) => () => Press(MediaButton.Next),
            (ModifierKeys.None, Key.W) => ToggleWatching,
            (ModifierKeys.None, Key.M) => ToggleMini,
            (ModifierKeys.None, Key.Escape) when MiniMode => ShowFull,
            (ModifierKeys.Control, Key.D1 or Key.NumPad1) => () => GoTo(NavNow),
            (ModifierKeys.Control, Key.D2 or Key.NumPad2) => () => GoTo(NavSettings),
            _ => null,
        };
        if (action == null) return;
        e.Handled = true;
        if (!e.IsRepeat) Try(action);   // holding a key down doesn't repeat it: one press, one skip
    }

    void GoTo(RadioButton page) {
        if (MiniMode) ShowFull();
        page.IsChecked = true;
    }

    // It fades in and rises slightly into place.
    static void ShowPage(ScrollViewer page, ScrollViewer other) {
        other.Visibility = Visibility.Collapsed;
        page.Visibility = Visibility.Visible;
        var shift = new TranslateTransform(0, 16);
        page.RenderTransform = shift;
        Motion.Fade(page, 1, 260, 0);
        Motion.Start(shift, TranslateTransform.YProperty, 0, 340, 16);
    }

    // ---- Showing, hiding and closing

    public void ToggleMini() {
        if (MiniMode) ShowFull();
        else ShowMini();
    }

    void ShowMini() {
        MiniMode = true;
        Refresh();
        mini.Open();
        Hide();
        UpdateTray();
    }

    public void ShowFull() {
        if (MiniMode) mini.SavePosition();
        MiniMode = false;
        BringBack();
        mini.Hide();
        UpdateTray();
    }

    public void ShowFromTray() {
        if (MiniMode) mini.Open();
        else BringBack();
        UpdateTray();
        Refresh();
    }

    void BringBack() {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Refresh();
    }

    public void UpdateTray() => tray.Update(settings.CloseToTray || !(IsVisible || mini.IsVisible), watchdog.Active);

    public void Quit() {
        quitting = true;
        Close();
    }

    void OnClosing(object sender, CancelEventArgs e) {
        // With the tray option on, the close button hides the window instead.
        if (settings.CloseToTray && !quitting) {
            e.Cancel = true;
            Hide();
            UpdateTray();
            tray.Hint();
            return;
        }
        ticker.Stop();
        fadeTimer.Stop();
        wave.Stop();
        if (MiniMode) Try(mini.SavePosition);
        mini.CloseForGood();
        tray.Dispose();
    }

    // ---- Colours, icon and artwork

    void SetIcon() {
        iconDark = Theme.TaskbarIsDark;
        var data = AppIcon.Create(iconDark);
        Icon = mini.Icon = BitmapFrame.Create(new MemoryStream(data));
        tray.SetIcon(data);
    }

    // Uses the light or dark colours. Every colour is a shared brush in the window's
    // resources (c_Background and so on), and fades to its new value.
    void SetPalette(bool instant = false) {
        dark = Theme.UseDark(settings);
        var before = colors;
        colors = dark ? Theme.Dark : Theme.Light;
        foreach (var item in colors) {
            // A new brush each time: WPF locks a brush once its styles use it.
            var brush = new SolidColorBrush(Motion.Parse(instant ? item.Value : before[item.Key]));
            if (!instant) Motion.Start(brush, SolidColorBrush.ColorProperty, Motion.Parse(item.Value), 350);
            Resources["c_" + item.Key] = brush;
        }
        if (instant) return;
        wave.SetFill(new SolidColorBrush(Motion.Parse(colors["Meter"])));
        FillPage();
        SetTitleBarColor();
    }

    // From the artwork's main colour at the top to its second colour at the bottom, darker or
    // lighter to suit the theme. Songs without artwork get the plain background.
    void FillPage() {
        var plain = Motion.Parse(colors["Background"]);
        var top = artColors == null ? plain : Artwork.ToPageColor(artColors.Value.Main, dark);
        var bottom = artColors == null ? plain : Artwork.ToPageColor(artColors.Value.Other, dark);
        Motion.Start(pageFill.GradientStops[0], GradientStop.ColorProperty, top, 700);
        Motion.Start(pageFill.GradientStops[1], GradientStop.ColorProperty, bottom, 700);
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    // The colour at the top of the page, so the song's colours run right up to the top
    // (Windows 11; ignored elsewhere).
    void SetTitleBarColor() {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;   // not shown yet
        int useDark = dark ? 1 : 0;
        DwmSetWindowAttribute(handle, 20, ref useDark, 4);
        var color = pageFill.GradientStops[0].Color;
        int value = color.R | color.G << 8 | color.B << 16;
        DwmSetWindowAttribute(handle, 35, ref value, 4);
    }

    // The current song's artwork, or a music note when there is none.
    void RefreshArtwork() {
        // Includes whether there's artwork yet: Apple Music sometimes sends it a moment after
        // the title, and it should still show up when it does.
        var song = watchdog.Song;
        string key = $"{song.Title}|{song.Artist}|{song.Artwork != null}";
        if (key == artFor) return;
        artFor = key;
        BitmapSource image = null;
        artColors = null;
        if (song.Artwork != null) {
            try {
                image = Artwork.Read(song.Artwork);
                artColors = Artwork.FindColors(image);
            }
            catch (Exception) { }   // no artwork, then
        }
        foreach (var art in new[] { ArtSmall, ArtBig, mini.MiniArt }) {
            if (image == null) art.SetResourceReference(Border.BackgroundProperty, "c_ArtEmpty");
            else art.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        }
        foreach (var note in new[] { ArtSmallEmpty, ArtBigEmpty, mini.MiniArtEmpty }) note.Visibility = image == null ? Visibility.Visible : Visibility.Collapsed;
        HeroBlur.Background = mini.MiniBlur.Background = image == null ? null : new ImageBrush(Artwork.Blur(image)) { Stretch = Stretch.UniformToFill };
        FillPage();
        foreach (var element in new UIElement[] { ArtSmall, ArtBig, HeroTitle, HeroArtist, LcdTitle, LcdArtist, mini.MiniArt, mini.MiniTitle, mini.MiniArtist }) Motion.Fade(element, 1, 400, 0);
        Motion.Fade(HeroBlur, 0.75, 700, 0);
    }

    // ---- Keeping everything on screen up to date

    void Refresh() {
        var now = DateTime.Now;
        RefreshArtwork();
        RefreshSong(now);
        RefreshRoute(now);
        RefreshWatching(now);
        RefreshHistory();
        RefreshSettings(now);
    }

    void RefreshSong(DateTime now) {
        var song = watchdog.Song;
        bool playing = watchdog.Status == PlayerStatus.Playing, hasApp = watchdog.Status != PlayerStatus.NotRunning;
        string title = song.Title != "" ? song.Title : hasApp ? "Nothing playing" : "Apple Music isn't open";
        string artist = song.Title != "" ? song.Artist : "Play something in Apple Music";
        Motion.SetText(LcdTitle, title);
        Motion.SetText(LcdArtist, song.Artist);
        LcdArtist.Visibility = song.Artist != "" ? Visibility.Visible : Visibility.Collapsed;
        Motion.SetText(HeroTitle, title);
        Motion.SetText(HeroArtist, artist);
        Motion.SetText(mini.MiniTitle, title);
        Motion.SetText(mini.MiniArtist, artist);
        Motion.SetText(HeroState, hasApp ? watchdog.Status.ToString().ToUpperInvariant() : "NOT RUNNING", fade: true);

        // How far into the song: Apple Music's last report, moved on by the time since.
        var timeline = watchdog.Timeline;
        double position = 0, length = timeline.Duration;
        if (length > 0) {
            position = timeline.Position + (playing ? (now - timeline.PositionAt).TotalSeconds : 0);
            position = Math.Min(length, Math.Max(0, position));
        }
        motion.SetMeter(LcdProgress, length > 0 ? position / length : 0);
        motion.SetMeter(mini.MiniProgress, length > 0 ? position / length : 0);
        Motion.SetText(LcdElapsed, length > 0 ? Format.SongTime(position) : "");
        Motion.SetText(LcdRemaining, length > 0 ? "-" + Format.SongTime(length - position) : "");

        wave.Playing = playing;
        foreach (var button in new[] { PreviousButton, PlayButton, NextButton, mini.MiniPrevious, mini.MiniPlay, mini.MiniNext }) button.IsEnabled = hasApp;
        foreach (var button in new[] { PlayButton, mini.MiniPlay }) {
            button.Content = playing ? "\uF8AE" : "\uF5B0";
            AutomationProperties.SetName(button, playing ? "Pause" : "Play");
        }
    }

    // Which device Apple Music is playing through, checked every couple of seconds.
    void RefreshRoute(DateTime now) {
        if (now < routeAt) return;
        routeAt = now.AddSeconds(2);
        var outputs = AppAudio.GetOutputs(WindowsMusicApp.Processes);
        if (outputs.Length == 0) {
            Motion.SetText(RouteLabel, "Audio output");
            Motion.SetText(RouteName, "No output device found");
            Motion.SetText(RouteKind, "");
            RouteIcon.Text = "\uE767";
            return;
        }
        var first = outputs[0];
        Motion.SetText(RouteLabel, first.InUse ? "Playing through" : "Will play through (default output)", fade: true);
        Motion.SetText(RouteName, string.Join(" + ", outputs.Select(output => output.Name)), fade: true);
        Motion.SetText(RouteKind, first.Connection switch {
            "Built-in" => $"This PC's {first.Kind.ToLowerInvariant()}",
            "HDMI or DisplayPort" => "Display (HDMI or DisplayPort)",
            _ => $"{first.Connection} {first.Kind.ToLowerInvariant()}",
        });
        RouteIcon.Text = first.Kind switch { "Headphones" or "Headset" => "\uE7F6", "Display" => "\uE7F4", "Speakers" => "\uE7F5", _ => "\uE767" };
    }

    // What the watchdog is doing.
    void RefreshWatching(DateTime now) {
        var (state, text, color) = Describe(now);
        Motion.SetText(HeroWatch, text, fade: !(HeroWatch.Text.StartsWith("No sound for") && text.StartsWith("No sound for")));
        Motion.SetText(PillText, state, fade: true);
        Motion.SetText(mini.MiniWatchText, state);
        motion.SetBrush(PillDot, System.Windows.Shapes.Shape.FillProperty, colors[color]);
        motion.SetBrush(mini.MiniDot, System.Windows.Shapes.Shape.FillProperty, colors[color]);

        bool active = watchdog.Active;
        ToggleWatch.Content = active ? "Stop Watching" : "Start Watching";
        SetChip(ToggleWatch, !active);
        Motion.SetText(SidebarNote, settings.CloseToTray ? "Closing this window keeps the watchdog running in the tray." : "Closing this window stops the watchdog.");
        Motion.SetText(StatFixes, watchdog.Fixes.ToString(), fade: true);
        Motion.SetText(StatFixesNote, watchdog.Fixes > 0 ? $"Since {openedAt:HH:mm}" : "None yet");
        Motion.SetText(StatUptime, active ? Format.Countdown(now - session.ActiveSince) : "Off");
        Motion.SetText(StatTimer, session.Deadline is DateTime end ? Format.Countdown(end - now) : session.EndedAt != null ? "Done" : "Off");
    }

    (string State, string Text, string Color) Describe(DateTime now) {
        if (!watchdog.Active) return ("Not watching", session.EndedAt != null ? "The timer ran out." : "Press Start Watching when you're ready.", "Grey");
        int silentFor = watchdog.SilentSince is DateTime since ? (int)Math.Round((now - since).TotalSeconds) : -1;
        string state = watchdog.Phase switch {
            Phase.Offline => "Offline",
            Phase.Checking => "No sound",
            Phase.Watching => silentFor >= 0 ? "No sound" : "Watching",
            _ => "Fixing",
        };
        if (session.Fading) return (state, "Time's nearly up. Fading the music out...", "Green");
        switch (watchdog.Phase) {
            case Phase.Offline: return (state, "Apple Music can't be reached. The watchdog will fix the sound once the internet is back.", "Amber");
            case Phase.Checking: return (state, (silentFor >= 0 ? $"No sound for {silentFor} sec." : "No sound.") + " Checking the internet connection...", "Amber");
            case Phase.Watching: break;
            default:
                return (state, watchdog.FixKind switch {
                    FixKind.RestartSong => "Still no sound. Restarting the song...",
                    FixKind.NextSong => "Still no sound. Skipping to the next song...",
                    FixKind.RestartApp => "Still no sound. Restarting Apple Music...",
                    _ => (watchdog.FailedFixes > 0 ? "Still no sound." : "No sound came through.") + " Pausing and playing again...",
                }, "Accent");
        }
        if (silentFor >= 0) {
            return (state, $"No sound for {silentFor} sec. " + (now < watchdog.CooldownUntil
                ? $"Trying again in {(int)Math.Ceiling((watchdog.CooldownUntil - now).TotalSeconds)} sec."
                : $"Pausing and playing at {settings.SilentSeconds} sec."), "Amber");
        }
        return (state, watchdog.Status == PlayerStatus.Playing ? "Sound is coming through."
            : watchdog.PausedByYou && settings.RespectPause ? "You paused Apple Music, so it stays paused until you press play."
            : "Waiting for Apple Music to play.", "Green");
    }

    // Redraws the fix history when it changes, and once a minute for the times.
    void RefreshHistory() {
        string key = $"{watchdog.History.Version}|{wholeHistory}|{DateTime.Now:yyyyMMddHHmm}";
        if (key == historyFor) return;
        historyFor = key;
        var fixes = watchdog.History.Fixes;
        int worked = fixes.Count(fix => fix.Result == FixResult.Worked);
        Motion.SetText(HistorySummary, fixes.Count switch {
            0 => "None yet. Fixes will show up here.",
            1 => worked == 1 ? "1 fix, and the sound came back" : "1 fix",
            _ => $"{fixes.Count} fixes, {worked} brought the sound back",
        });
        HistoryList.Children.Clear();
        foreach (var fix in wholeHistory ? fixes : fixes.Take(ShortHistory)) HistoryList.Children.Add(new HistoryRow(fix, HistoryList.Children.Count == 0));
        HistoryList.Visibility = HistoryClear.Visibility = fixes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        HistoryMore.Visibility = fixes.Count > ShortHistory ? Visibility.Visible : Visibility.Collapsed;
        HistoryMore.Content = wholeHistory ? "Show less" : $"Show all {fixes.Count}";
    }

    void RefreshSettings(DateTime now) {
        Motion.SetText(SilentValue, Format.Seconds(settings.SilentSeconds));
        Motion.SetText(CooldownValue, Format.Seconds(settings.CooldownSeconds));
        SilentDown.IsEnabled = settings.SilentSeconds > 3;
        SilentUp.IsEnabled = settings.SilentSeconds < 600;
        CooldownDown.IsEnabled = settings.CooldownSeconds > 0;
        CooldownUp.IsEnabled = settings.CooldownSeconds < 3600;
        foreach (string theme in new[] { "System", "Light", "Dark" }) SetChip(ThemeChip(theme), settings.Theme == theme);

        Motion.SetText(HoursValue, $"{settings.StopAfterHours} hr");
        Motion.SetText(MinutesValue, $"{settings.StopAfterMinutes} min");
        HoursDown.IsEnabled = settings.StopAfterHours > 0;
        HoursUp.IsEnabled = settings.StopAfterHours < 23;
        bool on = settings.StopAfterEnabled;
        Enable(TimerOptions, on);
        Enable(PauseRow, on);
        Enable(FadeRow, on && settings.PauseWhenDone);
        foreach (int minutes in Presets) SetChip(Preset(minutes), minutes == session.TimerMinutes);

        if (session.Deadline is DateTime end) {
            Motion.SetText(TimerBig, Format.Countdown(end - now) + " left");
            string ending = !settings.PauseWhenDone ? "" : settings.FadeOut ? ", fading Apple Music out and pausing it" : " and pauses Apple Music";
            Motion.SetText(TimerSmall, $"Stops at {end:HH:mm}{ending}.");
        }
        else if (session.EndedAt is DateTime ended) {
            Motion.SetText(TimerBig, "Time's up");
            Motion.SetText(TimerSmall, $"The timer ran out at {ended:HH:mm}. Press Start Watching to go again.");
        }
        else if (on) {
            Motion.SetText(TimerBig, Format.Minutes(session.TimerMinutes));
            Motion.SetText(TimerSmall, "Starts when the watchdog starts watching.");
        }
        // Only while the timer is on (or has just run out); otherwise there's nothing to show.
        TimerCard.Visibility = on || session.Deadline != null || session.EndedAt != null ? Visibility.Visible : Visibility.Collapsed;
        TimerExtend.Visibility = session.Deadline != null ? Visibility.Visible : Visibility.Collapsed;
    }

    void Enable(UIElement row, bool on) {
        row.IsEnabled = on;
        motion.SetOpacity(row, on ? 1 : 0.5);
    }

    void SetChip(Button chip, bool picked) {
        motion.SetBrush(chip, BackgroundProperty, picked ? colors["Accent"] : colors["GlassRaised"]);
        motion.SetBrush(chip, ForegroundProperty, picked ? "#FFFFFF" : colors["Text"]);
    }
}
