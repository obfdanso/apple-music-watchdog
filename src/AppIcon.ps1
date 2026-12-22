# The app's icon, and the shortcuts that carry it. Dot-sourced by WatchdogWindow.ps1,
# with the taskbar identity ($AppId) from AppleMusicWatchdog.ps1.

$IconPath = Join-Path $env:LOCALAPPDATA 'AppleMusicWatchdog\watchdog.ico'
$ShortcutName = 'Apple Music Watchdog.lnk'

# The app icon: a white rounded tile with the watchdog symbol in black, like the
# Apple Music icon, or the other way round for a dark taskbar. Drawn at one size,
# as a PNG.
function New-WatchdogIconImage([int]$Size, [bool]$Dark) {
    $visual = New-Object System.Windows.Media.DrawingVisual
    $context = $visual.RenderOpen()
    $tile, $symbol, $edgeColor = if ($Dark) {
        [System.Windows.Media.Brushes]::Black, [System.Windows.Media.Brushes]::White, [System.Windows.Media.Color]::FromArgb(70, 255, 255, 255)
    }
    else {
        [System.Windows.Media.Brushes]::White, [System.Windows.Media.Brushes]::Black, [System.Windows.Media.Color]::FromArgb(40, 0, 0, 0)
    }
    $edge = New-Object System.Windows.Media.Pen ((New-Object System.Windows.Media.SolidColorBrush $edgeColor)), 1
    $radius = $Size * 0.22
    $context.DrawRoundedRectangle($tile, $edge, (New-Object System.Windows.Rect 0.5, 0.5, ($Size - 1), ($Size - 1)), $radius, $radius)
    $typeface = New-Object System.Windows.Media.Typeface 'Segoe Fluent Icons, Segoe MDL2 Assets'
    $glyph = New-Object System.Windows.Media.FormattedText ([string][char]0xE9D9), ([Globalization.CultureInfo]::InvariantCulture), 'LeftToRight', $typeface, ($Size * 0.56), $symbol
    $context.DrawText($glyph, (New-Object System.Windows.Point (($Size - $glyph.Width) / 2), (($Size - $glyph.Height) / 2)))
    $context.Close()
    $bitmap = New-Object System.Windows.Media.Imaging.RenderTargetBitmap $Size, $Size, 96, 96, ([System.Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = New-Object System.IO.MemoryStream
    $encoder.Save($stream)
    , $stream.ToArray()
}

# The app icon as .ico file data, at every size Windows asks for.
function New-WatchdogIconData([bool]$Dark) {
    $sizes = 16, 20, 24, 32, 40, 48, 64, 256
    $images = foreach ($size in $sizes) { , (New-WatchdogIconImage $size $Dark) }
    $stream = New-Object System.IO.MemoryStream
    $writer = New-Object System.IO.BinaryWriter $stream
    $writer.Write([uint16]0)              # reserved
    $writer.Write([uint16]1)              # type: icon
    $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $side = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }   # 0 means 256
        $writer.Write([byte]$side)
        $writer.Write([byte]$side)
        $writer.Write([byte]0)            # no palette
        $writer.Write([byte]0)            # reserved
        $writer.Write([uint16]1)          # colour planes
        $writer.Write([uint16]32)         # bits per pixel
        $writer.Write([uint32]$images[$i].Length)
        $writer.Write([uint32]$offset)
        $offset += $images[$i].Length
    }
    foreach ($image in $images) { $writer.Write([byte[]]$image) }
    $writer.Flush()
    , $stream.ToArray()
}

# Saves the icon, and an "Apple Music Watchdog" shortcut in the project folder and the
# Start menu. They open the window directly, with no console window flashing up, and
# share the window's taskbar identity, so pinning the window pins the shortcut.
function Update-WatchdogShortcut([byte[]]$IconData) {
    $dir = Split-Path $IconPath
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    $existing = if (Test-Path $IconPath) { [IO.File]::ReadAllBytes($IconPath) } else { $null }
    if (-not $existing -or [Convert]::ToBase64String($existing) -ne [Convert]::ToBase64String($IconData)) {
        [IO.File]::WriteAllBytes($IconPath, $IconData)
    }

    $conhost = Join-Path $env:SystemRoot 'System32\conhost.exe'
    $powershell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $script = Join-Path $PSScriptRoot 'AppleMusicWatchdog.ps1'
    # conhost --headless runs PowerShell with no console window at all.
    $arguments = '--headless "{0}" -NoProfile -ExecutionPolicy Bypass -File "{1}" -Window' -f $powershell, $script
    $places = @(
        (Join-Path (Split-Path $PSScriptRoot) $ShortcutName),
        (Join-Path ([Environment]::GetFolderPath('Programs')) $ShortcutName)
    )
    foreach ($place in $places) {
        [WindowsShell]::SaveShortcut($place, $conhost, $arguments, $PSScriptRoot, $IconPath,
            'Keeps Apple Music playing when it goes silent', $AppId)
    }
}
