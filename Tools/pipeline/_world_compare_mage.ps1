Add-Type -AssemblyName System.Drawing

$dir = "E:\Unity\Project\2D ACT Demo\Assets\Screenshots"

function Get-AlphaInfo([string]$path, [int]$fw = 512, [int]$fh = 512) {
  $bmp = [System.Drawing.Bitmap]::FromFile($path)
  $rect = New-Object System.Drawing.Rectangle(0, 0, $fw, $fh)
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
  return @{ MinX = $minX; MaxX = $maxX; MinY = $minY; MaxY = $maxY; Bottom = $maxY; Top = $minY; Cx = [int](($minX + $maxX) / 2) }
}

# name, path, unity scale
$items = @(
  @{ Name = "SKELETON now 1.83u"; Path = "$dir\_cur_skel_Idle.png";  Scale = 1.1049; Color = @(255, 255, 140, 90) },
  @{ Name = "SKELETON new 1.56u"; Path = "$dir\_sheet_Idle_mage049.png"; Scale = 1.0542; Color = @(255, 120, 220, 140) },
  @{ Name = "MAGE 1.56u";         Path = "$dir\_raw_mage_Idle.png";  Scale = 1.04;   Color = @(255, 130, 180, 255) }
)

# world px per unit on the canvas
$ppuCanvas = 190.0
# display multiplier = scale / 128 * ppuCanvas
$groundY = 430
$colW = 260
$W = $colW * $items.Count
$H = 500

$canvas = New-Object System.Drawing.Bitmap($W, $H)
$g = [System.Drawing.Graphics]::FromImage($canvas)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$g.Clear([System.Drawing.Color]::FromArgb(255, 28, 30, 34))

# ground line
$pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 90, 90, 100)), 2
$g.DrawLine($pen, 0, $groundY, $W, $groundY)

$font = New-Object System.Drawing.Font("Consolas", 12, [System.Drawing.FontStyle]::Bold)
$fontS = New-Object System.Drawing.Font("Consolas", 10)

for ($i = 0; $i -lt $items.Count; $i++) {
  $it = $items[$i]
  $src = [System.Drawing.Bitmap]::FromFile($it.Path)
  $info = Get-AlphaInfo $it.Path
  $m = $it.Scale / 128.0 * $ppuCanvas
  $dw = [int](512 * $m)
  $dh = [int](512 * $m)
  # place so that alpha bottom sits on ground line, and alpha cx centered in column
  $dx = [int]($i * $colW + $colW / 2 - $info.Cx * $m - 512 * $m / 2 + 512 * $m / 2 - $info.Cx * $m)
  # simpler: left = colCenter - Cx*m
  $dx = [int]($i * $colW + $colW / 2 - $info.Cx * $m)
  $dy = [int]($groundY - $info.Bottom * $m)

  $dest = New-Object System.Drawing.Rectangle($dx, $dy, $dw, $dh)
  $g.DrawImage($src, $dest, (New-Object System.Drawing.Rectangle(0, 0, 512, 512)), [System.Drawing.GraphicsUnit]::Pixel)

  $brT = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb($it.Color[0], $it.Color[1], $it.Color[2], $it.Color[3]))
  $g.DrawString($it.Name, $font, $brT, ($i * $colW + 8), 8)
  $worldH = ($info.Bottom - $info.Top + 1) / 128.0 * $it.Scale
  $worldW = ($info.MaxX - $info.MinX + 1) / 128.0 * $it.Scale
  $g.DrawString(("worldH={0:F2}u  worldW={1:F2}u" -f $worldH, $worldW), $fontS, $brT, ($i * $colW + 8), 30)

  $src.Dispose()
  $brT.Dispose()
}

$g.Dispose()
$out = "E:\Unity\Project\2D ACT Demo\Demo\out\_world_compare_mage.png"
$canvas.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$canvas.Dispose()
Write-Output "saved $out"
