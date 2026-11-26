Add-Type -AssemblyName System.Drawing

$orig = [System.Drawing.Bitmap]::FromFile("E:\Unity\Project\2D ACT Demo\Assets\Screenshots\_sheet_idle_orig.png")
$new  = [System.Drawing.Bitmap]::FromFile("E:\Unity\Project\2D ACT Demo\Assets\Screenshots\_sheet_idle_head080.png")
$out  = "E:\Unity\Project\2D ACT Demo\Demo\out\_idle_head080_compare.png"

$fw = 256; $fh = 256; $cols = 4; $rows = 3
$padX = 6; $padY = 26
$blockH = $rows * ($fh + $padY) + 34
$W = $cols * ($fw + $padX) + $padX
$H = 2 * $blockH + 20

$bmp = New-Object System.Drawing.Bitmap($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$g.Clear([System.Drawing.Color]::FromArgb(255, 245, 243, 238))

$chkA = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 228, 228, 228))
$chkB = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 205, 205, 205))
$penCell = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 155, 155, 155)), 1

$font = New-Object System.Drawing.Font("Consolas", 13, [System.Drawing.FontStyle]::Bold)
$brushDark = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 30, 30, 30))
$brushRed = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 190, 40, 40))
$brushGrn = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 25, 120, 65))

function Draw-Block($img, $blockTop, $label, $labelBrush) {
  $g.DrawString($label, $font, $labelBrush, $padX, ($blockTop - 24))
  for ($rr = 0; $rr -lt $rows; $rr++) {
    for ($cc = 0; $cc -lt $cols; $cc++) {
      $ox = $padX + $cc * ($fw + $padX)
      $oy = $blockTop + $rr * ($fh + $padY) + 10
      for ($yy = 0; $yy -lt $fh; $yy += 16) {
        for ($xx = 0; $xx -lt $fw; $xx += 16) {
          $useA = ((($xx / 16) + ($yy / 16)) % 2) -eq 0
          $br = $chkA
          if (-not $useA) { $br = $chkB }
          $g.FillRectangle($br, ($ox + $xx), ($oy + $yy), 16, 16)
        }
      }
      $dest = New-Object System.Drawing.Rectangle($ox, $oy, $fw, $fh)
      $srcR = New-Object System.Drawing.Rectangle(($cc * 512), ($rr * 512), 512, 512)
      $g.DrawImage($img, $dest, $srcR, [System.Drawing.GraphicsUnit]::Pixel)
      $g.DrawRectangle($penCell, $ox, $oy, ($fw - 1), ($fh - 1))
      $idx = $rr * $cols + $cc
      if ($label -like "BEFORE*") { $g.DrawString(("f$idx"), $font, $brushDark, ($ox + 4), ($oy + 4)) }
    }
  }
}

Draw-Block $orig 26 "BEFORE (Idle 12 frames)" $brushRed
Draw-Block $new $blockH "AFTER skull x0.80" $brushGrn

$g.Dispose()
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
$orig.Dispose(); $new.Dispose()
Write-Output "saved $out ($W x $H)"
