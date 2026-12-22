# Starting and stopping watching, and the timer: its countdown, the fade-out, and what
# happens when the time is up.
# Dot-sourced inside Show-WatchdogWindow (WatchdogWindow.ps1), so it shares its variables.

function Get-TimerLength { [Math]::Max(1, $Settings.StopAfterHours * 60 + $Settings.StopAfterMinutes) }

# Starts the time limit from now, if one is set.
function Reset-Deadline {
    Stop-Fade
    $ui.EndedAt = $null
    $ui.Deadline = if ($State.Active -and $Settings.StopAfterEnabled) { (Get-Date).AddMinutes((Get-TimerLength)) } else { $null }
}

function Set-TimerLength([int]$Minutes) {
    $Minutes = [Math]::Min(23 * 60 + 55, [Math]::Max(5, $Minutes))
    $Settings.StopAfterHours = [int][Math]::Floor($Minutes / 60)
    $Settings.StopAfterMinutes = $Minutes % 60
    Save-WatchdogSetting
    Reset-Deadline
    Update-Display
}

# Fading out at the end of the timer: Apple Music's volume (in the Windows volume
# mixer) goes down over the last 30 seconds, and is put back after it's paused.
$FadeSeconds = 30
$fadeTimer = New-Object System.Windows.Threading.DispatcherTimer
$fadeTimer.Interval = [TimeSpan]::FromMilliseconds(100)
$fadeTimer.Add_Tick({
        try {
            if (-not $ui.Deadline) { Stop-Fade; return }
            $span = ($ui.Deadline - $ui.FadeStart).TotalSeconds
            $done = if ($span -gt 0) { [Math]::Min(1.0, ((Get-Date) - $ui.FadeStart).TotalSeconds / $span) } else { 1.0 }
            # Squared, so it sounds like an even fade rather than a sudden drop at the end.
            [void][AppAudio]::SetVolume($AudioProcesses, [float]($State.FadeFrom * (1 - $done) * (1 - $done)))
        }
        catch {
            Add-LogLine "Error while fading out: $($_.Exception.Message)"
            Stop-Fade
        }
    })

function Start-Fade {
    $volume = [AppAudio]::GetVolume($AudioProcesses)
    if ($volume -le 0) { return }
    $State.FadeFrom = $volume
    $ui.FadeStart = Get-Date
    # Saved, so the volume can still be put back if the PC shuts down mid-fade.
    $Settings.RestoreVolume = $volume
    Save-WatchdogSetting
    $fadeTimer.Start()
    Add-LogLine 'Fading out'
}

# Ends a fade and puts the volume back.
function Stop-Fade {
    $fadeTimer.Stop()
    $ui.RestoreAt = $null
    if ($State.FadeFrom -lt 0) { return }
    $restored = [AppAudio]::SetVolume($AudioProcesses, $State.FadeFrom) -gt 0
    $State.FadeFrom = -1.0
    # If Apple Music isn't open, the saved volume stays, and the watchdog puts it
    # back once it is (see Invoke-WatchdogStep).
    if ($restored) {
        $Settings.RestoreVolume = -1.0
        Save-WatchdogSetting
    }
}

function Start-Watching {
    $State.Active = $true
    $ui.ActiveSince = Get-Date
    Reset-Deadline
    Add-LogLine 'Started watching'
}

function Stop-Watching([string]$Reason) {
    # Puts the volume back straight away, unless the timer is about to (Stop-Session).
    if (-not $ui.RestoreAt) { Stop-Fade }
    $State.Active = $false
    $State.SilentSince = $null
    # A connection check or a wait for the internet is for a fix that won't happen now.
    if ($State.Phase -in 'Checking', 'Offline') {
        Stop-ConnectionCheck
        $State.Phase = 'Watching'
    }
    $ui.Deadline = $null
    [AppAudio]::SetKeepAwake($false)
    Add-LogLine $Reason
}

function Stop-Session {
    $fixed = switch ($State.Fixes) { 0 { 'no fixes needed' } 1 { 'fixed once' } default { "fixed $_ times" } }
    if ($State.FadeFrom -ge 0) {
        # Faded out: put the volume back a moment after pausing, once it's quiet.
        $fadeTimer.Stop()
        $ui.RestoreAt = (Get-Date).AddSeconds(1.5)
        $ui.PauseRetried = $false
    }
    Stop-Watching "Time is up. Stopped watching ($fixed)"
    $ui.EndedAt = Get-Date
    if ($Settings.PauseWhenDone) {
        # Don't let a fix that's under way press play again afterwards.
        $State.Phase = 'Watching'
        $State.FixKind = ''
        $State.FixSession = $null
        Stop-ConnectionCheck
        $session = Get-AppleMusicSession $State.Manager
        # Anything but already paused or stopped (it may be between songs, say).
        if ($session -and $session.GetPlaybackInfo().PlaybackStatus -notin 'Paused', 'Stopped', 'Closed') {
            [void](Wait-AsyncOperation ($session.TryPauseAsync()) ([bool]))
            Add-LogLine 'Paused Apple Music'
        }
    }
}

# Called twice a second: starts the fade, ends the session, and puts the volume back,
# each when it's time.
function Update-Timer {
    $now = Get-Date
    if ($ui.Deadline -and $Settings.PauseWhenDone -and $Settings.FadeOut -and $State.FadeFrom -lt 0 -and
        $State.Status -eq 'Playing' -and $now -ge $ui.Deadline.AddSeconds(-$FadeSeconds) -and $now -lt $ui.Deadline) {
        Start-Fade
    }
    if ($ui.Deadline -and $now -ge $ui.Deadline) { Stop-Session }
    if ($ui.RestoreAt -and $now -ge $ui.RestoreAt) {
        if ($State.Status -eq 'Playing' -and -not $ui.PauseRetried) {
            # Still playing after the fade: try pausing once more before turning
            # the volume back up, rather than blasting the music at full volume.
            $ui.PauseRetried = $true
            $ui.RestoreAt = $now.AddSeconds(1.5)
            $session = Get-AppleMusicSession $State.Manager
            if ($session) { [void](Wait-AsyncOperation ($session.TryPauseAsync()) ([bool])) }
            Add-LogLine 'Apple Music was still playing after the timer. Pausing it again.'
        }
        else { Stop-Fade }
    }
}
