# The mini player: showing it, moving it, and remembering where it was.
# Dot-sourced inside Show-WatchdogWindow (WatchdogWindow.ps1), so it shares its variables.

# The mini player takes the main window's place, and the other way round.
function Set-MiniPosition {
    $left = 0.0
    $top = 0.0
    $number = [Globalization.NumberStyles]::Float
    $invariant = [Globalization.CultureInfo]::InvariantCulture
    $saved = [double]::TryParse([string]$Settings.MiniLeft, $number, $invariant, [ref]$left) -and
    [double]::TryParse([string]$Settings.MiniTop, $number, $invariant, [ref]$top)
    # Only where it was if that's still on a screen (one may have been unplugged).
    $onScreen = $saved -and $left -ge [System.Windows.SystemParameters]::VirtualScreenLeft -and
    $top -ge [System.Windows.SystemParameters]::VirtualScreenTop -and
    $left + $mini.Width -le [System.Windows.SystemParameters]::VirtualScreenLeft + [System.Windows.SystemParameters]::VirtualScreenWidth -and
    $top + $mini.Height -le [System.Windows.SystemParameters]::VirtualScreenTop + [System.Windows.SystemParameters]::VirtualScreenHeight
    if (-not $onScreen) {
        # Bottom right, above the taskbar.
        $area = [System.Windows.SystemParameters]::WorkArea
        $left = $area.Right - $mini.Width - 8
        $top = $area.Bottom - $mini.Height - 8
    }
    $mini.Left = $left
    $mini.Top = $top
    $ui.MiniPlaced = $true
}

function Save-MiniPosition {
    if (-not $ui.MiniPlaced) { return }
    $Settings.MiniLeft = [Math]::Round($mini.Left)
    $Settings.MiniTop = [Math]::Round($mini.Top)
    Save-WatchdogSetting
}

function Show-MiniPlayer {
    if (-not $ui.MiniPlaced) { Set-MiniPosition }
    $ui.MiniMode = $true
    Update-Display
    $mini.Show()
    [void]$mini.Activate()
    Start-Animation $ui.MiniRoot ([System.Windows.UIElement]::OpacityProperty) 1 220 0
    $window.Hide()
    Update-Tray
}

function Show-FullWindow {
    $ui.MiniMode = $false
    Save-MiniPosition
    $window.Show()
    if ($window.WindowState -eq 'Minimized') { $window.WindowState = 'Normal' }
    [void]$window.Activate()
    $mini.Hide()
    Update-Tray
    Update-Display
}

$ui.MiniButton.Add_Click({ Show-MiniPlayer })
$ui.MiniExpand.Add_Click({ Show-FullWindow })
$ui.MiniPrevious.Add_Click({ Invoke-MediaButton 'Previous' })
$ui.MiniPlay.Add_Click({ Invoke-MediaButton 'PlayPause' })
$ui.MiniNext.Add_Click({ Invoke-MediaButton 'Next' })
$ui.MiniWatch.Add_Click({
        if ($State.Active) { Stop-Watching 'Stopped watching' } else { Start-Watching }
        Update-Display
    })
# Drag it anywhere; double-click for the full window.
$ui.MiniCard.Add_MouseLeftButtonDown({
        param($source, $e)
        if ($e.ClickCount -eq 2) { Show-FullWindow; return }
        try { $mini.DragMove() } catch { Write-Verbose "Couldn't move the mini player: $($_.Exception.Message)" }
        [void]$source
    })
$ui.MiniCard.Add_MouseEnter({ Start-Animation $ui.MiniExpand ([System.Windows.UIElement]::OpacityProperty) 1 150 })
$ui.MiniCard.Add_MouseLeave({ Start-Animation $ui.MiniExpand ([System.Windows.UIElement]::OpacityProperty) 0 250 })
$mini.Add_PreviewKeyDown({ if (Invoke-Shortcut $_) { $_.Handled = $true } })
# Closing it (Alt+F4) goes back to the full window, unless the watchdog is closing.
$mini.Add_Closing({
        if (-not $ui.MiniClosing) {
            $_.Cancel = $true
            Show-FullWindow
        }
    })
