Add-Type -AssemblyName System.Drawing

$dir = "E:\Unity\Project\2D ACT Demo\Assets\Screenshots"
$o = [System.Drawing.Bitmap]::FromFile("$dir\_raw_Idle.png")
$n = [System.Drawing.Bitmap]::FromFile("$dir\_sheet_Idle_mage049.png")

# frame 0 = top-left, crop head/shoulder region
$sx = 150; $sy = 110; $sw = 190; $sh = 170
$zoom = 3
$cw = $sw * $zoom; $ch = $sh * $zoom
$pad = 10
$W = $cw * 2 + $pad * 3
$H = $ch + $pad * 2 + 26

$bmp = New-Object System.Drawing.Bitmap($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
$g.Clear([System.Drawing.Color]::FromArgb(255, 30, 32, 36))

$font = New-Object System.Drawing.Font("Consolas", 11, [System.Drawing.FontStyle]::Bold)
$br = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 255, 200, 90))
$g.DrawString("BEFORE head 90px", $font, $br, $pad, 4)
$g.DrawString("AFTER  head 44px", $font, $br, $cw + $pad * 2, 4)

$src = New-Object System.Drawing.Rectangle($sx, $sy, $sw, $sh)
$d1 = New-Object System.Drawing.Rectangle($pad, 26, $cw, $ch)
$d2 = New-Object System.Drawing.Rectangle(($cw + $pad * 2), 26, $cw, $ch)
$g.DrawImage($o, $d1, $src, [System.Drawing.GraphicsUnit]::Pixel)
$g.DrawImage($n, $d2, $src, [System.Drawing.GraphicsUnit]::Pixel)

$g.Dispose()
$out = "E:\Unity\Project\2D ACT Demo\Demo\out\_zoom_idle_mage049.png"
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose(); $o.Dispose(); $n.Dispose()
Write-Output "saved $out"
