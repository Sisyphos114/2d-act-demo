Add-Type -AssemblyName System.Drawing

$root = "E:\Unity\Project\2D ACT Demo"
$clip = "Death"
$orig = [System.Drawing.Bitmap]::FromFile("$root\Assets\Screenshots\_sheet_${clip}_orig.png")
$new  = [System.Drawing.Bitmap]::FromFile("$root\Assets\Screenshots\_sheet_${clip}_head080.png")
$out  = "$root\Demo\out\_zoom_death_last.png"

# last row = frames 12..15, source x 0..2048, y 1536..2048
$sx = 0; $sy = 1536; $sw = 2048; $sh = 512
$zoom = 0.75

$dw = [int]($sw * $zoom); $dh = [int]($sh * $zoom)
$W = $dw; $H = 2 * $dh + 80

$bmp = New-Object System.Drawing.Bitmap($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$g.Clear([System.Drawing.Color]::FromArgb(255, 245, 243, 238))

$font = New-Object System.Drawing.Font("Consolas", 15, [System.Drawing.FontStyle]::Bold)
$brushR = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 190, 40, 40))
$brushG = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 25, 120, 65))

$g.DrawString("BEFORE (Death f12-f15)", $font, $brushR, 8, 6)
$dest1 = New-Object System.Drawing.Rectangle(0, 34, $dw, $dh)
$srcR  = New-Object System.Drawing.Rectangle($sx, $sy, $sw, $sh)
$g.DrawImage($orig, $dest1, $srcR, [System.Drawing.GraphicsUnit]::Pixel)

$g.DrawString("AFTER (skull x0.80)", $font, $brushG, 8, ($dh + 44))
$dest2 = New-Object System.Drawing.Rectangle(0, ($dh + 72), $dw, $dh)
$g.DrawImage($new, $dest2, $srcR, [System.Drawing.GraphicsUnit]::Pixel)

$g.Dispose()
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose(); $orig.Dispose(); $new.Dispose()
Write-Output "saved $out ($W x $H)"
