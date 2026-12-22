# The tray icon and its menu.
# Dot-sourced inside Show-WatchdogWindow (WatchdogWindow.ps1), so it shares its variables.

# The tray icon, shown while "Keep running in the tray when closed" is on.
$tray = New-Object System.Windows.Forms.NotifyIcon
$tray.Icon = New-Object System.Drawing.Icon ((New-Object System.IO.MemoryStream (, $iconData))), ([System.Windows.Forms.SystemInformation]::SmallIconSize)
$trayMenu = New-Object System.Windows.Forms.ContextMenuStrip
$trayOpen = $trayMenu.Items.Add('Open Apple Music Watchdog')
$trayOpen.Font = New-Object System.Drawing.Font($trayOpen.Font, [System.Drawing.FontStyle]::Bold)
$trayMini = $trayMenu.Items.Add('Mini Player')
[void]$trayMenu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))
$traySong = $trayMenu.Items.Add('')
$traySong.Enabled = $false
$trayPlay = $trayMenu.Items.Add('Play')
$trayNext = $trayMenu.Items.Add('Next')
$trayPrevious = $trayMenu.Items.Add('Previous')
[void]$trayMenu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))
$trayToggle = $trayMenu.Items.Add('Start Watching')
[void]$trayMenu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))
$trayQuit = $trayMenu.Items.Add('Quit')
$tray.ContextMenuStrip = $trayMenu
$ui.Quitting = $false
$ui.TrayHinted = $false

function Update-Tray {
    $tray.Visible = $Settings.CloseToTray -or -not ($window.IsVisible -or $mini.IsVisible)
    $tray.Text = if ($State.Active) { 'Apple Music Watchdog: watching' } else { 'Apple Music Watchdog: not watching' }
}

function Hide-ToTray {
    $window.Hide()
    Update-Tray
    if (-not $ui.TrayHinted) {
        $ui.TrayHinted = $true
        $tray.ShowBalloonTip(4000, 'Apple Music Watchdog', 'Still running here. Click the icon to open it, or right-click to quit.', 'None')
    }
}

function Show-FromTray {
    if ($ui.MiniMode) {
        $mini.Show()
        [void]$mini.Activate()
        Update-Tray
        Update-Display
        return
    }
    $window.Show()
    if ($window.WindowState -eq 'Minimized') { $window.WindowState = 'Normal' }
    [void]$window.Activate()
    Update-Tray
    Update-Display
}

$trayOpen.Add_Click({ Show-FromTray })
$trayMini.Add_Click({ if ($ui.MiniMode) { Show-FullWindow } else { Show-MiniPlayer } })
$trayToggle.Add_Click({
        if ($State.Active) { Stop-Watching 'Stopped watching' } else { Start-Watching }
        Update-Tray
    })
$trayQuit.Add_Click({ $ui.Quitting = $true; $window.Close() })
$trayPlay.Add_Click({ Invoke-MediaButton 'PlayPause' })
$trayNext.Add_Click({ Invoke-MediaButton 'Next' })
$trayPrevious.Add_Click({ Invoke-MediaButton 'Previous' })
$trayMenu.Add_Opening({
        $trayToggle.Text = if ($State.Active) { 'Stop Watching' } else { 'Start Watching' }
        $trayMini.Text = if ($ui.MiniMode) { 'Full Window' } else { 'Mini Player' }
        $hasApp = $State.Status -ne 'Not running'
        $song = if ($State.Title) { $State.Title } elseif ($hasApp) { 'Nothing playing' } else { 'Apple Music isn''t open' }
        if ($song.Length -gt 48) { $song = $song.Substring(0, 47) + '...' }
        $traySong.Text = $song.Replace('&', '&&')   # a single & would underline the next letter
        $trayPlay.Text = if ($State.Status -eq 'Playing') { 'Pause' } else { 'Play' }
        foreach ($item in $trayPlay, $trayNext, $trayPrevious) { $item.Enabled = $hasApp }
    })
$tray.Add_MouseClick({ if ($_.Button -eq 'Left') { Show-FromTray } })
