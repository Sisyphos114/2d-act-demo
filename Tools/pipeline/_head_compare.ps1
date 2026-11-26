Add-Type -AssemblyName System.Drawing

$root = "E:\Unity\Project\2D ACT Demo\Assets\Screenshots"
$skPath   = Join-Path $root "_head_skel_raw.png"
$heroPath = Join-Path $root "_head_hero_raw.png"
$outPath  = "E:\Unity\Project\2D ACT Demo\Demo\out\_head_ratio_1126.png"

$sk   = [System.Drawing.Bitmap]::FromFile($skPath)
$hero = [System.Drawing.Bitmap]::FromFile($heroPath)

# world scale of each actor in the scene (from ActorScale / actor_scale.json)
$skScale   = 1.0053
$heroScale = 1.18576
$k = $skScale / $heroScale   # 0.8478 -> skeleton drawn at 84.8% of hero's pixel scale

# alpha bbox (top-down y) measured in Unity
$skTop = 152; $skBot = 383; $skHeadBot = 230
$heroTop = 144; $heroBot = 390; $heroHeadBot = 248

$W = 1280; $H = 760
$groundY = 640

$bmp = New-Object System.Drawing.Bitmap($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$g.Clear([System.Drawing.Color]::FromArgb(255, 236, 233, 226))

# --- draw skeleton (scaled by k), feet on ground ---
$skDrawW = [int]($sk.Width * $k)
$skDrawH = [int]($sk.Height * $k)
$skX = 300
$skY = [int]($groundY - $skBot * $k)
$g.DrawImage($sk, $skX, $skY, $skDrawW, $skDrawH)

# --- draw hero (native), feet on ground ---
$heroX = 860
$heroY = [int]($groundY - $heroBot)
$g.DrawImage($hero, $heroX, $heroY, $hero.Width, $hero.Height)

# --- ground line ---
$penGround = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 150, 140, 125), 2)
$g.DrawLine($penGround, 40, $groundY, ($W - 40), $groundY)

# --- head boxes ---
$penHead = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 210, 60, 60), 2)
$skHeadRect = New-Object System.Drawing.Rectangle(
    [int]($skX + 195 * $k), [int]($skY + $skTop * $k),
    [int]((294 - 195) * $k), [int](($skHeadBot - $skTop) * $k))
$g.DrawRectangle($penHead, $skHeadRect)

$heroHeadRect = New-Object System.Drawing.Rectangle(
    [int]($heroX + 190), [int]($heroY + $heroTop),
    [int](283 - 190), [int]($heroHeadBot - $heroTop))
$g.DrawRectangle($penHead, $heroHeadRect)

# --- body total height lines ---
$penH = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 60, 120, 200), 1)
$penH.DashStyle = [System.Drawing.Drawing2D.DashStyle]::Dash
$g.DrawLine($penH, ($skX - 30), [int]($skY + $skTop * $k), ($skX - 30), $groundY)
$g.DrawLine($penH, ($heroX + 540), [int]($heroY + $heroTop), ($heroX + 540), $groundY)

# --- text ---
$font  = New-Object System.Drawing.Font("Consolas", 15, [System.Drawing.FontStyle]::Bold)
$fontS = New-Object System.Drawing.Font("Consolas", 13)
$brush = [System.Drawing.Brushes]::Black
$brushR = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 190, 40, 40))
$brushB = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 40, 100, 180))

$g.DrawString("Skeleton (skull)", $font, $brush, 250, 40)
$g.DrawString("Hero (head + hair)", $font, $brush, 800, 40)

$skHeadWpx = [int]((294 - 195) * $k)
$heroHeadWpx = 283 - 190
$ratioW = [math]::Round($skHeadWpx / $heroHeadWpx, 3)
$skHeadHpx = [int](($skHeadBot - $skTop) * $k)
$heroHeadHpx = $heroHeadBot - $heroTop
$ratioH = [math]::Round($skHeadHpx / $heroHeadHpx, 3)

$g.DrawString("skull W = $skHeadWpx px", $fontS, $brushR, 250, 70)
$g.DrawString("head  W = $heroHeadWpx px", $fontS, $brushR, 800, 70)
$g.DrawString("skull H = $skHeadHpx px", $fontS, $brushR, 250, 92)
$g.DrawString("head  H = $heroHeadHpx px", $fontS, $brushR, 800, 92)

$g.DrawString("width ratio  = $ratioW   (target < 0.90)", $font, $brushR, 40, 690)
$g.DrawString("height ratio = $ratioH", $font, $brushB, 40, 716)
$g.DrawString("fixed ref scale: hero=1.1858  skeleton=1.0053  (drawn at 0.848x for equal world px)", $fontS, $brush, 640, 694)

$g.Dispose()
$bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
$sk.Dispose(); $hero.Dispose()

Write-Output "saved: $outPath"
Write-Output "ratioW=$ratioW ratioH=$ratioH skHeadWpx=$skHeadWpx heroHeadWpx=$heroHeadWpx skHeadHpx=$skHeadHpx heroHeadHpx=$heroHeadHpx"
