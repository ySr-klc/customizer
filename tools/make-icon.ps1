# Draws the Customizer icon (same design as UI/AppIcon.cs) and writes a multi-size .ico file.
param([string]$Out = "$PSScriptRoot\..\src\Customizer\customizer.ico")
Add-Type -AssemblyName System.Drawing

function Draw-Icon([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 32.0
    $blue = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(37, 99, 235))
    $g.FillEllipse($blue, 1 * $s, 1 * $s, 30 * $s, 30 * $s)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), ([Math]::Max(1.5, 2.6 * $s))
    $g.DrawEllipse($pen, 9 * $s, 9 * $s, 14 * $s, 14 * $s)
    $g.DrawLine($pen, 16 * $s, 4 * $s, 16 * $s, 10 * $s)
    $g.DrawLine($pen, 16 * $s, 22 * $s, 16 * $s, 28 * $s)
    $g.DrawLine($pen, 4 * $s, 16 * $s, 10 * $s, 16 * $s)
    $g.DrawLine($pen, 22 * $s, 16 * $s, 28 * $s, 16 * $s)
    $dot = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(250, 204, 21))
    $g.FillEllipse($dot, 13.5 * $s, 13.5 * $s, 5 * $s, 5 * $s)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return ,$ms.ToArray()
}

$sizes = 16, 24, 32, 48, 64, 256
$images = foreach ($sz in $sizes) { ,(Draw-Icon $sz) }
$fs = [System.IO.File]::Create((Resolve-Path -LiteralPath (Split-Path $Out)).Path + "\" + (Split-Path $Out -Leaf))
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $len = $images[$i].Length
    $dim = if ($sz -ge 256) { 0 } else { $sz }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$len); $w.Write([UInt32]$offset)
    $offset += $len
}
foreach ($img in $images) { $w.Write($img) }
$w.Close()
Write-Output "Wrote $Out"
