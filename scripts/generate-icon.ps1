<#
.SYNOPSIS
    Generates custom EnvStackUI application icons (appicon.png and multi-size icon.ico)
    using a server-stack symbol on a GitHub Dark rounded square without external logo assets.
#>
param(
    [string]$OutputDir = (Join-Path $PSScriptRoot '..\src\EnvStackUI.App\Assets')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

function New-RoundedRectPath {
    param(
        [float]$X,
        [float]$Y,
        [float]$Width,
        [float]$Height,
        [float]$Radius
    )
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [float]([Math]::Max(1.0, $Radius * 2.0))
    if ($d -gt $Width) { $d = $Width }
    if ($d -gt $Height) { $d = $Height }
    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc([float]($X + $Width - $d), $Y, $d, $d, 270, 90)
    $path.AddArc([float]($X + $Width - $d), [float]($Y + $Height - $d), $d, $d, 0, 90)
    $path.AddArc($X, [float]($Y + $Height - $d), $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-EnvStackBitmap {
    param([int]$Size)

    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [float]$Size
    $pad = [float]([Math]::Max(1.0, $s * 0.045))
    $rectSize = [float]($s - ($pad * 2.0))
    $radius = [float]($s * 0.22)

    # GitHub Dark rounded tile (#161b22 -> #0d1117)
    $pt1 = New-Object System.Drawing.PointF($pad, $pad)
    $pt2 = New-Object System.Drawing.PointF([float]($pad + $rectSize), [float]($pad + $rectSize))
    $cTop = [System.Drawing.Color]::FromArgb(255, 22, 27, 34)
    $cBot = [System.Drawing.Color]::FromArgb(255, 13, 17, 23)

    $bgPath = New-RoundedRectPath -X $pad -Y $pad -Width $rectSize -Height $rectSize -Radius $radius
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($pt1, $pt2, $cTop, $cBot)
    $g.FillPath($bgBrush, $bgPath)

    # Subtle ambient glow (GitHub Blue #58a6ff)
    $glowPath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $glowPath.AddEllipse($pad, $pad, [float]($rectSize * 0.9), [float]($rectSize * 0.9))
    $glowBrush = New-Object System.Drawing.Drawing2D.PathGradientBrush($glowPath)
    $glowBrush.CenterColor = [System.Drawing.Color]::FromArgb(52, 88, 166, 255)
    $glowBrush.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 88, 166, 255))
    $g.SetClip($bgPath)
    $g.FillPath($glowBrush, $glowPath)
    $g.ResetClip()

    # Crisp GitHub Dark border (#30363d)
    $borderWidth = [float]([Math]::Max(1.0, $s * 0.032))
    $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 48, 54, 61), $borderWidth)
    $g.DrawPath($borderPen, $bgPath)

    # Hugeicons server-stack-02 inspired dual-tier stack glyph
    $stroke = [float]([Math]::Max(1.3, $s * 0.058))
    $bluePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 88, 166, 255), $stroke)
    $bluePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $bluePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $bluePen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

    $layerFill = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(36, 88, 166, 255))
    $greenBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 63, 185, 80))
    $purpleBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 188, 140, 255))
    $linePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(210, 139, 148, 158), [float]([Math]::Max(1.1, $stroke * 0.85)))
    $linePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $linePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round

    $boxX = [float]($s * 0.21)
    $boxW = [float]($s * 0.58)
    $boxH = [float]($s * 0.19)
    $boxR = [float]([Math]::Max(1.8, $s * 0.055))

    # Top server node
    $y1 = [float]($s * 0.22)
    $p1 = New-RoundedRectPath -X $boxX -Y $y1 -Width $boxW -Height $boxH -Radius $boxR
    $g.FillPath($layerFill, $p1)
    $g.DrawPath($bluePen, $p1)

    # Bottom server node
    $y2 = [float]($s * 0.48)
    $p2 = New-RoundedRectPath -X $boxX -Y $y2 -Width $boxW -Height $boxH -Radius $boxR
    $g.FillPath($layerFill, $p2)
    $g.DrawPath($bluePen, $p2)

    # Active LED status dots (GitHub Green & Purple)
    $dotR = [float]([Math]::Max(1.3, $s * 0.036))
    $dotX1 = [float]($boxX + ($boxW * 0.16))
    $dotX2 = [float]($boxX + ($boxW * 0.31))
    $g.FillEllipse($greenBrush, [float]($dotX1 - $dotR), [float]($y1 + ($boxH * 0.5) - $dotR), [float]($dotR * 2.0), [float]($dotR * 2.0))
    $g.FillEllipse($greenBrush, [float]($dotX1 - $dotR), [float]($y2 + ($boxH * 0.5) - $dotR), [float]($dotR * 2.0), [float]($dotR * 2.0))

    if ($Size -ge 24) {
        $g.FillEllipse($purpleBrush, [float]($dotX2 - $dotR), [float]($y1 + ($boxH * 0.5) - $dotR), [float]($dotR * 2.0), [float]($dotR * 2.0))
        $g.FillEllipse($purpleBrush, [float]($dotX2 - $dotR), [float]($y2 + ($boxH * 0.5) - $dotR), [float]($dotR * 2.0), [float]($dotR * 2.0))
    }

    # Base stand stem + horizontal bus bar
    $cx = [float]($s * 0.50)
    $busY = [float]($s * 0.78)
    $g.DrawLine($bluePen, $cx, [float]($y2 + $boxH), $cx, $busY)
    $g.DrawLine($linePen, [float]($s * 0.28), $busY, [float]($s * 0.72), $busY)

    # Center green bus node
    $nodeR = [float]([Math]::Max(1.5, $s * 0.044))
    $g.FillEllipse($greenBrush, [float]($cx - $nodeR), [float]($busY - $nodeR), [float]($nodeR * 2.0), [float]($nodeR * 2.0))

    $p2.Dispose()
    $p1.Dispose()
    $linePen.Dispose()
    $purpleBrush.Dispose()
    $greenBrush.Dispose()
    $layerFill.Dispose()
    $bluePen.Dispose()
    $borderPen.Dispose()
    $glowBrush.Dispose()
    $glowPath.Dispose()
    $bgBrush.Dispose()
    $bgPath.Dispose()
    $g.Dispose()

    return $bmp
}

function Write-MultiSizeIco {
    param(
        [string]$IcoPath,
        [int[]]$Sizes
    )

    $pngBuffers = New-Object System.Collections.ArrayList
    foreach ($sz in $Sizes) {
        $bmp = New-EnvStackBitmap -Size $sz
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        [void]$pngBuffers.Add(@($sz, $ms.ToArray()))
        $ms.Dispose()
        $bmp.Dispose()
    }

    $fs = [System.IO.File]::Open($IcoPath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
    $bw = New-Object System.IO.BinaryWriter($fs)

    $bw.Write([UInt16]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]$pngBuffers.Count)

    $offset = 6 + (16 * $pngBuffers.Count)
    foreach ($entry in $pngBuffers) {
        $sz = [int]$entry[0]
        $bytes = [byte[]]$entry[1]
        $dim = if ($sz -ge 256) { [byte]0 } else { [byte]$sz }
        $bw.Write($dim)
        $bw.Write($dim)
        $bw.Write([byte]0)
        $bw.Write([byte]0)
        $bw.Write([UInt16]1)
        $bw.Write([UInt16]32)
        $bw.Write([UInt32]$bytes.Length)
        $bw.Write([UInt32]$offset)
        $offset += $bytes.Length
    }

    foreach ($entry in $pngBuffers) {
        $bytes = [byte[]]$entry[1]
        $bw.Write($bytes)
    }

    $bw.Flush()
    $bw.Dispose()
    $fs.Dispose()
}

if (-not (Test-Path $OutputDir)) {
    New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
}

$resolvedOut = (Resolve-Path $OutputDir).Path
$pngPath = Join-Path $resolvedOut 'appicon.png'
$icoPath = Join-Path $resolvedOut 'icon.ico'

$mainBmp = New-EnvStackBitmap -Size 256
$mainBmp.Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)
$mainBmp.Dispose()

Write-MultiSizeIco -IcoPath $icoPath -Sizes @(16, 24, 32, 48, 64, 128, 256)

Write-Host "Generated PNG: $pngPath"
Write-Host "Generated ICO: $icoPath"
