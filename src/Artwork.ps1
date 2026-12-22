# The song's album art: loading it, blurring it, and finding the colours that fill the
# window. Dot-sourced by WatchdogWindow.ps1.

# The artwork's two main colours, for filling Now Playing: the most common colour,
# and the most common one that's clearly different (or the first again if there
# isn't one). Bright, colourful pixels count for more, so a colourful cover isn't
# summed up by its grey background, but a black-and-white cover still gives greys.
# Near-black or near-white only leads if there's no real colour in a good share of
# the cover, so a cover that's mostly shadow still gets its colour.
function Get-ArtworkPalette($Image) {
    $scale = New-Object System.Windows.Media.ScaleTransform (32.0 / $Image.PixelWidth), (32.0 / $Image.PixelHeight)
    $small = New-Object System.Windows.Media.Imaging.TransformedBitmap $Image, $scale
    $pixels = New-Object System.Windows.Media.Imaging.FormatConvertedBitmap $small, ([System.Windows.Media.PixelFormats]::Bgra32), $null, 0
    $bytes = New-Object byte[] ($pixels.PixelWidth * $pixels.PixelHeight * 4)
    $pixels.CopyPixels($bytes, $pixels.PixelWidth * 4, 0)
    # Group similar colours: 8 levels each of red, green and blue.
    $weight = New-Object double[] 512
    $red = New-Object double[] 512
    $green = New-Object double[] 512
    $blue = New-Object double[] 512
    for ($i = 0; $i -lt $bytes.Length; $i += 4) {
        $b = [int]$bytes[$i]; $g = [int]$bytes[$i + 1]; $r = [int]$bytes[$i + 2]
        $max = [Math]::Max($r, [Math]::Max($g, $b))
        $min = [Math]::Min($r, [Math]::Min($g, $b))
        $w = if ($max -gt 0) { 1.0 + 3.0 * ($max - $min) / 255.0 } else { 1.0 }
        $group = (($r -shr 5) -shl 6) -bor (($g -shr 5) -shl 3) -bor ($b -shr 5)
        $weight[$group] += $w
        $red[$group] += $r * $w
        $green[$group] += $g * $w
        $blue[$group] += $b * $w
    }
    $first = 0
    for ($i = 1; $i -lt 512; $i++) { if ($weight[$i] -gt $weight[$first]) { $first = $i } }
    $average = { param($n) [System.Windows.Media.Color]::FromRgb([byte]($red[$n] / $weight[$n]), [byte]($green[$n] / $weight[$n]), [byte]($blue[$n] / $weight[$n])) }
    $isExtreme = { param($c) [Math]::Max($c.R, [Math]::Max($c.G, $c.B)) -lt 48 -or [Math]::Min($c.R, [Math]::Min($c.G, $c.B)) -gt 225 }
    if (& $isExtreme (& $average $first)) {
        $best = $null
        for ($i = 0; $i -lt 512; $i++) {
            if ($weight[$i] -lt $weight[$first] * 0.15 -or (& $isExtreme (& $average $i))) { continue }
            if ($null -eq $best -or $weight[$i] -gt $weight[$best]) { $best = $i }
        }
        if ($null -ne $best) { $first = $best }
    }
    $main = & $average $first
    $second = $null
    for ($i = 0; $i -lt 512; $i++) {
        if ($weight[$i] -lt $weight[$first] * 0.05) { continue }
        $color = & $average $i
        $distance = [Math]::Sqrt([Math]::Pow($color.R - $main.R, 2) + [Math]::Pow($color.G - $main.G, 2) + [Math]::Pow($color.B - $main.B, 2))
        if ($distance -gt 64 -and ($null -eq $second -or $weight[$i] -gt $weight[$second])) { $second = $i }
    }
    $other = if ($null -ne $second) { & $average $second } else { $main }
    , @($main, $other)
}

# An artwork colour turned into a background that text stays readable on: dark and
# not too vivid for the dark theme, pale for the light one. Keeps the colour's hue.
function ConvertTo-PageColor([System.Windows.Media.Color]$Color, [bool]$Dark) {
    $r = $Color.R / 255.0; $g = $Color.G / 255.0; $b = $Color.B / 255.0
    $max = [Math]::Max($r, [Math]::Max($g, $b)); $min = [Math]::Min($r, [Math]::Min($g, $b))
    $lightness = ($max + $min) / 2
    $chroma = $max - $min
    if ($chroma -lt 0.06) { $chroma = 0.0 }   # near-grey: keep it grey, not faintly tinted
    $saturation = if ($chroma -eq 0) { 0.0 } else { [Math]::Min(1.0, $chroma / (1 - [Math]::Abs(2 * $lightness - 1))) }
    $hue = if ($chroma -eq 0) { 0.0 }
    elseif ($max -eq $r) { 60 * ((($g - $b) / $chroma) % 6) }
    elseif ($max -eq $g) { 60 * (($b - $r) / $chroma + 2) }
    else { 60 * (($r - $g) / $chroma + 4) }
    if ($hue -lt 0) { $hue += 360 }
    if ($Dark) {
        $lightness = [Math]::Min(0.32, [Math]::Max(0.14, 0.06 + 0.8 * $lightness))
        $saturation = [Math]::Min(0.6, $saturation)
    }
    else {
        $lightness = 0.80 + 0.12 * $lightness
        $saturation = [Math]::Min(0.50, $saturation)
    }
    # Back to red, green and blue.
    $c = (1 - [Math]::Abs(2 * $lightness - 1)) * $saturation
    $x = $c * (1 - [Math]::Abs((($hue / 60) % 2) - 1))
    $m = $lightness - $c / 2
    $rgb = switch ([int][Math]::Floor($hue / 60) % 6) {
        0 { $c, $x, 0.0 }
        1 { $x, $c, 0.0 }
        2 { 0.0, $c, $x }
        3 { 0.0, $x, $c }
        4 { $x, 0.0, $c }
        default { $c, 0.0, $x }
    }
    [System.Windows.Media.Color]::FromRgb([byte](255 * ($rgb[0] + $m)), [byte](255 * ($rgb[1] + $m)), [byte](255 * ($rgb[2] + $m)))
}

# Reads a song's album art (a Windows media thumbnail) into an image the window can show.
function Read-Artwork($Reference) {
    $stream = Wait-AsyncOperation ($Reference.OpenReadAsync()) ([Windows.Storage.Streams.IRandomAccessStreamWithContentType])
    try {
        $asStream = [System.IO.WindowsRuntimeStreamExtensions].GetMethod('AsStreamForRead', [Type[]]@([Windows.Storage.Streams.IInputStream]))
        $source = $asStream.Invoke($null, @($stream))
        $buffer = New-Object System.IO.MemoryStream
        $source.CopyTo($buffer)
        $source.Dispose()
    }
    finally {
        # PowerShell can't call Dispose on Windows Runtime objects; release it directly.
        [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($stream)
    }
    $buffer.Position = 0
    $image = New-Object System.Windows.Media.Imaging.BitmapImage
    $image.BeginInit()
    $image.CacheOption = 'OnLoad'
    $image.StreamSource = $buffer
    $image.EndInit()
    $image.Freeze()
    $image
}

# The artwork, blurred, for the background of the Now Playing card. Drawn once per
# song as a small picture that gets stretched to fit. A live blur effect looked the
# same but was redrawn on every frame while scrolling, which made scrolling stutter.
function New-BlurredArtwork($Image) {
    $size = 200
    $zoom = 1.3   # drawn larger than the picture, so the blur doesn't fade out at the edges
    $art = New-Object System.Windows.Controls.Border
    $art.Width = $art.Height = $size * $zoom
    $fill = New-Object System.Windows.Media.ImageBrush $Image
    $fill.Stretch = 'UniformToFill'
    $art.Background = $fill
    $blur = New-Object System.Windows.Media.Effects.BlurEffect
    $blur.Radius = 12
    $art.Effect = $blur
    $frame = New-Object System.Windows.Controls.Canvas
    [void]$frame.Children.Add($art)
    [System.Windows.Controls.Canvas]::SetLeft($art, - $size * ($zoom - 1) / 2)
    [System.Windows.Controls.Canvas]::SetTop($art, - $size * ($zoom - 1) / 2)
    $frame.Measure((New-Object System.Windows.Size $size, $size))
    $frame.Arrange((New-Object System.Windows.Rect 0, 0, $size, $size))
    $bitmap = New-Object System.Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([System.Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($frame)
    $bitmap.Freeze()
    $bitmap
}
