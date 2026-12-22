# Draws the app's icon, "Swing": a planted orange dot with three bars swinging round it, each longer than the last.
# Writes every size in src/Pivot.App/Assets. The title bar in MainWindow.xaml draws the same shape.
Add-Type -AssemblyName System.Drawing
$assets = Join-Path $PSScriptRoot '..\src\Pivot.App\Assets' | Resolve-Path

# The mark in a 96-unit square, drawn into a square of $size at $x,$y. Small sizes get a bigger shape, so it stays readable.
function Add-Mark($g, [float]$x, [float]$y, [float]$size) {
    $state = $g.Save()
    $g.TranslateTransform($x, $y); $g.ScaleTransform($size / 96, $size / 96)
    $tile = New-Object Drawing.Drawing2D.GraphicsPath
    $d = 42
    $tile.AddArc(0, 0, $d, $d, 180, 90); $tile.AddArc(96 - $d, 0, $d, $d, 270, 90)
    $tile.AddArc(96 - $d, 96 - $d, $d, $d, 0, 90); $tile.AddArc(0, 96 - $d, $d, $d, 90, 90); $tile.CloseFigure()
    $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(0x1D, 0x22, 0x30))), $tile)
    $zoom = if ($size -le 32) { 1.14 } else { 1 }
    $g.TranslateTransform(48, 48); $g.ScaleTransform($zoom, $zoom); $g.TranslateTransform(-49.25, -46.25)
    $pen = New-Object Drawing.Pen ([Drawing.Color]::White), 12
    $pen.StartCap = $pen.EndCap = 'Round'
    $g.DrawLine($pen, 59, 68, 69, 68); $g.DrawLine($pen, 52, 51, 67, 36); $g.DrawLine($pen, 35, 44, 35, 19)
    $g.FillEllipse((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(0xF4, 0x7B, 0x30))), 23.5, 56.5, 23, 23)
    $g.Restore($state)
}

# A transparent picture with the mark centred in it, $mark pixels across.
function New-Picture([int]$w, [int]$h, [float]$mark) {
    $image = New-Object Drawing.Bitmap $w, $h, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($image)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    Add-Mark $g (($w - $mark) / 2) (($h - $mark) / 2) $mark
    $g.Dispose()
    $image
}

function Save-Png($name, $w, $h, $mark) {
    $image = New-Picture $w $h $mark
    $image.Save((Join-Path $assets $name), [Drawing.Imaging.ImageFormat]::Png); $image.Dispose()
}

Save-Png 'SplashScreen.scale-200.png' 1240 600 240
Save-Png 'LockScreenLogo.scale-200.png' 48 48 48
Save-Png 'Square150x150Logo.scale-200.png' 300 300 180
Save-Png 'Square44x44Logo.scale-200.png' 88 88 88
Save-Png 'StoreLogo.png' 50 50 50
Save-Png 'Wide310x150Logo.scale-200.png' 620 300 180
foreach ($s in 16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256) {
    foreach ($kind in '', '_altform-unplated', '_altform-lightunplated') { Save-Png "Square44x44Logo.targetsize-$s$kind.png" $s $s $s }
}

# The .ico: every size as a PNG picture, listed in a small header.
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pictures = foreach ($s in $sizes) {
    $stream = New-Object IO.MemoryStream; $image = New-Picture $s $s $s
    $image.Save($stream, [Drawing.Imaging.ImageFormat]::Png); $image.Dispose(); , $stream.ToArray()
}
$out = New-Object IO.BinaryWriter ([IO.File]::Create((Join-Path $assets 'AppIcon.ico')))
$out.Write([uint16]0); $out.Write([uint16]1); $out.Write([uint16]$sizes.Count)
$at = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $side = [byte]($sizes[$i] % 256)
    $out.Write($side); $out.Write($side); $out.Write([uint16]0); $out.Write([uint16]1); $out.Write([uint16]32)
    $out.Write([uint32]$pictures[$i].Length); $out.Write([uint32]$at); $at += $pictures[$i].Length
}
foreach ($p in $pictures) { $out.Write([byte[]]$p) }
$out.Close()
