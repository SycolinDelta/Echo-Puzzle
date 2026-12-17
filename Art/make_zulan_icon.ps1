Add-Type -AssemblyName System.Drawing

$OUT_DIR = "C:\Users\xu\Desktop\University\Echo Puzzle\Art"
if (-not (Test-Path -LiteralPath $OUT_DIR)) { New-Item -ItemType Directory -Path $OUT_DIR | Out-Null }

$S    = 2
$SIZE = 512 * $S

$cBlack  = [System.Drawing.Color]::FromArgb(255, 27, 28, 30)
$cSilver = [System.Drawing.Color]::FromArgb(255, 201, 205, 212)
$cBlue   = [System.Drawing.Color]::FromArgb(255, 31, 158, 255)

function P([double]$x, [double]$y, [double]$s) {
    return [System.Drawing.PointF]::new([single]($x * $s), [single]($y * $s))
}

function QuadPoints($p0, $c, $p1, [int]$n, [double]$s) {
    $list = New-Object System.Collections.Generic.List[System.Drawing.PointF]
    for ($i = 0; $i -le $n; $i++) {
        $t = $i / $n
        $u = 1 - $t
        $x = $u * $u * $p0[0] + 2 * $u * $t * $c[0] + $t * $t * $p1[0]
        $y = $u * $u * $p0[1] + 2 * $u * $t * $c[1] + $t * $t * $p1[1]
        $list.Add((P $x $y $s))
    }
    return $list
}

function CubicPoints($p0, $c1, $c2, $p1, [int]$n, [double]$s) {
    $list = New-Object System.Collections.Generic.List[System.Drawing.PointF]
    for ($i = 0; $i -le $n; $i++) {
        $t = $i / $n
        $u = 1 - $t
        $x = $u*$u*$u*$p0[0] + 3*$u*$u*$t*$c1[0] + 3*$u*$t*$t*$c2[0] + $t*$t*$t*$p1[0]
        $y = $u*$u*$u*$p0[1] + 3*$u*$u*$t*$c1[1] + 3*$u*$t*$t*$c2[1] + $t*$t*$t*$p1[1]
        $list.Add((P $x $y $s))
    }
    return $list
}

$tl   = @(96.0, 100.0)
$tr   = @(416.0, 100.0)
$apex = @(256.0, 56.0)
$tip  = @(256.0, 456.0)

$outer = New-Object System.Collections.Generic.List[System.Drawing.PointF]
$outer.AddRange([System.Drawing.PointF[]](QuadPoints $tl @(176.0, 140.0) $apex 80 $S))
$outer.AddRange([System.Drawing.PointF[]](QuadPoints $apex @(336.0, 140.0) $tr 80 $S))
$outer.AddRange([System.Drawing.PointF[]](CubicPoints $tr @(424.0, 210.0) @(356.0, 378.0) $tip 160 $S))
$outer.AddRange([System.Drawing.PointF[]](CubicPoints $tip @(156.0, 378.0) @(88.0, 210.0) $tl 160 $S))

$cx = 256.0; $cy = 256.0; $kx = 0.865; $ky = 0.90
$inner = New-Object System.Collections.Generic.List[System.Drawing.PointF]
foreach ($pt in $outer) {
    $inner.Add([System.Drawing.PointF]::new([single]($cx * $S + ($pt.X - $cx * $S) * $kx), [single]($cy * $S + ($pt.Y - $cy * $S) * $ky)))
}

$innerTop = 1e9; $innerBottom = -1e9
foreach ($pt in $inner) {
    if ([Math]::Abs($pt.X - $cx * $S) -le 3 * $S) {
        if ($pt.Y -lt $innerTop) { $innerTop = $pt.Y }
        if ($pt.Y -gt $innerBottom) { $innerBottom = $pt.Y }
    }
}

$ringCx = 256.0 * $S
$ringCy = 248.0 * $S
$ringR  = 74.0 * $S
$ringW  = 22.0 * $S
$barW   = 22.0 * $S

$bmp = New-Object System.Drawing.Bitmap $SIZE, $SIZE, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode     = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.PixelOffsetMode   = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
$g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
$g.Clear([System.Drawing.Color]::Transparent)

$path = New-Object System.Drawing.Drawing2D.GraphicsPath
$path.AddPolygon($outer.ToArray())
$bSilver = New-Object System.Drawing.SolidBrush $cSilver
$g.FillPath($bSilver, $path)

$path2 = New-Object System.Drawing.Drawing2D.GraphicsPath
$path2.AddPolygon($inner.ToArray())
$bBlack = New-Object System.Drawing.SolidBrush $cBlack
$g.FillPath($bBlack, $path2)

$bBlue = New-Object System.Drawing.SolidBrush $cBlue

$g.SetClip($path2)

$g.FillEllipse($bBlue, [single]($ringCx - $ringR), [single]($ringCy - $ringR), [single]($ringR * 2), [single]($ringR * 2))
$holeR = $ringR - $ringW
$g.FillEllipse($bBlack, [single]($ringCx - $holeR), [single]($ringCy - $holeR), [single]($holeR * 2), [single]($holeR * 2))

$barX = $ringCx - $barW / 2
$topFrom = $ringCy - $ringR
$topTo   = $innerTop + 8 * $S
if ($topTo -lt $topFrom) {
    $g.FillRectangle($bBlue, [single]$barX, [single]$topTo, [single]$barW, [single]($topFrom - $topTo))
}

$botFrom = $ringCy + $ringR
$botTo   = $innerBottom - 8 * $S
if ($botTo -gt $botFrom) {
    $g.FillRectangle($bBlue, [single]$barX, [single]$botFrom, [single]$barW, [single]($botTo - $botFrom))
}

$g.ResetClip()

$g.Dispose()

$bmp.Save((Join-Path $OUT_DIR "BossZulanIcon_1024.png"), [System.Drawing.Imaging.ImageFormat]::Png)

$small = New-Object System.Drawing.Bitmap 512, 512, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g2 = [System.Drawing.Graphics]::FromImage($small)
$g2.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$g2.PixelOffsetMode   = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
$g2.CompositingMode   = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
$g2.Clear([System.Drawing.Color]::Transparent)
$g2.DrawImage($bmp, (New-Object System.Drawing.Rectangle 0, 0, 512, 512))
$g2.Dispose()
$small.Save((Join-Path $OUT_DIR "BossZulanIcon_512.png"), [System.Drawing.Imaging.ImageFormat]::Png)
$small.Dispose()
$bmp.Dispose()

"innerTop=$innerTop innerBottom=$innerBottom"
Get-ChildItem -LiteralPath $OUT_DIR -Filter *.png | ForEach-Object { "{0} {1} bytes" -f $_.Name, $_.Length }
