# Runs the watchdog against a pretend Apple Music and a pretend clock, so nothing
# real is paused or closed. Needs Pester 5 and Windows PowerShell 5.1:
#   powershell -Command "Invoke-Pester tests"

BeforeAll {
    $script:Core = if ($env:WATCHDOG_SRC) { Join-Path $env:WATCHDOG_SRC 'AppleMusicWatchdog.ps1' } else { Join-Path $PSScriptRoot '..\src\AppleMusicWatchdog.ps1' }
    $script:RealAppData = $env:LOCALAPPDATA
}

AfterAll { $env:LOCALAPPDATA = $script:RealAppData }

Describe 'Watchdog' {
    BeforeEach {
        # Its own empty settings folder for each test.
        $env:LOCALAPPDATA = Join-Path $TestDrive ([guid]::NewGuid())
        $data = Join-Path $env:LOCALAPPDATA 'AppleMusicWatchdog'
        New-Item -ItemType Directory -Path $data | Out-Null
        . $Core
        $Settings.Notify = $false
        $Settings.KeepAwake = $false
        $State.Active = $true

        $script:Clock = [datetime]'2026-01-01 12:00:00'
        $script:Status = 'Playing'   # what the player says it's doing
        $script:Level = 0.3          # how loud it is
        $script:Online = $true
        $script:Calls = @()          # the buttons the watchdog pressed
        $script:PlayerError = ''     # set to make pausing fail after it went through

        function Get-Date($Format) { if ($Format) { $script:Clock.ToString($Format) } else { $script:Clock } }
        function Get-AppleMusicLevel { $script:Level }
        function Get-MediaManager { }
        function Start-ConnectionCheck { $State.Probe = [IO.MemoryStream]::new() }
        function Get-ConnectionResult { Stop-ConnectionCheck; $script:Online }
        # Restarting Apple Music must never reach the real one.
        function Get-Process { }
        function Stop-Process { }
        function Start-Process { $script:Calls += 'open' }

        $player = [pscustomobject]@{ SourceAppUserModelId = 'AppleMusic' }
        $player | Add-Member ScriptMethod GetPlaybackInfo {
            [pscustomobject]@{ PlaybackStatus = $script:Status; Controls = [pscustomobject]@{ IsPreviousEnabled = $true; IsNextEnabled = $true } }
        }
        $player | Add-Member ScriptMethod GetTimelineProperties {
            [pscustomobject]@{ Position = [timespan]'0:0:30'; StartTime = [timespan]'0:0:0'; EndTime = [timespan]'0:3:0'; LastUpdatedTime = [DateTimeOffset]$script:Clock }
        }
        $player | Add-Member ScriptMethod TryGetMediaPropertiesAsync { }
        $player | Add-Member ScriptMethod TryPauseAsync {
            $script:Calls += 'pause'; $script:Status = 'Paused'
            if ($script:PlayerError) { throw $script:PlayerError }
        }
        $player | Add-Member ScriptMethod TryPlayAsync { $script:Calls += 'play'; $script:Status = 'Playing' }
        $player | Add-Member ScriptMethod TrySkipPreviousAsync { $script:Calls += 'previous' }
        $player | Add-Member ScriptMethod TrySkipNextAsync { $script:Calls += 'next' }
        function Get-AppleMusicSession { $player }
        $realWait = ${function:Wait-AsyncOperation}
        function Wait-AsyncOperation { [pscustomobject]@{ Title = 'Song'; Artist = 'Artist'; Thumbnail = $null } }

        # Lets the given number of pretend seconds pass, checking twice a second.
        function Step-Clock([double]$Seconds) {
            for ($i = 0; $i -lt $Seconds * 2; $i++) {
                Invoke-WatchdogStep
                $script:Clock = $script:Clock.AddSeconds(0.5)
            }
        }
        # Goes silent and stops right after the watchdog presses play again.
        function Start-SilentFix {
            $script:Level = 0
            for ($i = 0; $i -lt 100 -and $State.Phase -ne 'Resumed'; $i++) { Step-Clock 0.5 }
            $State.Phase | Should -Be 'Resumed'
        }
        function Get-Log { Get-Content $LogPath -Encoding UTF8 }
    }

    Context 'Fixing the sound' {
        It 'leaves music with sound alone' {
            Step-Clock 60
            $Calls | Should -BeNullOrEmpty
        }

        It 'leaves a short silence alone' {
            $script:Level = 0; Step-Clock 3
            $script:Level = 0.3; Step-Clock 10
            $Calls | Should -BeNullOrEmpty
        }

        It 'does nothing until you start watching' {
            $State.Active = $false
            $script:Level = 0; Step-Clock 60
            $Calls | Should -BeNullOrEmpty
        }

        It 'pauses and plays after 4 seconds of silence' {
            Start-SilentFix
            $script:Level = 0.3; Step-Clock 5
            $Calls -join ',' | Should -Be 'pause,play'
            $State.FixHistory[0].Result | Should -Be 'Worked'
        }

        It 'tries harder each time, restarting Apple Music once at the end' {
            $script:Level = 0; Step-Clock 200
            $Calls -join ',' | Should -BeLike 'pause,play,pause,play,previous,next,open,play,pause,play*'
            # Still silent over half an hour later: it doesn't restart it again.
            $script:Clock = $script:Clock.AddMinutes(31); Step-Clock 60
            @($Calls -eq 'open').Count | Should -Be 1
        }

        It 'never restarts Apple Music when that is switched off' {
            $Settings.RestartAppleMusic = $false
            $script:Level = 0; Step-Clock 200
            $Calls | Should -Not -Contain 'open'
        }

        It 'presses play if pausing went through but Apple Music gave an error' {
            $script:PlayerError = 'no answer'
            $script:Level = 0; Step-Clock 6
            $Calls | Should -Contain 'pause'
            $Status | Should -Be 'Playing'
        }

        It 'gives up on an Apple Music that never answers' {
            $never = New-Object 'System.Threading.Tasks.TaskCompletionSource[bool]'
            $asTaskMethod = [pscustomobject]@{}
            $asTaskMethod | Add-Member ScriptMethod MakeGenericMethod { $this }
            $asTaskMethod | Add-Member ScriptMethod Invoke { , $never.Task }
            # Ends the wait after 15 seconds, so if this breaks it fails rather than hangs.
            $rescue = New-Object System.Threading.CancellationTokenSource 15000
            [void]$rescue.Token.Register([Delegate]::CreateDelegate([Action], $never, 'SetCanceled'))
            { & $realWait $null ([bool]) } | Should -Throw "Apple Music didn't respond"
        }
    }

    Context 'When the internet is down' {
        BeforeEach {
            $script:Online = $false
            $script:Level = 0; Step-Clock 30
        }

        It 'waits, then fixes the sound once it is back' {
            $Calls | Should -BeNullOrEmpty
            $State.Phase | Should -Be 'Offline'
            $script:Online = $true; Step-Clock 10
            $Calls -join ',' | Should -Be 'pause,play'
        }

        It 'presses play if Apple Music stopped in the meantime' {
            $script:Status = 'Paused'; Step-Clock 5
            $script:Online = $true; Step-Clock 10
            $Calls -join ',' | Should -Be 'play'
        }

        It 'leaves it paused with "Stay paused when I pause" on' {
            $Settings.RespectPause = $true
            $script:Status = 'Paused'; Step-Clock 5
            $script:Online = $true; Step-Clock 10
            $Calls | Should -BeNullOrEmpty
        }
    }

    Context 'Fix history' {
        It 'keeps a fix you paused as Paused after you press play' {
            Start-SilentFix
            $script:Status = 'Paused'; Step-Clock 10
            $script:Status = 'Playing'; $script:Level = 0.3; Step-Clock 5
            $State.FixHistory[0].Result | Should -Be 'Paused'
        }

        It 'waits for a song that is still loading' {
            Start-SilentFix
            $script:Status = 'Changing'; Step-Clock 5
            $script:Status = 'Playing'; $script:Level = 0.3; Step-Clock 5
            $State.FixHistory[0].Result | Should -Be 'Worked'
        }

        It 'counts sound that comes back a little late' {
            Start-SilentFix; Step-Clock 5
            $State.FixHistory[0].Result | Should -Be 'Failed'
            $script:Level = 0.3; Step-Clock 2
            $State.FixHistory[0].Result | Should -Be 'Worked'
        }

        It 'is still there after a restart, until it is cleared' {
            Start-SilentFix; Step-Clock 5
            $State.FixHistory.Clear(); Read-FixHistory
            $State.FixHistory.Count | Should -Be 1
            $State.FixHistory[0].Title | Should -Be 'Song'
            $State.FixHistory.Clear(); Save-FixHistory; Read-FixHistory
            $State.FixHistory.Count | Should -Be 0
        }
    }

    Context 'Log' {
        It 'keeps fixing the sound while another program has the log open' {
            Add-LogLine 'first'
            $lock = [IO.File]::Open($LogPath, 'Open', 'ReadWrite', 'None')
            try { Start-SilentFix } finally { $lock.Close() }
            $Calls -join ',' | Should -Be 'pause,play'
        }

        It 'keeps song names in other alphabets' {
            $name = [string][char]0x590F + [char]0x5929
            Add-LogLine $name
            Get-Log | Select-Object -Last 1 | Should -BeLike "*$name"
        }

        It 'starts a new file at 1 MB' {
            Set-Content $LogPath ('x' * 1.1MB)
            Add-LogLine 'after'
            (Get-Item $LogPath).Length | Should -BeLessThan 1KB
            "$LogPath.old" | Should -Exist
        }

        It 'takes a file name on its own' {
            Push-Location $TestDrive
            try { . $Core -LogPath 'only-a-name.log' } finally { Pop-Location }
            $LogPath | Should -Be (Join-Path (Get-Item $TestDrive).FullName 'only-a-name.log')
        }
    }

    Context 'Settings' {
        It 'replaces values that make no sense' {
            '{ "SilentSeconds": "abc", "CooldownSeconds": 99999, "KeepAwake": "false", "Theme": "Pink", "SettingsVersion": 2 }' | Set-Content "$data\settings.json"
            . $Core
            $Settings.SilentSeconds | Should -Be 4
            $Settings.CooldownSeconds | Should -Be 3600
            $Settings.KeepAwake | Should -BeFalse
            $Settings.Theme | Should -Be 'System'
        }

        It 'starts with the defaults when the file is broken' {
            '{ broken' | Set-Content "$data\settings.json"
            . $Core -WarningAction SilentlyContinue 3>$null
            $Settings.SilentSeconds | Should -Be 4
        }

        It 'moves the old 12 second default to 4' {
            '{ "SilentSeconds": 12 }' | Set-Content "$data\settings.json"
            . $Core
            $Settings.SilentSeconds | Should -Be 4
        }

        It 'does not save values given on the command line' {
            '{ "SilentSeconds": 7, "SettingsVersion": 2 }' | Set-Content "$data\settings.json"
            . $Core -SilentSeconds 30
            $Settings.SilentSeconds | Should -Be 30
            Save-WatchdogSetting
            (Get-Content "$data\settings.json" -Raw | ConvertFrom-Json).SilentSeconds | Should -Be 7
        }
    }
}
