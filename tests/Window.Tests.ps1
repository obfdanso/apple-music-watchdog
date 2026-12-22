# Tests the window's parts without opening it. Needs Pester 5 and Windows PowerShell 5.1:
#   powershell -Command "Invoke-Pester tests"

BeforeAll {
    Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
    $script:Src = if ($env:WATCHDOG_SRC) { $env:WATCHDOG_SRC } else { Join-Path $PSScriptRoot '..\src' }
}

Describe 'Layout' {
    BeforeAll {
        $code = (Get-ChildItem "$Src\Window*.ps1", "$Src\WatchdogWindow.ps1" | Get-Content -Raw) -join "`n"
        $colors = [regex]::Matches($code, "(\w+) = '#[0-9A-F]{6,8}'") | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique
        $layouts = 'Window.xaml', 'MiniPlayer.xaml' | ForEach-Object {
            $xaml = [IO.File]::ReadAllText("$Src\$_")
            foreach ($color in $colors) { $xaml = $xaml.Replace("{{$color}}", "{DynamicResource c_$color}") }
            $xaml
        }
    }

    It 'loads, with every colour it uses defined' {
        foreach ($xaml in $layouts) {
            $xaml | Should -Not -Match '\{\{'
            [Windows.Markup.XamlReader]::Parse($xaml) | Should -BeOfType [System.Windows.Window]
        }
    }

    It 'has every button and text the code uses' {
        $names = [regex]::Matches($layouts -join '', 'x:Name="(\w+)"') | ForEach-Object { $_.Groups[1].Value }
        $used = [regex]::Matches($code, '\$ui\.(\w+)\.(Add_|Text|IsEnabled|IsChecked|Visibility|Content|Background)') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique
        $used.Count | Should -BeGreaterThan 40
        $used | Where-Object { $_ -notin $names } | Should -BeNullOrEmpty
    }
}

Describe 'Timer' {
    BeforeEach {
        $AudioProcesses = [string[]]@('not-a-real-app')
        $script:Log = @()
        $script:Volume = 1.0
        $script:Paused = $false
        $Settings = @{ StopAfterEnabled = $true; StopAfterHours = 0; StopAfterMinutes = 45; PauseWhenDone = $true; FadeOut = $true; RestoreVolume = -1.0 }
        $State = @{ Active = $false; Phase = 'Watching'; FadeFrom = -1.0; Fixes = 0; SilentSince = $null; Manager = $null }
        $ui = @{ Deadline = $null; EndedAt = $null; RestoreAt = $null }
        if (-not ('AppAudio' -as [type])) { Add-Type -Path "$Src\AppAudio.cs" }
        function Add-LogLine($Message) { $script:Log += $Message }
        function Save-WatchdogSetting { }
        function Stop-ConnectionCheck { }
        function Update-Display { }
        function Wait-AsyncOperation { }
        function Get-AppleMusicSession {
            $player = [pscustomobject]@{}
            $player | Add-Member ScriptMethod GetPlaybackInfo { [pscustomobject]@{ PlaybackStatus = 'Playing' } }
            $player | Add-Member ScriptMethod TryPauseAsync { $script:Paused = $true }
            $player
        }
        . "$Src\WindowTimer.ps1"
    }

    It 'counts down from when you start watching' {
        Start-Watching
        ($ui.Deadline - (Get-Date)).TotalMinutes | Should -BeGreaterThan 44.9
        ($ui.Deadline - (Get-Date)).TotalMinutes | Should -Not -BeGreaterThan 45
    }

    It 'has no countdown while it is switched off' {
        $Settings.StopAfterEnabled = $false
        Start-Watching
        $ui.Deadline | Should -BeNullOrEmpty
    }

    It 'keeps between 5 minutes and 23 hours 55' -ForEach @(
        @{ Minutes = -15; Hours = 0; Rest = 5 }
        @{ Minutes = 90; Hours = 1; Rest = 30 }
        @{ Minutes = 9999; Hours = 23; Rest = 55 }
    ) {
        Set-TimerLength $Minutes
        $Settings.StopAfterHours | Should -Be $Hours
        $Settings.StopAfterMinutes | Should -Be $Rest
    }

    It 'pauses Apple Music when the time is up' {
        Start-Watching
        Update-Timer
        $Paused | Should -BeFalse
        $ui.Deadline = (Get-Date).AddSeconds(-1)
        Update-Timer
        $Paused | Should -BeTrue
        $State.Active | Should -BeFalse
        $ui.EndedAt | Should -Not -BeNullOrEmpty
    }

    It 'leaves the music playing with that switched off' {
        $Settings.PauseWhenDone = $false
        Start-Watching; Stop-Session
        $Paused | Should -BeFalse
        $State.Active | Should -BeFalse
    }

    It 'keeps the volume to put back if Apple Music closed during the fade' {
        Start-Watching
        $State.FadeFrom = 0.8; $Settings.RestoreVolume = 0.8
        Stop-Fade
        $Settings.RestoreVolume | Should -Be 0.8
    }
}

Describe 'Artwork colours' {
    BeforeAll {
        . "$Src\Artwork.ps1"
        # A picture that's one colour on the left and another on the right.
        function New-Picture([byte[]]$Left, [byte[]]$Right) {
            $bytes = New-Object byte[] (64 * 64 * 4)
            for ($i = 0; $i -lt 64 * 64; $i++) {
                $color = if ($i % 64 -lt 40) { $Left } else { $Right }
                $bytes[$i * 4] = $color[2]; $bytes[$i * 4 + 1] = $color[1]; $bytes[$i * 4 + 2] = $color[0]; $bytes[$i * 4 + 3] = 255
            }
            [System.Windows.Media.Imaging.BitmapSource]::Create(64, 64, 96, 96, [System.Windows.Media.PixelFormats]::Bgra32, $null, $bytes, 256)
        }
    }

    It 'finds the two main colours' {
        $colors = Get-ArtworkPalette (New-Picture @(200, 30, 30) @(30, 30, 200))
        $colors[0].R | Should -BeGreaterThan 150
        $colors[1].B | Should -BeGreaterThan 150
    }

    It 'prefers a real colour over a black background' {
        $colors = Get-ArtworkPalette (New-Picture @(5, 5, 5) @(30, 160, 60))
        $colors[0].G | Should -BeGreaterThan 100
    }

    It 'makes a background that text is readable on' -ForEach @(
        @{ Hex = '#FF0000' }, @{ Hex = '#FFFF00' }, @{ Hex = '#0000FF' }, @{ Hex = '#FFFFFF' }, @{ Hex = '#000000' }, @{ Hex = '#808080' }
    ) {
        $color = [System.Windows.Media.ColorConverter]::ConvertFromString($Hex)
        $brightness = { param($c) (0.299 * $c.R + 0.587 * $c.G + 0.114 * $c.B) / 255 }
        & $brightness (ConvertTo-PageColor $color $true) | Should -BeLessThan 0.5
        & $brightness (ConvertTo-PageColor $color $false) | Should -BeGreaterThan 0.7
    }
}
