# Draws the TEXTtoSQL Admin logo into src\admin.ico: a white database with a speech-bubble tail on an orange tile
# (the same drawing as Logo.Draw in Admin.cs, which paints it in the window)
Add-Type -AssemblyName System.Drawing
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$orange = [System.Drawing.Color]::FromArgb(251, 123, 36); $edge = [System.Drawing.Color]::FromArgb(222, 96, 16); $white = [System.Drawing.Color]::White
$pngs = @()
foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.Clear([System.Drawing.Color]::Transparent)
    # tile
    $r = [Math]::Max(2, $s * 0.18); $d = $r * 2
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.AddArc(0, 0, $d, $d, 180, 90); $p.AddArc($s - $d - 0.01, 0, $d, $d, 270, 90)
    $p.AddArc($s - $d - 0.01, $s - $d - 0.01, $d, $d, 0, 90); $p.AddArc(0, $s - $d - 0.01, $d, $d, 90, 90); $p.CloseFigure()
    $g.FillPath((New-Object System.Drawing.Drawing2D.LinearGradientBrush((New-Object System.Drawing.PointF(0, 0)), (New-Object System.Drawing.PointF(0, $s)), $orange, $edge)), $p)
    # database: larger and without the tail at small sizes, so it stays clear
    $small = $s -lt 24
    $w = $s * $(if ($small) { 0.62 } else { 0.52 }); $h = $s * $(if ($small) { 0.66 } else { 0.56 })
    $cx = ($s - $w) / 2; $cy = $s * $(if ($small) { 0.17 } else { 0.18 }); $eh = $h * 0.26
    $wb = New-Object System.Drawing.SolidBrush($white)
    $g.FillRectangle($wb, [single]$cx, [single]($cy + $eh / 2), [single]$w, [single]($h - $eh))
    $g.FillEllipse($wb, [single]$cx, [single]($cy + $h - $eh), [single]$w, [single]$eh)
    $g.FillEllipse($wb, [single]$cx, [single]$cy, [single]$w, [single]$eh)
    $pen = New-Object System.Drawing.Pen($orange, [single]([Math]::Max(1, $s * 0.035)))
    $g.DrawArc($pen, [single]$cx, [single]($cy + $h * 0.30), [single]$w, [single]$eh, 0, 180)
    if (-not $small) {
        $g.DrawArc($pen, [single]$cx, [single]($cy + $h * 0.55), [single]$w, [single]$eh, 0, 180)
        $g.FillPolygon($wb, @(
            (New-Object System.Drawing.PointF([single]($cx + $w * 0.62), [single]($cy + $h - $eh * 0.2))),
            (New-Object System.Drawing.PointF([single]($cx + $w * 0.95), [single]($s * 0.90))),
            (New-Object System.Drawing.PointF([single]($cx + $w * 0.92), [single]($cy + $h - $eh * 0.5)))))
    }
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream; $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $pngs += , $ms.ToArray(); $bmp.Dispose()
}
$out = New-Object System.IO.MemoryStream; $w = New-Object System.IO.BinaryWriter($out)
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $dim = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset); $offset += $pngs[$i].Length
}
foreach ($png in $pngs) { $w.Write($png) }
[System.IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'admin.ico'), $out.ToArray())
