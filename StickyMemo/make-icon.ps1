# App\app.ico 를 다시 만든다.
Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap 256, 256
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = 'AntiAlias'
function New-Round($x, $y, $w, $h, $r) {
  $p = New-Object System.Drawing.Drawing2D.GraphicsPath
  $p.AddArc($x, $y, $r, $r, 180, 90); $p.AddArc($x + $w - $r, $y, $r, $r, 270, 90)
  $p.AddArc($x + $w - $r, $y + $h - $r, $r, $r, 0, 90); $p.AddArc($x, $y + $h - $r, $r, $r, 90, 90)
  $p.CloseFigure(); return $p
}
function New-Fill($hex) { New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml($hex)) }
$g.FillPath((New-Fill '#378ADD'), (New-Round 16 16 224 224 96))
$g.FillPath((New-Fill '#FFFFFF'), (New-Round 52 52 152 152 48))
$g.FillEllipse((New-Fill '#378ADD'), 72, 72, 24, 24)
$g.FillPath((New-Fill '#B5D4F4'), (New-Round 72 112 112 16 16))
$g.FillPath((New-Fill '#042C53'), (New-Round 72 156 112 28 28))
$g.Dispose()
$ms = New-Object System.IO.MemoryStream
$bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
$png = $ms.ToArray()
$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]1)
$w.Write([byte]0); $w.Write([byte]0); $w.Write([byte]0); $w.Write([byte]0)
$w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$png.Length); $w.Write([uint32]22)
$w.Write($png)
[System.IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'App\app.ico'), $out.ToArray())
