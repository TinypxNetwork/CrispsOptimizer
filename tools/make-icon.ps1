# Generates the app icon (Assets\AppIcon.ico + AppIcon.png) with GDI+.
# ASCII-only on purpose: Windows PowerShell 5.1 reads BOM-less scripts as ANSI.
param(
    [string]$OutDir = (Join-Path $PSScriptRoot '..\src\CrispsOptimizer\Assets')
)

Add-Type -AssemblyName System.Drawing
$OutDir = [IO.Path]::GetFullPath($OutDir)
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

function New-RoundedRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [single]$size
    $pad = $s * 0.04
    $side = $s - 2 * $pad

    # Warm "crispy" tile: amber to deep orange, top-left to bottom-right.
    $tile = New-RoundedRect $pad $pad $side $side ($s * 0.22)
    $rect = New-Object System.Drawing.RectangleF($pad, $pad, $side, $side)
    $c1 = [System.Drawing.Color]::FromArgb(255, 255, 196, 61)
    $c2 = [System.Drawing.Color]::FromArgb(255, 240, 110, 20)
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, $c1, $c2, 50.0)
    $g.FillPath($brush, $tile)

    # Soft top highlight for a little depth (skipped at tiny sizes where it only adds blur).
    if ($size -ge 48) {
        $g.SetClip($tile)
        $hl = New-Object System.Drawing.RectangleF($pad, ($pad - $side * 0.55), $side, $side)
        $hlBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(36, 255, 255, 255))
        $g.FillEllipse($hlBrush, $hl)
        $g.ResetClip()
        $hlBrush.Dispose()
    }

    # Lightning bolt, white, defined on a 0..1 grid.
    $pts = @(
        @(0.575, 0.150), @(0.265, 0.545), @(0.465, 0.545), @(0.405, 0.850),
        @(0.735, 0.430), @(0.525, 0.430), @(0.630, 0.150)
    ) | ForEach-Object { New-Object System.Drawing.PointF(($_[0] * $s), ($_[1] * $s)) }
    $bolt = New-Object System.Drawing.Drawing2D.GraphicsPath
    $bolt.AddPolygon([System.Drawing.PointF[]]$pts)

    if ($size -ge 48) {
        $shadow = $bolt.Clone()
        $m = New-Object System.Drawing.Drawing2D.Matrix
        $m.Translate(0, ($s * 0.018))
        $shadow.Transform($m)
        $shBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(50, 120, 40, 0))
        $g.FillPath($shBrush, $shadow)
        $shBrush.Dispose(); $shadow.Dispose(); $m.Dispose()
    }

    $white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 255, 255, 255))
    $g.FillPath($white, $bolt)
    # Round the bolt's corners slightly with a same-colour outline.
    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, ($s * 0.03))
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $g.DrawPath($pen, $bolt)

    $pen.Dispose(); $white.Dispose(); $bolt.Dispose(); $brush.Dispose(); $tile.Dispose(); $g.Dispose()
    return $bmp
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = foreach ($size in $sizes) {
    $bmp = New-IconBitmap $size
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($size -eq 256) { $bmp.Save((Join-Path $OutDir 'AppIcon.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
    [pscustomobject]@{ Size = $size; Bytes = $ms.ToArray() }
}

# ICO container with PNG-compressed entries (supported since Windows Vista).
$icoPath = Join-Path $OutDir 'AppIcon.ico'
$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($img in $images) {
    $dim = if ($img.Size -ge 256) { 0 } else { $img.Size }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$img.Bytes.Length); $bw.Write([uint32]$offset)
    $offset += $img.Bytes.Length
}
foreach ($img in $images) { $bw.Write($img.Bytes) }
$bw.Dispose(); $fs.Dispose()

"wrote $icoPath ($((Get-Item $icoPath).Length) bytes) and AppIcon.png"
