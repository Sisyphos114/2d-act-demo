param(
  [string]$Orig = "E:\Unity\Project\2D ACT Demo\Assets\Screenshots\_raw_Idle.png",
  [string]$New  = "E:\Unity\Project\2D ACT Demo\Assets\Screenshots\_sheet_Idle_mage049.png",
  [string]$Out  = "E:\Unity\Project\2D ACT Demo\Demo\out\_cmp_Idle_mage049.png",
  [int]$Frames  = 12,
  [int]$Cols    = 4,
  [double]$Zoom = 0.55
)

Add-Type -AssemblyName System.Drawing

function Load-Sheet([string]$p) { [System.Drawing.Bitmap]::FromFile($p) }

$o = Load-Sheet $Orig
$n = Load-Sheet $New

$fw = 512; $fh = 512
$rows = [math]::Ceiling($Frames / $Cols)
$cellW = [int]($fw * $Zoom)
$cellH = [int]($fh * $Zoom)
$pad = 6
$labelH = 26

$W = $Cols * ($cellW + $pad) + $pad
$H = 2 * ($rows * ($cellH + $pad) + $labelH) + $pad * 3

$bmp = New-Object System.Drawing.Bitmap($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$g.Clear([System.Drawing.Color]::FromArgb(255, 32, 34, 40))
$font = New-Object System.Drawing.Font("Consolas", 11, [System.Drawing.FontStyle]::Bold)
$br = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 240, 240, 240))
$br2 = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 255, 190, 80))

$y0 = $pad
$g.DrawString("BEFORE  (head 90px, bodyH 233px)", $font, $br2, $pad, $y0)
$y0 += $labelH
for ($f = 0; $f -lt $Frames; $f++) {
  $c = ($f % $Cols) * ($cellW + $pad) + $pad
  $r = [math]::Floor($f / $Cols) * ($cellH + $pad) + $y0
  $sx = ($f % $Cols) * $fw
  $sy = [math]::Floor($f / $Cols) * $fh
  $dest = New-Object System.Drawing.Rectangle($c, $r, $cellW, $cellH)
  $src  = New-Object System.Drawing.Rectangle($sx, $sy, $fw, $fh)
  $g.DrawImage($o, $dest, $src, [System.Drawing.GraphicsUnit]::Pixel)
}

$y1 = $y0 + $rows * ($cellH + $pad) + $pad
$g.DrawString("AFTER   (head 44px, bodyH 189px, scale 1.0542 -> 1.56u)", $font, $br2, $pad, $y1)
$y1 += $labelH
for ($f = 0; $f -lt $Frames; $f++) {
  $c = ($f % $Cols) * ($cellW + $pad) + $pad
  $r = [math]::Floor($f / $Cols) * ($cellH + $pad) + $y1
  $sx = ($f % $Cols) * $fw
  $sy = [math]::Floor($f / $Cols) * $fh
  $dest = New-Object System.Drawing.Rectangle($c, $r, $cellW, $cellH)
  $src  = New-Object System.Drawing.Rectangle($sx, $sy, $fw, $fh)
  $g.DrawImage($n, $dest, $src, [System.Drawing.GraphicsUnit]::Pixel)
}

$g.Dispose()
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose(); $o.Dispose(); $n.Dispose()
Write-Output "saved $Out ($W x $H)"
