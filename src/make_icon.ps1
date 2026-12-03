# Draws the TN monogram (cut variant) into src\app.ico for the app icon
Add-Type -AssemblyName System.Drawing
$sizes = 16, 24, 32, 48, 64, 128, 256
$fam = 'Bahnschrift SemiBold SemiConden'
try { $null = New-Object System.Drawing.FontFamily($fam) } catch { $fam = 'Segoe UI Semibold' }
$pngs = @()
foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.Clear([System.Drawing.Color]::Transparent)
    $tile = [System.Drawing.Color]::FromArgb(28, 31, 36); $ink = [System.Drawing.Color]::FromArgb(236, 238, 241)
    $r = [Math]::Max(2, $s * 0.16); $d = $r * 2
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.AddArc(0, 0, $d, $d, 180, 90); $p.AddArc($s - $d - 0.01, 0, $d, $d, 270, 90)
    $p.AddArc($s - $d - 0.01, $s - $d - 0.01, $d, $d, 0, 90); $p.AddArc(0, $s - $d - 0.01, $d, $d, 90, 90); $p.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush($tile)), $p)
    $t = New-Object System.Drawing.Drawing2D.GraphicsPath
    $t.AddString('TN', (New-Object System.Drawing.FontFamily($fam)), 0, [single]($s * 0.62), (New-Object System.Drawing.PointF(0, 0)), [System.Drawing.StringFormat]::GenericTypographic)
    $b = $t.GetBounds(); $m = New-Object System.Drawing.Drawing2D.Matrix
    $m.Translate([single](($s - $b.Width) / 2 - $b.X), [single](($s - $b.Height) / 2 - $b.Y)); $t.Transform($m)
    $g.FillPath((New-Object System.Drawing.SolidBrush($ink)), $t)
    if ($s -ge 24) {
        $pen = New-Object System.Drawing.Pen($tile, [single]([Math]::Max(1.2, $s * 0.05)))
        $g.DrawLine($pen, [single]($s * 0.06), [single]($s * 0.94), [single]($s * 0.94), [single]($s * 0.06))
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
[System.IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'app.ico'), $out.ToArray())
