param(
  [string]$Clip = "Walk",
  [int]$Frames = 12
)

Add-Type -AssemblyName System.Drawing

$root = "E:\Unity\Project\2D ACT Demo"
$orig = [System.Drawing.Bitmap]::FromFile("$root\Assets\Screenshots\_sheet_${Clip}_orig.png")
$new  = [System.Drawing.Bitmap]::FromFile("$root\Assets\Screenshots\_sheet_${Clip}_head080.png")
$out  = "$root\Demo\out\_cmp_${Clip}_head080.png"

$cols = 4
$rows = [int][math]::Ceiling($Frames / $cols)
$fw = 230; $fh = 230; $padX = 5; $padY = 22
$blockH = $rows * ($fh + $padY) + 30
$W = $cols * ($fw + $padX) + $padX
$H = 2 * $blockH + 10

$bmp = New-Object System.Drawing.Bitmap($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$g.Clear([System.Drawing.Color]::FromArgb(255, 245, 243, 238))

$chkA = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 228, 228, 228))
$chkB = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 205, 205, 205))
$penCell = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 155, 155, 155)), 1
$font = New-Object System.Drawing.Font("Consolas", 12, [System.Drawing.FontStyle]::Bold)
$brushDark = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 30, 30, 30))
$brushRed = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 190, 40, 40))
$brushGrn = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 25, 120, 65))

function Draw-Block($img, $blockTop, $label, $labelBrush, $showIdx) {
  $g.DrawString($label, $font, $labelBrush, $padX, ($blockTop - 22))
  for ($rr = 0; $rr -lt $rows; $rr++) {
    for ($cc = 0; $cc -lt $cols; $cc++) {
      $idx = $rr * $cols + $cc
      if ($idx -ge $Frames) { continue }
      $ox = $padX + $cc * ($fw + $padX)
      $oy = $blockTop + $rr * ($fh + $padY) + 8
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
      if ($showIdx) { $g.DrawString(("f$idx"), $font, $brushDark, ($ox + 3), ($oy + 3)) }
    }
  }
}

Draw-Block $orig 20 ("BEFORE " + $Clip) $brushRed $true
Draw-Block $new $blockH ("AFTER  " + $Clip + "  skull x0.80") $brushGrn $false

$g.Dispose()
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose(); $orig.Dispose(); $new.Dispose()
Write-Output "saved $out ($W x $H) clip=$Clip frames=$Frames"
