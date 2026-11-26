Add-Type -AssemblyName System.Drawing

$src = "E:\Unity\Project\2D ACT Demo\Assets\Screenshots\_head_hero_raw.png"
$out = "E:\Unity\Project\2D ACT Demo\Assets\Screenshots\_hero_head_grid.png"

$img = [System.Drawing.Bitmap]::FromFile($src)
$sx = 180; $sy = 130; $sw = 120; $sh = 130
$zoom = 6

$W = $sw * $zoom; $H = $sh * $zoom
$bmp = New-Object System.Drawing.Bitmap($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half

# checker background so transparency is visible
$c1 = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 235, 235, 235))
$c2 = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 205, 205, 205))
for ($yy = 0; $yy -lt $H; $yy += 24) {
  for ($xx = 0; $xx -lt $W; $xx += 24) {
    $b = if ((($xx / 24) % 2) -eq (($yy / 24) % 2)) { $c1 } else { $c2 }
    $g.FillRectangle($b, $xx, $yy, 24, 24)
  }
}

$destRect = New-Object System.Drawing.Rectangle(0, 0, $W, $H)
$srcRect  = New-Object System.Drawing.Rectangle($sx, $sy, $sw, $sh)
$g.DrawImage($img, $destRect, $srcRect, [System.Drawing.GraphicsUnit]::Pixel)

# grid every 10 source px
$pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(120, 0, 160, 220)), 1
for ($x = 0; $x -le $sw; $x += 10) {
  $px = $x * $zoom
  $g.DrawLine($pen, $px, 0, $px, $H)
}
for ($y = 0; $y -le $sh; $y += 10) {
  $py = $y * $zoom
  $g.DrawLine($pen, 0, $py, $W, $py)
}

# axis labels (source coordinates)
$font = New-Object System.Drawing.Font("Consolas", 11, [System.Drawing.FontStyle]::Bold)
$br = [System.Drawing.Brushes]::DarkRed
for ($x = 0; $x -le $sw; $x += 20) {
  $g.DrawString(($sx + $x), $font, $br, ($x * $zoom + 1), 1)
}
for ($y = 0; $y -le $sh; $y += 20) {
  $g.DrawString(($sy + $y), $font, $br, 1, ($y * $zoom + 1))
}

$g.Dispose()
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
$img.Dispose()
Write-Output "saved $out  region x=$sx..$($sx+$sw) y=$sy..$($sy+$sh) zoom=$zoom grid=10px"
