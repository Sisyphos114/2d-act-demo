param(
  [Parameter(Mandatory = $true)][string]$Clip,
  [Parameter(Mandatory = $true)][int[]]$Frames,
  [int]$CropX = 100, [int]$CropY = 100, [int]$CropW = 320, [int]$CropH = 380,
  [double]$Zoom = 2.0
)

Add-Type -AssemblyName System.Drawing

$dir = "E:\Unity\Project\2D ACT Demo\Assets\Screenshots"
$o = [System.Drawing.Bitmap]::FromFile("$dir\_raw_$Clip.png")
$n = [System.Drawing.Bitmap]::FromFile("$dir\_sheet_${Clip}_mage.png")

$cw = [int]($CropW * $Zoom)
$ch = [int]($CropH * $Zoom)
$pad = 8
$labelH = 22
$count = $Frames.Count
$W = $count * ($cw + $pad) + $pad
$H = 2 * ($ch + $labelH) + $pad * 3

$bmp = New-Object System.Drawing.Bitmap -ArgumentList @($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
$g.Clear([System.Drawing.Color]::FromArgb(255, 30, 32, 36))
$font = New-Object System.Drawing.Font -ArgumentList @("Consolas", 10, [System.Drawing.FontStyle]::Bold)
$brB = New-Object System.Drawing.SolidBrush -ArgumentList ([System.Drawing.Color]::FromArgb(255, 255, 190, 80))
$brA = New-Object System.Drawing.SolidBrush -ArgumentList ([System.Drawing.Color]::FromArgb(255, 140, 230, 160))

$g.DrawString("BEFORE", $font, $brB, $pad, 2)
$yA = $ch + $labelH + $pad * 2
$g.DrawString("AFTER  x0.493", $font, $brA, $pad, ($yA - $labelH + 2))

for ($i = 0; $i -lt $count; $i++) {
  $f = $Frames[$i]
  $col = $f % 4
  $row = [int][math]::Floor($f / 4.0)
  $sx = $col * 512 + $CropX
  $sy = $row * 512 + $CropY
  $x = $i * ($cw + $pad) + $pad
  $srcR = New-Object System.Drawing.Rectangle -ArgumentList @($sx, $sy, $CropW, $CropH)
  $d1 = New-Object System.Drawing.Rectangle -ArgumentList @($x, $labelH, $cw, $ch)
  $d2 = New-Object System.Drawing.Rectangle -ArgumentList @($x, $yA, $cw, $ch)
  $g.DrawImage($o, $d1, $srcR, [System.Drawing.GraphicsUnit]::Pixel)
  $g.DrawImage($n, $d2, $srcR, [System.Drawing.GraphicsUnit]::Pixel)
  $g.DrawString("f$f", $font, $brB, $x, ($yA + $ch + 2))
}

$g.Dispose()
$out = "E:\Unity\Project\2D ACT Demo\Demo\out\_zoom_${Clip}_mage.png"
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose(); $o.Dispose(); $n.Dispose()
Write-Output "saved $out"
