$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$assetsDir = Join-Path $root 'assets'
New-Item -ItemType Directory -Path $assetsDir -Force | Out-Null
$icoPath = Join-Path $assetsDir 'app.ico'
$previewPath = Join-Path $assetsDir 'app-icon-preview.png'

Add-Type -AssemblyName System.Drawing

function New-AntigravityArchPath([float]$cx, [float]$topY, [float]$baseY, [float]$halfSpan, [float]$innerPeakY, [float]$legWidth) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $h = $baseY - $topY
    $leftFootOuter  = New-Object System.Drawing.PointF(($cx - $halfSpan), $baseY)
    $leftFootInner  = New-Object System.Drawing.PointF(($cx - $halfSpan + $legWidth), $baseY)
    $rightFootInner = New-Object System.Drawing.PointF(($cx + $halfSpan - $legWidth), $baseY)
    $rightFootOuter = New-Object System.Drawing.PointF(($cx + $halfSpan), $baseY)
    $peak           = New-Object System.Drawing.PointF($cx, $topY)
    $innerPeak      = New-Object System.Drawing.PointF($cx, $innerPeakY)

    $path.AddBezier(
        $leftFootOuter,
        (New-Object System.Drawing.PointF(($cx - $halfSpan * 0.72), ($baseY - $h * 0.34))),
        (New-Object System.Drawing.PointF(($cx - $halfSpan * 0.42), $topY)),
        $peak
    )
    $path.AddBezier(
        $peak,
        (New-Object System.Drawing.PointF(($cx + $halfSpan * 0.42), $topY)),
        (New-Object System.Drawing.PointF(($cx + $halfSpan * 0.72), ($baseY - $h * 0.34))),
        $rightFootOuter
    )
    $path.AddLine($rightFootOuter, $rightFootInner)
    $path.AddBezier(
        $rightFootInner,
        (New-Object System.Drawing.PointF(($cx + $halfSpan * 0.46), ($innerPeakY + ($baseY - $innerPeakY) * 0.38))),
        (New-Object System.Drawing.PointF(($cx + $halfSpan * 0.24), $innerPeakY)),
        $innerPeak
    )
    $path.AddBezier(
        $innerPeak,
        (New-Object System.Drawing.PointF(($cx - $halfSpan * 0.24), $innerPeakY)),
        (New-Object System.Drawing.PointF(($cx - $halfSpan * 0.46), ($innerPeakY + ($baseY - $innerPeakY) * 0.38))),
        $leftFootInner
    )
    $path.CloseFigure()
    return $path
}

function Draw-SwitcherIcon([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [float]$size

    # Full-bleed borderless dual-arch (transparent background, just like Antigravity's own icon!)
    # Secondary cool blue-slate echo arch behind (represents multi-account switching)
    $backArch = New-AntigravityArchPath ($s * 0.37) ($s * 0.04) ($s * 0.85) ($s * 0.33) ($s * 0.46) ($s * 0.115)
    $backBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(115, 100, 149, 237))
    $g.FillPath($backBrush, $backArch)

    # Primary large sculpted Antigravity-inspired rainbow "A" arch
    $frontArch = New-AntigravityArchPath ($s * 0.50) ($s * 0.09) ($s * 0.93) ($s * 0.41) ($s * 0.52) ($s * 0.14)

    $archBounds = New-Object System.Drawing.RectangleF(($s * 0.08), ($s * 0.08), ($s * 0.84), ($s * 0.86))
    $baseBlue = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $archBounds,
        [System.Drawing.Color]::FromArgb(255, 56, 189, 248),
        [System.Drawing.Color]::FromArgb(255, 37, 99, 235),
        90
    )
    $g.FillPath($baseBlue, $frontArch)

    # Clip rainbow gradients cleanly inside the front arch
    $state = $g.Save()
    $g.SetClip($frontArch)

    # Left-top emerald/green glow
    $greenPath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $greenPath.AddEllipse(($s * 0.06), ($s * 0.00), ($s * 0.60), ($s * 0.60))
    $greenBrush = New-Object System.Drawing.Drawing2D.PathGradientBrush($greenPath)
    $greenBrush.CenterColor = [System.Drawing.Color]::FromArgb(245, 52, 211, 153)
    $greenBrush.SurroundColors = [System.Drawing.Color[]]@([System.Drawing.Color]::FromArgb(0, 52, 211, 153))
    $g.FillPath($greenBrush, $greenPath)

    # Crest warm gold highlight
    $yellowPath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $yellowPath.AddEllipse(($s * 0.22), ($s * -0.02), ($s * 0.48), ($s * 0.38))
    $yellowBrush = New-Object System.Drawing.Drawing2D.PathGradientBrush($yellowPath)
    $yellowBrush.CenterColor = [System.Drawing.Color]::FromArgb(250, 251, 191, 36)
    $yellowBrush.SurroundColors = [System.Drawing.Color[]]@([System.Drawing.Color]::FromArgb(0, 251, 191, 36))
    $g.FillPath($yellowBrush, $yellowPath)

    # Right-top orange/red accent
    $redPath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $redPath.AddEllipse(($s * 0.39), ($s * 0.00), ($s * 0.52), ($s * 0.50))
    $redBrush = New-Object System.Drawing.Drawing2D.PathGradientBrush($redPath)
    $redBrush.CenterColor = [System.Drawing.Color]::FromArgb(245, 249, 115, 22)
    $redBrush.SurroundColors = [System.Drawing.Color[]]@([System.Drawing.Color]::FromArgb(0, 239, 68, 68))
    $g.FillPath($redBrush, $redPath)

    # Deep right-side red tint
    $red2Path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $red2Path.AddEllipse(($s * 0.50), ($s * 0.14), ($s * 0.42), ($s * 0.42))
    $red2Brush = New-Object System.Drawing.Drawing2D.PathGradientBrush($red2Path)
    $red2Brush.CenterColor = [System.Drawing.Color]::FromArgb(225, 239, 68, 68)
    $red2Brush.SurroundColors = [System.Drawing.Color[]]@([System.Drawing.Color]::FromArgb(0, 239, 68, 68))
    $g.FillPath($red2Brush, $red2Path)

    $g.Restore($state)

    # Crisp dark-navy circular swap badge with subtle white halo (readable on ALL desktop wallpapers!)
    $bx = $s * 0.61
    $by = $s * 0.61
    $bs = $s * 0.35
    $badgeBg = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 15, 23, 42))
    $badgeHalo = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(245, 248, 250, 252), [Math]::Max(1.3, $s * 0.032))
    $g.FillEllipse($badgeBg, $bx, $by, $bs, $bs)
    $g.DrawEllipse($badgeHalo, $bx, $by, $bs, $bs)

    # Crisp white dual swap arrows inside badge
    $arrowPen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, [Math]::Max(1.3, $s * 0.034))
    $arrowPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $arrowPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $arrowPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $ax1 = $bx + $bs * 0.24
    $ax2 = $bx + $bs * 0.76
    $ay1 = $by + $bs * 0.37
    $ay2 = $by + $bs * 0.63
    $ah  = $bs * 0.14
    $g.DrawLine($arrowPen, $ax1, $ay1, $ax2, $ay1)
    $g.DrawLine($arrowPen, ($ax2 - $ah), ($ay1 - $ah), $ax2, $ay1)
    $g.DrawLine($arrowPen, $ax2, $ay2, $ax1, $ay2)
    $g.DrawLine($arrowPen, ($ax1 + $ah), ($ay2 + $ah), $ax1, $ay2)

    $arrowPen.Dispose()
    $badgeHalo.Dispose()
    $badgeBg.Dispose()
    $red2Brush.Dispose(); $red2Path.Dispose()
    $redBrush.Dispose(); $redPath.Dispose()
    $yellowBrush.Dispose(); $yellowPath.Dispose()
    $greenBrush.Dispose(); $greenPath.Dispose()
    $baseBlue.Dispose()
    $frontArch.Dispose()
    $backBrush.Dispose(); $backArch.Dispose()
    $g.Dispose()
    return $bmp
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$frames = @()
foreach ($sz in $sizes) {
    $bmp = Draw-SwitcherIcon $sz
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bytes = $ms.ToArray()
    $ms.Dispose()
    if ($sz -eq 256) {
        $bmp.Save($previewPath, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    $bmp.Dispose()
    $frames += [pscustomobject]@{ Size = $sz; Bytes = $bytes }
}

$fs = New-Object System.IO.FileStream($icoPath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$frames.Count)

$offset = 6 + (16 * $frames.Count)
foreach ($f in $frames) {
    $dim = if ($f.Size -ge 256) { [byte]0 } else { [byte]$f.Size }
    $bw.Write($dim)
    $bw.Write($dim)
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]$f.Bytes.Length)
    $bw.Write([uint32]$offset)
    $offset += $f.Bytes.Length
}
foreach ($f in $frames) {
    $bw.Write($f.Bytes)
}
$bw.Flush()
$bw.Dispose()
$fs.Dispose()

Write-Host "Generated ICO: $icoPath ($((Get-Item -LiteralPath $icoPath).Length) bytes)"
