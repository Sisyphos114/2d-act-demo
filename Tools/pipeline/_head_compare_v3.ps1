Add-Type -AssemblyName System.Drawing

$root = "E:\Unity\Project\2D ACT Demo\Assets\Screenshots"
$outPath = "E:\Unity\Project\2D ACT Demo\Demo\out\_head_ratio_v3_1126.png"

function Load($n) { [System.Drawing.Bitmap]::FromFile((Join-Path $root $n)) }
$skOld = Load "_head_skel_raw.png"
$sk90  = Load "_head_skel_s90.png"
$sk80  = Load "_head_skel_s80.png"
$hero  = Load "_head_hero_raw.png"

$skScale = 1.0053; $heroScale = 1.18576
$k = $skScale / $heroScale
$skBot = 383; $heroBot = 390
$heroHead = @{ x0 = 228; x1 = 287; top = 145; bot = 212 }

$W = 1820; $H = 820
$groundY = 680

$bmp = New-Object System.Drawing.Bitmap($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$g.Clear([System.Drawing.Color]::FromArgb(255, 238, 235, 228))

$penHead = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 210, 60, 60), 2)

function Draw-Actor($img, $scaleK, $bot, $centerX, $head) {
  $dw = [int]($img.Width * $scaleK)
  $dh = [int]($img.Height * $scaleK)
  $dx = [int]($centerX - $dw / 2)
  $dy = [int]($groundY - $bot * $scaleK)
  $g.DrawImage($img, $dx, $dy, $dw, $dh)
  if ($head -ne $null) {
    $hr = New-Object System.Drawing.Rectangle(
      [int]($dx + $head.x0 * $scaleK), [int]($dy + $head.top * $scaleK),
      [int](($head.x1 - $head.x0) * $scaleK), [int](($head.bot - $head.top) * $scaleK))
    $g.DrawRectangle($penHead, $hr)
    return @{ w = [int](($head.x1 - $head.x0) * $scaleK); h = [int](($head.bot - $head.top) * $scaleK) }
  }
  return $null
}

# head boxes for each variant (top-down source px, anchored at bottom 228)
$hOld = @{ x0 = 195; x1 = 294; top = 152; bot = 228 }
$h90  = @{ x0 = 200; x1 = 290; top = 157; bot = 228 }
$h80  = @{ x0 = 205; x1 = 285; top = 165; bot = 228 }
$hHero = $heroHead

$m0 = Draw-Actor $skOld $k $skBot 230 $hOld
$m9 = Draw-Actor $sk90  $k $skBot 680 $h90
$m8 = Draw-Actor $sk80  $k $skBot 1130 $h80
$mH = Draw-Actor $hero  1.0 $heroBot 1580 $hHero

$penGround = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 150, 140, 125), 2)
$g.DrawLine($penGround, 30, $groundY, ($W - 30), $groundY)

$font  = New-Object System.Drawing.Font("Consolas", 17, [System.Drawing.FontStyle]::Bold)
$fontS = New-Object System.Drawing.Font("Consolas", 14)
$brush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 40, 40, 40))
$brushR = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 190, 40, 40))
$brushG = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 25, 120, 65))
$brushB = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 40, 90, 170))

$heroW = 59
$g.DrawString("CURRENT", $font, $brush, 140, 40)
$g.DrawString("x0.90", $font, $brush, 620, 40)
$g.DrawString("x0.80", $font, $brushG, 1070, 40)
$g.DrawString("HERO (ref)", $font, $brushB, 1480, 40)

$g.DrawString(("w ratio " + [math]::Round($m0.w / $heroW, 2)), $fontS, $brushR, 140, 70)
$g.DrawString(("w ratio " + [math]::Round($m9.w / $heroW, 2)), $fontS, $brushR, 620, 70)
$g.DrawString(("w ratio " + [math]::Round($m8.w / $heroW, 2)), $fontS, $brushG, 1070, 70)
$g.DrawString("w = 59 px", $fontS, $brushB, 1480, 70)

# horizontal reference lines at hero head height (top & bottom) across skeleton columns
$penRef = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(120, 40, 90, 170), 1)
$penRef.DashStyle = [System.Drawing.Drawing2D.DashStyle]::Dash
$heroTopY = [int]($groundY - $heroBot + $heroHead.top)
$heroBotY = [int]($groundY - $heroBot + $heroHead.bot)
$g.DrawLine($penRef, 40, $heroTopY, 1400, $heroTopY)
$g.DrawLine($penRef, 40, $heroBotY, 1400, $heroBotY)

$g.DrawString("dashed blue = hero head top / chin height", $fontS, $brushB, 40, 745)
$g.DrawString("pick one: 0.90 = subtle shrink  0.80 = clearly smaller   (target you asked = 0.80x hero width, needs x0.556 and breaks the body)", $fontS, $brush, 40, 770)

$g.Dispose()
$bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
$skOld.Dispose(); $sk90.Dispose(); $sk80.Dispose(); $hero.Dispose()
Write-Output "saved $outPath"
