# Builds Hang It Out's icon from the artwork in art\icon-source.png: cuts the
# rounded tile out of its white background, then writes
#   art\icon.png                         the tile on transparency, full size
#   src\HangItOut\Assets\HangItOut.png   256 px
#   src\HangItOut\Assets\HangItOut.ico   16 to 256 px
# Run from the repository root:
#   powershell -NoProfile -File tools\make-icon.ps1
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$out = Join-Path $root 'src\HangItOut\Assets'
New-Item -ItemType Directory -Force $out | Out-Null
Add-Type -TypeDefinition (Get-Content -Raw (Join-Path $PSScriptRoot 'IconCutter.cs')) -ReferencedAssemblies System.Drawing

$report = ''
$tile = [IconCutter]::Cut((Join-Path $root 'art\icon-source.png'), [ref]$report)
"Icon: $report"
$tile.Save((Join-Path $root 'art\icon.png'), [System.Drawing.Imaging.ImageFormat]::Png)

$sizes = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256

# 256 pixels is stored as PNG; smaller sizes as classic 32-bit bitmaps,
# which every part of Windows reads.
function Dib($b) {
  $n = $b.Width; $ms = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $ms
  $w.Write([uint32]40); $w.Write([int32]$n); $w.Write([int32]($n * 2)); $w.Write([uint16]1); $w.Write([uint16]32)
  $w.Write([uint32]0); $w.Write([uint32]0); $w.Write([int32]0); $w.Write([int32]0); $w.Write([uint32]0); $w.Write([uint32]0)
  for ($y = $n - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $n; $x++) { $c = $b.GetPixel($x, $y); $w.Write([byte]$c.B); $w.Write([byte]$c.G); $w.Write([byte]$c.R); $w.Write([byte]$c.A) } }
  $maskRow = [int]([Math]::Ceiling($n / 32.0) * 4); $w.Write((New-Object byte[] ($maskRow * $n)))
  ,$ms.ToArray() }

$images = foreach ($n in $sizes) {
  # Small sizes fill more of the square so the photo and pin stay readable.
  $margin = if ($n -le 32) { 0.02 } else { 0.035 }
  $b = [IconCutter]::Scale($tile, $n, $margin)
  if ($n -eq 256) { $ms = New-Object IO.MemoryStream; $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $b.Save((Join-Path $out 'HangItOut.png')); $bytes = $ms.ToArray() }
  else { $bytes = Dib $b }
  $b.Dispose(); ,$bytes }
$tile.Dispose()

# An .ico: a header, one directory entry per size, then the images.
$ico = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $ico
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $n = $sizes[$i]; $w.Write([byte]($n % 256)); $w.Write([byte]($n % 256)); $w.Write([byte]0); $w.Write([byte]0)
  $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset); $offset += $images[$i].Length }
foreach ($p in $images) { $w.Write($p) }
[IO.File]::WriteAllBytes((Join-Path $out 'HangItOut.ico'), $ico.ToArray())
"Wrote $(Join-Path $out 'HangItOut.ico') ($($ico.Length) bytes, $($sizes.Count) sizes)"
