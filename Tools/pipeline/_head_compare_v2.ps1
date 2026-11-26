Add-Type -AssemblyName System.Drawing

$root = "E:\Unity\Project\2D ACT Demo\Assets\Screenshots"
$outPath = "E:\Unity\Project\2D ACT Demo\Demo\out\_head_ratio_v2_1126.png"

$skOld  = [System.Drawing.Bitmap]::FromFile((Join-Path $root "_head_skel_raw.png"))
$skNew  = [System.Drawing.Bitmap]::FromFile((Join-Path $root "_head_skel_s056.png"))
$hero   = [System.Drawing.Bitmap]::FromFile((Join-Path $root "_head_hero_raw.png"))

$skScale = 1.0053; $heroScale = 1.18576
$k = $skScale / $heroScale   # 0.8478

# alpha bbox / head box, top-down source px
$skBot = 383
$oldHead = @{ x0 = 195; x1 = 294; top = 152; bot = 228 }
$newHead = @{ x0 = 216; x1 = 272; top = 185; bot = 228 }
$heroHead = @{ x0 = 228; x1 = 287; top = 145; bot = 212 }
$heroBot = 390

$W = 1500; $H = 780
$groundY = 650

$bmp = New-Object System.Drawing.Bitmap($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$g.Clear([System.Drawing.Color]::FromArgb(255, 238, 235, 228))

function Draw-Actor($img, $scaleK, $bot, $centerX, $head) {
  $dw = [int]($img.Width * $scaleK)
  $dh = [int]($img.Height * $scaleK)
  $dx = [int]($centerX - $dw / 2)
  $dy = [int]($groundY - $bot * $scaleK)
  $g.DrawImage($img, $dx, $dy, $dw, $dh)
  $hr = New-Object System.Drawing.Rectangle(
    [int]($dx + $head.x0 * $scaleK), [int]($dy + $head.top * $scaleK),
    [int](($head.x1 - $head.x0) * $scaleK), [int](($head.bot - $head.top) * $scaleK))
  $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 210, 60, 60), 2)
  $g.DrawRectangle($pen, $hr)
  return $hr
}

$r1 = Draw-Actor $skOld $k $skBot 240 $oldHead
$r2 = Draw-Actor $skNew $k $skBot 620 $newHead
$r3 = Draw-Actor $hero  1.0 $heroBot 1080 $heroHead

$penGround = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 150, 140, 125), 2)
$g.DrawLine($penGround, 40, $groundY, ($W - 40), $groundY)

$font  = New-Object System.Drawing.Font("Consolas", 16, [System.Drawing.FontStyle]::Bold)
$fontS = New-Object System.Drawing.Font("Consolas", 14)
$brush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 40, 40, 40))
$brushR = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 190, 40, 40))
$brushG = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 30, 130, 70))

$g.DrawString("BEFORE  (w 84 / h 66)", $font, $brush, 130, 36)
$g.DrawString("AFTER  x0.556  (w 47 / h 36)", $font, $brushG, 480, 36)
$g.DrawString("HERO head  (w 59 / h 67)", $font, $brush, 950, 36)

$heroW = [int](($heroHead.x1 - $heroHead.x0) * 1.0)
$heroH = [int]($heroHead.bot - $heroHead.top)
$oldW = [int](($oldHead.x1 - $oldHead.x0) * $k)
$oldH = [int](($oldHead.bot - $oldHead.top) * $k)
$newW = [int](($newHead.x1 - $newHead.x0) * $k)
$newH = [int](($newHead.bot - $newHead.top) * $k)

$g.DrawString("width  ratio vs hero: BEFORE " + [math]::Round($oldW / $heroW, 3), $fontS, $brushR, 60, 700)
$g.DrawString("width  ratio vs hero: AFTER  " + [math]::Round($newW / $heroW, 3) + "   (target 0.80)", $fontS, $brushG, 60, 722)
$g.DrawString("height ratio vs hero: BEFORE " + [math]::Round($oldH / $heroH, 3), $fontS, $brushR, 470, 700)
$g.DrawString("height ratio vs hero: AFTER  " + [math]::Round($newH / $heroH, 3), $fontS, $brushG, 470, 722)
$g.DrawString("hero head box excludes ponytail", $fontS, $brush, 950, 700)
$g.DrawString("all actors drawn at equal world-pixel scale (skel x0.848)", $fontS, $brush, 950, 722)

$g.Dispose()
$bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
$skOld.Dispose(); $skNew.Dispose(); $hero.Dispose()

Write-Output "saved $outPath"
Write-Output "heroW=$heroW heroH=$heroH oldW=$oldW oldH=$oldH newW=$newW newH=$newH"
Write-Output ("ratio before W={0} H={1} | after W={2} H={3}" -f [math]::Round($oldW/$heroW,3), [math]::Round($oldH/$heroH,3), [math]::Round($newW/$heroW,3), [math]::Round($newH/$heroH,3))
