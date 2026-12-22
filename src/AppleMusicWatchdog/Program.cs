using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;

namespace AppleMusicWatchdog;

static class Program {
    // The watchdog's identity in Windows: the taskbar, notifications and the shortcut share it.
    public const string AppId = "obfdanso.AppleMusicWatchdog";
    // Shared with the PowerShell version, so either one can take over from the other.
    const string RunningName = @"Local\AppleMusicWatchdog", WindowName = @"Local\AppleMusicWatchdogWindow";
    const string StopName = @"Local\AppleMusicWatchdogStop", ShowName = @"Local\AppleMusicWatchdogShow";

    public static readonly string DataFolder = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppleMusicWatchdog");

    [STAThread]
    static int Main(string[] args) {
        Options options;
        try { options = Options.Parse(args); }
        catch (FormatException e) {
            ShowConsole();
            Console.Error.WriteLine(e.Message);
            return 2;
        }
        try {
            switch (options.Command) {
                case "ui": return RunWatchdog(options, window: true);
                case "run": return RunWatchdog(options, window: false);
            }
            ShowConsole();
            switch (options.Command) {
                case "start": Start(); break;
                case "stop": Stop(options); break;
                case "restart": Stop(options); Start(); break;
                case "status": ShowStatus(options); break;
                case "check": Check(); break;
                case "install":
                    Autostart.TurnOn();
                    Console.WriteLine("The watchdog will now start automatically when you sign in.");
                    Start();
                    break;
                case "uninstall": Uninstall(); break;
                case "log":
                    if (File.Exists(options.LogPath)) Process.Start("notepad.exe", $"\"{options.LogPath}\"")?.Dispose();
                    else Console.WriteLine("No log yet.");
                    break;
            }
            return 0;
        }
        catch (Exception e) {
            string message = e.GetBaseException().Message;
            if (options.Command == "ui") ShowError("The watchdog stopped because of an error: " + message);
            else Console.Error.WriteLine(message);
            return 1;
        }
    }

    public static void ShowError(string message) => MessageBox.Show(message, "Apple Music Watchdog", MessageBoxButton.OK, MessageBoxImage.Error);

    static int RunWatchdog(Options options, bool window) {
        Mutex windowMutex = null;
        if (window) {
            // Only one window at a time. Opening it again brings the open one to the front,
            // even when it's hidden in the tray.
            windowMutex = new Mutex(true, WindowName, out bool onlyWindow);
            if (!onlyWindow) {
                WindowsShell.AllowOthersToTakeFocus();
                Signal(ShowName);
                return 0;
            }
        }
        // 'watchdog stop', or the window when it opens, sets this so a running watchdog can
        // close cleanly.
        using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, StopName);
        using var running = new Mutex(true, RunningName, out bool onlyOne);
        if (!onlyOne) {
            if (!window) return 0;
            // The window takes over from a watchdog running in the background.
            stop.Set();
            bool acquired;
            try { acquired = running.WaitOne(15000); } catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) {
                ShowError("The watchdog is already running in the background and didn't stop. Run 'watchdog stop', then open the window again.");
                return 1;
            }
        }
        stop.Reset();

        var settings = Settings.Load(Path.Combine(DataFolder, "settings.json"));
        settings.UseForThisRun(options.SilentSeconds, options.CooldownSeconds, options.AllowSleep);
        var log = new Log(options.LogPath);
        IMusicApp app = null;
        Watchdog watchdog = null;
        WatchSession session = null;
        try {
            app = new WindowsMusicApp();
            watchdog = new Watchdog(app, new Connection(options.CheckHost), settings, log, new FixHistory(Path.Combine(DataFolder, "fixes.json"), log),
                (title, text) => { if (settings.Notify) Notifications.Show(title, text); }) { Threshold = options.Threshold, Active = !window };
            session = new WatchSession(watchdog, app, settings, log);
            log.Write(FormattableString.Invariant($"{(window ? "Window opened" : "Watchdog started in the background")} (silence {settings.SilentSeconds}s, cooldown {settings.CooldownSeconds}s, threshold {options.Threshold})"));
            if (window) ShowWindow(watchdog, session, settings, log, stop);
            else do watchdog.Step(); while (!stop.WaitOne(500));
            return 0;
        }
        catch (Exception e) {
            log.Error(e);
            throw;
        }
        finally {
            watchdog?.Finish();
            session?.StopFade();
            log.Write("Watchdog stopped");
            running.ReleaseMutex();
            windowMutex?.ReleaseMutex();
        }
    }

    static void ShowWindow(Watchdog watchdog, WatchSession session, Settings settings, Log log, EventWaitHandle stop) {
        WindowsShell.SetAppId(AppId);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.DispatcherUnhandledException += (s, e) => {
            log.Error(e.Exception);
            e.Handled = true;
        };
        var window = new MainWindow(watchdog, session, settings, log, stop, show);
        window.Closed += (s, e) => application.Shutdown();
        window.Show();
        window.UpdateTray();
        application.Run();
    }

    // ---- The commands

    static bool Signal(string name) {
        if (!EventWaitHandle.TryOpenExisting(name, out var signal)) return false;
        using (signal) signal.Set();
        return true;
    }

    static bool IsRunning {
        get {
            if (!Mutex.TryOpenExisting(RunningName, out var mutex)) return false;
            mutex.Dispose();
            return true;
        }
    }

    static bool WaitUntil(Func<bool> done, int seconds) {
        var time = Stopwatch.StartNew();
        while (!done()) {
            if (time.Elapsed.TotalSeconds > seconds) return false;
            Thread.Sleep(100);
        }
        return true;
    }

    // This program's other processes.
    static IEnumerable<Process> Others() {
        using var me = Process.GetCurrentProcess();
        int id = me.Id;
        return Process.GetProcessesByName(me.ProcessName).Where(process => process.Id != id).ToArray();
    }

    static void Start() {
        if (IsRunning) {
            Console.WriteLine("The watchdog is already running.");
            return;
        }
        Process.Start(Assembly.GetExecutingAssembly().Location, "run")?.Dispose();
        Console.WriteLine(WaitUntil(() => IsRunning, 10)
            ? "Watchdog started. It runs in the background until you stop it or restart the PC."
            : "The watchdog didn't start. Try 'watchdog check' to see what's wrong.");
    }

    static void Stop(Options options) {
        if (!IsRunning) {
            Console.WriteLine("The watchdog is not running.");
            return;
        }
        // Ask it to stop so it can switch sleep back on and log that it stopped.
        Signal(StopName);
        if (!WaitUntil(() => !IsRunning, 10)) {
            foreach (var process in Others()) using (process) process.Kill();
            if (!WaitUntil(() => !IsRunning, 5)) throw new InvalidOperationException("The watchdog didn't stop. End it in Task Manager.");
            new Log(options.LogPath).Write("Watchdog stopped (forced)");
        }
        Console.WriteLine("Watchdog stopped.");
    }

    static void ShowStatus(Options options) {
        bool window = Mutex.TryOpenExisting(WindowName, out var mutex);
        mutex?.Dispose();
        Console.WriteLine(!IsRunning ? "Running: no" : window ? "Running: yes, in the window" : "Running: yes, in the background");
        Console.WriteLine("Starts at sign-in: " + (Autostart.IsOn ? "yes" : "no"));
        Console.WriteLine("Log: " + options.LogPath);
        if (!File.Exists(options.LogPath)) return;
        Console.WriteLine();
        Console.WriteLine("Last log entries:");
        using var file = new StreamReader(new FileStream(options.LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), Encoding.UTF8);
        var lines = file.ReadToEnd().Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string line in lines.Skip(lines.Length - 10)) Console.WriteLine("  " + line);
    }

    static void Check() {
        var app = new WindowsMusicApp();
        for (int i = 0; i < 5; i++) {
            float level = app.Level;
            Console.WriteLine($"{DateTime.Now:HH:mm:ss}  status={app.FindSession()?.Status.ToString() ?? "Apple Music not found"}  level={(level < 0 ? "no audio stream" : level.ToString("N4"))}");
            Thread.Sleep(1000);
        }
        Console.WriteLine("While music is audible, \"level\" should be above zero. If it stays at zero, please open an issue.");
    }

    static void Uninstall() {
        Console.WriteLine(Autostart.IsOn ? "The watchdog will no longer start when you sign in." : "Autostart was not set up.");
        Autostart.TurnOff();
        if (File.Exists(AppIcon.ShortcutPath)) {
            File.Delete(AppIcon.ShortcutPath);
            Console.WriteLine("Removed the Apple Music Watchdog shortcut from the Start menu.");
        }
        if (IsRunning) Console.WriteLine("It is still running for now. Use 'watchdog stop' to stop it.");
    }

    [DllImport("kernel32.dll")]
    static extern bool AttachConsole(int process);
    [DllImport("kernel32.dll")]
    static extern IntPtr GetStdHandle(int handle);

    // A windowed program has no console of its own: write to the one it was started from,
    // unless the output already goes somewhere (a file, say).
    static void ShowConsole() {
        if (GetStdHandle(-11) == IntPtr.Zero) AttachConsole(-1);
    }
}

sealed class Options {
    static readonly string[] Commands = { "ui", "run", "start", "stop", "restart", "status", "check", "install", "uninstall", "log" };

    public string Command = "ui";
    public int? SilentSeconds, CooldownSeconds;
    public double Threshold = 0.0005;
    public bool AllowSleep;
    public string LogPath = Path.Combine(Program.DataFolder, "watchdog.log");
    public string CheckHost = "amp-api.music.apple.com";

    public static Options Parse(string[] args) {
        var options = new Options();
        for (int i = 0; i < args.Length; i++) {
            string name = args[i].ToLowerInvariant();
            string Value() => ++i < args.Length ? args[i] : throw new FormatException($"{name} needs a value.");
            double Number(double minimum, double maximum) {
                string text = Value();
                if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && number >= minimum && number <= maximum) return number;
                throw new FormatException($"{name} needs a number from {minimum} to {maximum}, not '{text}'.");
            }
            switch (name) {
                case "-silentseconds": options.SilentSeconds = (int)Number(3, 600); break;
                case "-cooldownseconds": options.CooldownSeconds = (int)Number(0, 3600); break;
                case "-threshold": options.Threshold = Number(0, 1); break;
                case "-allowsleep": options.AllowSleep = true; break;
                case "-logpath": options.LogPath = Path.GetFullPath(Value()); break;
                case "-checkhost": options.CheckHost = Value(); break;
                default:
                    if (i > 0 || !Commands.Contains(name)) throw new FormatException($"There's no '{args[i]}'. Use one of: {string.Join(", ", Commands.Where(command => command != "run"))}.");
                    options.Command = name;
                    break;
            }
        }
        return options;
    }
}
