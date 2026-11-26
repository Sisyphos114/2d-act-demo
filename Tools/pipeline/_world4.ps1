Add-Type -AssemblyName System.Drawing

$dir = "E:\Unity\Project\2D ACT Demo\Assets\Screenshots"

function Get-AlphaInfo([string]$path) {
  $bmp = [System.Drawing.Bitmap]::FromFile($path)
  $fw = [math]::Min($bmp.Width, 512); $fh = [math]::Min($bmp.Height, 512)
  $rect = New-Object System.Drawing.Rectangle -ArgumentList @(0, 0, $fw, $fh)
  $bd = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $stride = $bd.Stride
  $bytes = New-Object byte[] ($stride * $fh)
  [System.Runtime.InteropServices.Marshal]::Copy($bd.Scan0, $bytes, 0, $bytes.Length)
  $bmp.UnlockBits($bd)
  $bmp.Dispose()
  $minX = $fw; $maxX = -1; $minY = $fh; $maxY = -1
  for ($y = 0; $y -lt $fh; $y++) {
    $row = $y * $stride
    for ($x = 0; $x -lt $fw; $x++) {
      if ($bytes[$row + $x * 4 + 3] -gt 128) {
        if ($x -lt $minX) { $minX = $x }
        if ($x -gt $maxX) { $maxX = $x }
        if ($y -lt $minY) { $minY = $y }
        if ($y -gt $maxY) { $maxY = $y }
      }
    }
  }
  return @{ MinX = $minX; MaxX = $maxX; MinY = $minY; MaxY = $maxY; Bottom = $maxY; Cx = [int](($minX + $maxX) / 2) }
}

$items = @(
  @{ Label = "SKELETON (new)";  Path = "$dir\_cur_skel_Idle.png";      Scale = 1.0085; Color = @(255, 255, 200, 90);  Head = "head 0.457u" },
  @{ Label = "MAGE reference";  Path = "$dir\_raw_mage_Idle.png";      Scale = 1.04;   Color = @(255, 130, 180, 255); Head = "head 0.366u" },
  @{ Label = "HEROINE";         Path = "$dir\_head_hero_raw.png";      Scale = 1.1858; Color = @(255, 255, 255, 255); Head = "head 0.547u" }
)

$ppu = 165.0
$groundY = 400
$colW = 250
$W = $colW * $items.Count
$H = 470

$canvas = New-Object System.Drawing.Bitmap -ArgumentList @($W, $H)
$g = [System.Drawing.Graphics]::FromImage($canvas)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$g.Clear([System.Drawing.Color]::FromArgb(255, 28, 30, 34))

$pen = New-Object System.Drawing.Pen -ArgumentList ([System.Drawing.Color]::FromArgb(255, 90, 90, 100)), 2
$g.DrawLine($pen, 0, $groundY, $W, $groundY)

$fontB = New-Object System.Drawing.Font -ArgumentList @("Consolas", 11, [System.Drawing.FontStyle]::Bold)
$fontS = New-Object System.Drawing.Font -ArgumentList @("Consolas", 9)

for ($i = 0; $i -lt $items.Count; $i++) {
  $it = $items[$i]
  $src = [System.Drawing.Bitmap]::FromFile($it.Path)
  $info = Get-AlphaInfo $it.Path
  $m = $it.Scale / 128.0 * $ppu

  $sw = $info.MaxX - $info.MinX + 1
  $sh = $info.MaxY - $info.MinY + 1
  $dw = [int]($sw * $m)
  $dh = [int]($sh * $m)
  $dx = [int]($i * $colW + $colW / 2 - $dw / 2)
  $dy = [int]($groundY - $dh)

  $destR = New-Object System.Drawing.Rectangle -ArgumentList @($dx, $dy, $dw, $dh)
  $srcR = New-Object System.Drawing.Rectangle -ArgumentList @($info.MinX, $info.MinY, $sw, $sh)
  $g.DrawImage($src, $destR, $srcR, [System.Drawing.GraphicsUnit]::Pixel)

  $brT = New-Object System.Drawing.SolidBrush -ArgumentList ([System.Drawing.Color]::FromArgb(255, $it.Color[1], $it.Color[2], $it.Color[3]))
  $worldH = $sh / 128.0 * $it.Scale
  $g.DrawString($it.Label, $fontB, $brT, ($i * $colW + 8), 6)
  $g.DrawString(("H={0:F2}u  {1}" -f $worldH, $it.Head), $fontS, $brT, ($i * $colW + 8), 28)
  $brT.Dispose()
  $src.Dispose()
}

$g.Dispose()
$out = "E:\Unity\Project\2D ACT Demo\Demo\out\_world4_1127.png"
$canvas.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$canvas.Dispose()
Write-Output "saved $out"
