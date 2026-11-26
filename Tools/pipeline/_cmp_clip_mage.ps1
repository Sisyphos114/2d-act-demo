param(
  [Parameter(Mandatory = $true)][string]$Clip,
  [int]$Frames = 12,
  [int]$Cols = 4,
  [double]$Zoom = 0.52
)

Add-Type -AssemblyName System.Drawing

$dir = "E:\Unity\Project\2D ACT Demo\Assets\Screenshots"
$o = [System.Drawing.Bitmap]::FromFile("$dir\_raw_$Clip.png")
$n = [System.Drawing.Bitmap]::FromFile("$dir\_sheet_${Clip}_mage.png")

$fw = 512; $fh = 512
$rows = [int][math]::Ceiling($Frames / [double]$Cols)
$cellW = [int]($fw * $Zoom)
$cellH = [int]($fh * $Zoom)
$pad = 6
$labelH = 24
$W = $Cols * ($cellW + $pad) + $pad
$H = 2 * ($rows * ($cellH + $pad) + $labelH) + $pad * 3

$bmp = New-Object System.Drawing.Bitmap -ArgumentList @($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$g.Clear([System.Drawing.Color]::FromArgb(255, 32, 34, 40))
$font = New-Object System.Drawing.Font -ArgumentList @("Consolas", 11, [System.Drawing.FontStyle]::Bold)
$br2 = New-Object System.Drawing.SolidBrush -ArgumentList ([System.Drawing.Color]::FromArgb(255, 255, 190, 80))

function Draw-Block($img, $gfx, $topY, $frames, $cols, $cw, $ch, $padPx, $fwPx, $fhPx) {
  for ($f = 0; $f -lt $frames; $f++) {
    $col = $f % $cols
    $row = [int][math]::Floor($f / [double]$cols)
    $x = $col * ($cw + $padPx) + $padPx
    $y = $row * ($ch + $padPx) + $topY
    $sx = $col * $fwPx
    $sy = $row * $fhPx
    $destR = New-Object System.Drawing.Rectangle -ArgumentList @($x, $y, $cw, $ch)
    $srcR = New-Object System.Drawing.Rectangle -ArgumentList @($sx, $sy, $fwPx, $fhPx)
    $gfx.DrawImage($img, $destR, $srcR, [System.Drawing.GraphicsUnit]::Pixel)
  }
}

$y0 = $pad
$g.DrawString("BEFORE  $Clip", $font, $br2, $pad, $y0)
$y0 += $labelH
Draw-Block $o $g $y0 $Frames $Cols $cellW $cellH $pad $fw $fh

$y1 = $y0 + $rows * ($cellH + $pad) + $pad
$g.DrawString("AFTER  $Clip  (mage-standard, head x0.493)", $font, $br2, $pad, $y1)
$y1 += $labelH
Draw-Block $n $g $y1 $Frames $Cols $cellW $cellH $pad $fw $fh

$g.Dispose()
$out = "E:\Unity\Project\2D ACT Demo\Demo\out\_cmp_${Clip}_mage.png"
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose(); $o.Dispose(); $n.Dispose()
Write-Output "saved $out"
