; The installer (Inno Setup 6). It installs for the current user only, so it needs no
; administrator rights. Build the app first, then: iscc /DVersion=2.1.0 installer\setup.iss
#ifndef Version
  #error Give the version: /DVersion=2.1.0
#endif

[Setup]
AppId=obfdanso.AppleMusicWatchdog
AppName=Apple Music Watchdog
AppVersion={#Version}
AppVerName=Apple Music Watchdog
AppPublisher=obfdanso
AppPublisherURL=https://github.com/obfdanso/apple-music-watchdog
VersionInfoVersion={#Version}
DefaultDirName={autopf}\Apple Music Watchdog
PrivilegesRequired=lowest
; The first Windows 10 that comes with .NET Framework 4.8.
MinVersion=10.0.18362
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
SetupIconFile=..\src\AppleMusicWatchdog\app.ico
UninstallDisplayIcon={app}\AppleMusicWatchdog.exe
WizardStyle=modern
SolidCompression=yes
; The watchdog is asked to stop below, so it can finish what it's doing first.
CloseApplications=no
OutputDir=..\artifacts
OutputBaseFilename=AppleMusicWatchdogSetup

[Files]
Source: "..\src\AppleMusicWatchdog\bin\Release\net48\*"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
; The same shortcut the app keeps up to date itself.
Name: "{autoprograms}\Apple Music Watchdog"; Filename: "{app}\AppleMusicWatchdog.exe"; AppUserModelID: "obfdanso.AppleMusicWatchdog"

[Run]
Filename: "{app}\AppleMusicWatchdog.exe"; Description: "Open Apple Music Watchdog"; Flags: postinstall nowait skipifsilent
; A silent update (winget) puts back whatever was running.
Filename: "{app}\AppleMusicWatchdog.exe"; Flags: nowait; Check: WizardSilent and WasInWindow
Filename: "{app}\AppleMusicWatchdog.exe"; Parameters: "run"; Flags: nowait; Check: WizardSilent and WasInBackground

[UninstallRun]
Filename: "{app}\AppleMusicWatchdog.exe"; Parameters: "stop"; Flags: runhidden; RunOnceId: "Stop"
Filename: "{app}\AppleMusicWatchdog.exe"; Parameters: "uninstall"; Flags: runhidden; RunOnceId: "StopAtSignIn"

[Code]
var
  InWindow, InBackground: Boolean;

function WasInWindow: Boolean;
begin
  Result := InWindow;
end;

function WasInBackground: Boolean;
begin
  Result := InBackground;
end;

// Stops a running watchdog, whichever version or folder it came from, before replacing it.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Result := '';
  InWindow := CheckForMutexes('Local\AppleMusicWatchdogWindow');
  InBackground := not InWindow and CheckForMutexes('Local\AppleMusicWatchdog');
  if InWindow or InBackground then begin
    ExtractTemporaryFile('AppleMusicWatchdog.exe');
    if not Exec(ExpandConstant('{tmp}\AppleMusicWatchdog.exe'), 'stop', '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
      Result := 'The watchdog is running and did not stop. Close it, then try again.';
  end;
end;
