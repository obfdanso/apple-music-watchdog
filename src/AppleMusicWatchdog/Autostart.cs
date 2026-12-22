using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security;
using System.Text;

namespace AppleMusicWatchdog;

// Starting the watchdog when you sign in to Windows: a scheduled task that runs it in the
// background. 'watchdog install' and the window's switch both work on the same task.
static class Autostart {
    const string TaskName = "AppleMusicWatchdog";
    static string Exe => Assembly.GetExecutingAssembly().Location;

    public static bool IsOn => Run($"/Query /TN {TaskName}", out _);

    public static void TurnOn() {
        string user = SecurityElement.Escape($"{Environment.UserDomainName}\\{Environment.UserName}");
        // No time limit (the default stops tasks after 3 days) and keep going on battery.
        string xml = $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo><Description>Pauses and resumes Apple Music when it goes silent.</Description></RegistrationInfo>
  <Triggers><LogonTrigger><UserId>{user}</UserId></LogonTrigger></Triggers>
  <Principals><Principal id=""Author""><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
  </Settings>
  <Actions Context=""Author""><Exec><Command>{SecurityElement.Escape(Exe)}</Command><Arguments>run</Arguments></Exec></Actions>
</Task>";
        string file = Path.GetTempFileName();
        try {
            File.WriteAllText(file, xml, Encoding.Unicode);
            if (!Run($"/Create /TN {TaskName} /XML \"{file}\" /F", out string output)) throw new InvalidOperationException(output.Trim());
        }
        finally { File.Delete(file); }
    }

    public static void TurnOff() {
        if (IsOn && !Run($"/Delete /TN {TaskName} /F", out string output)) throw new InvalidOperationException(output.Trim());
    }

    // If the app has moved to another folder (or was the PowerShell version), the task would
    // still start the old one.
    public static void FollowMove() {
        if (Run($"/Query /TN {TaskName} /XML", out string xml) && xml.IndexOf(SecurityElement.Escape(Exe), StringComparison.OrdinalIgnoreCase) < 0) TurnOn();
    }

    static bool Run(string arguments, out string output) {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), arguments) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        using var process = Process.Start(start);
        var error = process.StandardError.ReadToEndAsync();
        output = process.StandardOutput.ReadToEnd() + error.Result;
        process.WaitForExit();
        return process.ExitCode == 0;
    }
}
