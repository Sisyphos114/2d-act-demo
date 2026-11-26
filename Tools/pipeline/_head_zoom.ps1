Add-Type -AssemblyName System.Drawing

$root = "E:\Unity\Project\2D ACT Demo\Assets\Screenshots"
$outPath = "E:\Unity\Project\2D ACT Demo\Demo\out\_head_zoom_1126.png"

$names = @("_head_skel_raw.png", "_head_skel_s90.png", "_head_skel_s80.png")
$labels = @("CURRENT", "x0.90", "x0.80")
$cropX = 150; $cropY = 130; $cropW = 200; $cropH = 180
$zoom = 3
$gap = 12

$cw = $cropW * $zoom
$ch = $cropH * $zoom
$W = ($cw + $gap) * $names.Count + $gap
$H = $ch + 90

$bmp = New-Object System.Drawing.Bitmap($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$g.Clear([System.Drawing.Color]::FromArgb(255, 240, 238, 232))

$font = New-Object System.Drawing.Font("Consolas", 18, [System.Drawing.FontStyle]::Bold)
$brush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 35, 35, 35))

# checker
$c1 = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 232, 232, 232))
$c2 = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 210, 210, 210))

for ($i = 0; $i -lt $names.Count; $i++) {
  $img = [System.Drawing.Bitmap]::FromFile((Join-Path $root $names[$i]))
  $ox = $gap + $i * ($cw + $gap)
  $oy = 60
  for ($yy = 0; $yy -lt $ch; $yy += 24) {
    for ($xx = 0; $xx -lt $cw; $xx += 24) {
      $b = if ((($xx / 24) % 2) -eq (($yy / 24) % 2)) { $c1 } else { $c2 }
      $g.FillRectangle($b, ($ox + $xx), ($oy + $yy), 24, 24)
    }
  }
  $dest = New-Object System.Drawing.Rectangle($ox, $oy, $cw, $ch)
  $src  = New-Object System.Drawing.Rectangle($cropX, $cropY, $cropW, $cropH)
  $g.DrawImage($img, $dest, $src, [System.Drawing.GraphicsUnit]::Pixel)
  $g.DrawString($labels[$i], $font, $brush, $ox + 6, 24)
  $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 200, 60, 60), 1)
  $g.DrawRectangle($pen, $ox, $oy, ($cw - 1), ($ch - 1))
  $img.Dispose()
}

$g.Dispose()
$bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Output "saved $outPath"
