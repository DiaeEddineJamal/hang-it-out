# Draws Hang It Out's icon in code, as the original draws its own, and packs
# it into src/HangItOut/Assets/HangItOut.ico (16 to 256 pixels) plus a
# 256-pixel PNG. Run from the repository root:
#   powershell -NoProfile -File tools\make-icon.ps1
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'
$out = Join-Path $PSScriptRoot '..\src\HangItOut\Assets'
New-Item -ItemType Directory -Force $out | Out-Null

function RoundRect([System.Drawing.RectangleF]$r, [single]$radius) {
  $p = New-Object System.Drawing.Drawing2D.GraphicsPath
  $d = $radius * 2
  $p.AddArc($r.X, $r.Y, $d, $d, 180, 90); $p.AddArc($r.Right - $d, $r.Y, $d, $d, 270, 90)
  $p.AddArc($r.Right - $d, $r.Bottom - $d, $d, $d, 0, 90); $p.AddArc($r.X, $r.Bottom - $d, $d, $d, 90, 90)
  $p.CloseFigure(); $p }

function Card($g, [single]$cx, [single]$top, [single]$w, [single]$h, [single]$angle, [single]$s, [string]$kind) {
  $state = $g.Save()
  $g.TranslateTransform($cx, $top); $g.RotateTransform($angle)
  # Soft shadow.
  for ($i = 3; $i -ge 1; $i--) {
    $sh = RoundRect (New-Object System.Drawing.RectangleF (-$w / 2 - $i * $s), (2 * $s + $i * $s), ($w + 2 * $i * $s), ($h + $i * $s)) (6 * $s)
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(18, 10, 20, 60))), $sh) }
  # The frame.
  $frame = RoundRect (New-Object System.Drawing.RectangleF (-$w / 2), 0, $w, $h) (7 * $s)
  $g.FillPath([System.Drawing.Brushes]::White, $frame)
  $inner = New-Object System.Drawing.RectangleF (-$w / 2 + 4 * $s), (4 * $s), ($w - 8 * $s), ($h - 8 * $s)
  $photo = RoundRect $inner (4 * $s)
  if ($kind -eq 'photo') {
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $inner, ([System.Drawing.ColorTranslator]::FromHtml('#FFB347')), ([System.Drawing.ColorTranslator]::FromHtml('#FF5E7E')), 60
    $g.FillPath($grad, $photo)
    # A sun and a hill, so it reads as a picture.
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(230, 255, 255, 255))), ($inner.X + $inner.Width * 0.62), ($inner.Y + $inner.Height * 0.16), ($inner.Width * 0.2), ($inner.Width * 0.2))
    $hill = New-Object System.Drawing.Drawing2D.GraphicsPath
    $hill.AddBezier($inner.X, ($inner.Bottom - $inner.Height * 0.2), ($inner.X + $inner.Width * 0.35), ($inner.Y + $inner.Height * 0.35), ($inner.X + $inner.Width * 0.6), ($inner.Bottom - $inner.Height * 0.1), $inner.Right, ($inner.Bottom - $inner.Height * 0.35))
    $hill.AddLine($inner.Right, ($inner.Bottom - $inner.Height * 0.35), $inner.Right, $inner.Bottom); $hill.AddLine($inner.Right, $inner.Bottom, $inner.X, $inner.Bottom); $hill.CloseFigure()
    $clip = $g.Clip; $g.SetClip($photo); $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(170, 120, 40, 120))), $hill); $g.Clip = $clip
  } else {
    # A note: an accent band and a few lines of words.
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml('#F7F8FB'))), $photo)
    $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml('#4F7CF7'))), $inner.X, $inner.Y, $inner.Width, (5 * $s))
    $ink = New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml('#3A3F55'))
    $soft = New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml('#B6BBCB'))
    $g.FillRectangle($ink, ($inner.X + 5 * $s), ($inner.Y + 10 * $s), ($inner.Width * 0.6), (3.4 * $s))
    foreach ($k in 0..2) { $g.FillRectangle($soft, ($inner.X + 5 * $s), ($inner.Y + (18 + $k * 7) * $s), ($inner.Width * (0.78 - $k * 0.14)), (2.6 * $s)) }
  }
  # The clip, gripping the line.
  $clipRect = New-Object System.Drawing.RectangleF (-3.2 * $s), (-9 * $s), (6.4 * $s), (16 * $s)
  $metal = New-Object System.Drawing.Drawing2D.LinearGradientBrush $clipRect, ([System.Drawing.ColorTranslator]::FromHtml('#C9CCD3')), ([System.Drawing.ColorTranslator]::FromHtml('#8E929B')), 0
  $g.FillPath($metal, (RoundRect $clipRect (2.4 * $s)))
  $g.Restore($state) }

function Draw([int]$size) {
  $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.InterpolationMode = 'HighQualityBicubic'
  $g.Clear([System.Drawing.Color]::Transparent)
  $s = [single]($size / 256.0)
  # The tile: a Fluent blue to violet, lit from the top.
  $tile = New-Object System.Drawing.RectangleF (8 * $s), (8 * $s), (240 * $s), (240 * $s)
  $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush $tile, ([System.Drawing.ColorTranslator]::FromHtml('#5B8DEF')), ([System.Drawing.ColorTranslator]::FromHtml('#7A4FE0')), 75
  $g.FillPath($bg, (RoundRect $tile (52 * $s)))
  $sheen = New-Object System.Drawing.Drawing2D.LinearGradientBrush $tile, ([System.Drawing.Color]::FromArgb(60, 255, 255, 255)), ([System.Drawing.Color]::FromArgb(0, 255, 255, 255)), 90
  $g.FillPath($sheen, (RoundRect (New-Object System.Drawing.RectangleF (8 * $s), (8 * $s), (240 * $s), (120 * $s)) (52 * $s)))
  # The line, sagging gently from edge to edge.
  $rope = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(240, 255, 255, 255)), ([Math]::Max(1.2, 7 * $s))
  $rope.StartCap = 'Round'; $rope.EndCap = 'Round'
  $g.DrawBezier($rope, (22 * $s), (62 * $s), (90 * $s), (96 * $s), (166 * $s), (96 * $s), (234 * $s), (62 * $s))
  if ($size -le 24) {
    # Small sizes: one bold card, so it stays readable in the tray.
    Card $g (128 * $s) (84 * $s) (120 * $s) (118 * $s) (-4) ($s * 2.2) 'photo'
  } else {
    Card $g (84 * $s) (80 * $s) (86 * $s) (102 * $s) (-6) $s 'photo'
    Card $g (173 * $s) (81 * $s) (78 * $s) (108 * $s) (5) $s 'note'
  }
  $g.Dispose(); $bmp }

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

$pngs = foreach ($n in $sizes) {
  $b = Draw $n
  if ($n -eq 256) { $ms = New-Object IO.MemoryStream; $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $b.Save((Join-Path $out 'HangItOut.png')); $bytes = $ms.ToArray() }
  else { $bytes = Dib $b }
  $b.Dispose(); ,$bytes }

# An .ico of PNG images: a header, one directory entry per size, then the data.
$ico = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $ico
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $n = $sizes[$i]; $w.Write([byte]($n % 256)); $w.Write([byte]($n % 256)); $w.Write([byte]0); $w.Write([byte]0)
  $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset); $offset += $pngs[$i].Length }
foreach ($p in $pngs) { $w.Write($p) }
[IO.File]::WriteAllBytes((Join-Path $out 'HangItOut.ico'), $ico.ToArray())
"Wrote $(Join-Path $out 'HangItOut.ico') ($($ico.Length) bytes, $($sizes.Count) sizes)"
