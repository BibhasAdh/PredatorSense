# Generates src/PredatorSense.App/app.ico (multi-size, PNG-compressed entries).
# Same fan design as the tray icon. Re-run only if you want to change the artwork.
param([string]$Out = (Join-Path $PSScriptRoot '..\src\PredatorSense.App\app.ico'))

Add-Type -AssemblyName System.Drawing

function New-IconPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 32.0
    $bg = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(20, 22, 28))
    $accent = [System.Drawing.Color]::FromArgb(0, 200, 255)
    $g.FillEllipse($bg, 1 * $s, 1 * $s, 30 * $s, 30 * $s)
    $pen = New-Object System.Drawing.Pen $accent, ([Math]::Max(1.0, 2.5 * $s))
    $g.DrawEllipse($pen, 2 * $s, 2 * $s, 28 * $s, 28 * $s)
    $blade = New-Object System.Drawing.SolidBrush $accent
    for ($i = 0; $i -lt 3; $i++) {
        $state = $g.Save()
        $g.TranslateTransform(16 * $s, 16 * $s)
        $g.RotateTransform($i * 120)
        $g.FillPie($blade, -11 * $s, -11 * $s, 22 * $s, 22 * $s, 0, 50)
        $g.Restore($state)
    }
    $g.FillEllipse($bg, 12 * $s, 12 * $s, 8 * $s, 8 * $s)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return ,$ms.ToArray()
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$images = foreach ($sz in $sizes) { ,(New-IconPng $sz) }

$fs = [System.IO.File]::Create((Resolve-Path -LiteralPath (Split-Path $Out) | Join-Path -ChildPath (Split-Path $Out -Leaf)))
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $len = $images[$i].Length
    $w.Write([byte]($sz % 256)); $w.Write([byte]($sz % 256))   # 256 is stored as 0
    $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32)
    $w.Write([UInt32]$len); $w.Write([UInt32]$offset)
    $offset += $len
}
foreach ($img in $images) { $w.Write($img) }
$w.Close()
Write-Host "Wrote $Out"
