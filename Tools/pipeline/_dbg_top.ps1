Add-Type -AssemblyName System.Drawing

$src = "E:\Unity\Project\2D ACT Demo\Assets\Screenshots\_sheet_idle_orig.png"
$out = "E:\Unity\Project\2D ACT Demo\Assets\Screenshots\_dbg_top_orig.png"

$img = [System.Drawing.Bitmap]::FromFile($src)
$sx = 175; $sy = 120; $sw = 140; $sh = 110
$zoom = 5

$W = $sw * $zoom; $H = $sh * $zoom
$bmp = New-Object System.Drawing.Bitmap($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$g.Clear([System.Drawing.Color]::White)

$dest = New-Object System.Drawing.Rectangle(0, 0, $W, $H)
$sr   = New-Object System.Drawing.Rectangle($sx, $sy, $sw, $sh)
$g.DrawImage($img, $dest, $sr, [System.Drawing.GraphicsUnit]::Pixel)

$pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(90, 0, 150, 220)), 1
for ($x = 0; $x -le $sw; $x += 10) { $g.DrawLine($pen, ($x * $zoom), 0, ($x * $zoom), $H) }
for ($y = 0; $y -le $sh; $y += 10) { $g.DrawLine($pen, 0, ($y * $zoom), $W, ($y * $zoom)) }

$font = New-Object System.Drawing.Font("Consolas", 10, [System.Drawing.FontStyle]::Bold)
$br = [System.Drawing.Brushes]::DarkRed
for ($x = 0; $x -le $sw; $x += 20) { $g.DrawString(($sx + $x), $font, $br, ($x * $zoom + 1), 1) }
for ($y = 0; $y -le $sh; $y += 20) { $g.DrawString(($sy + $y), $font, $br, 1, ($y * $zoom + 1)) }

$g.Dispose()
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose(); $img.Dispose()
Write-Output "saved $out"
