param([string]$Out)
Add-Type -AssemblyName PresentationCore,WindowsBase
# A lens over three measured bars: a ring, a handle-less aperture and stepped readings.
function Draw([int]$s) {
  $v = New-Object Windows.Media.DrawingVisual; $d = $v.RenderOpen()
  $indigo = New-Object Windows.Media.SolidColorBrush ([Windows.Media.Color]::FromRgb(96,106,204))
  $white = New-Object Windows.Media.SolidColorBrush ([Windows.Media.Color]::FromRgb(255,255,255))
  $c = New-Object Windows.Point ($s/2),($s/2)
  $d.DrawEllipse($indigo,$null,$c,$s*0.48,$s*0.48)
  $d.PushClip((New-Object Windows.Media.EllipseGeometry $c,($s*0.37),($s*0.37)))
  $w=$s*0.15; $g=$s*0.07; $x=$s/2-1.5*$w-$g; $h=0.26,0.46,0.66
  for($i=0;$i -lt 3;$i++){ $top=$s*(0.80-$h[$i]); $d.DrawRectangle($white,$null,(New-Object Windows.Rect ([math]::Round($x+$i*($w+$g))),([math]::Round($top)),([math]::Max(1,[math]::Round($w))),($s))) }
  $d.Pop(); $d.Close()
  $b = New-Object Windows.Media.Imaging.RenderTargetBitmap $s,$s,96,96,([Windows.Media.PixelFormats]::Pbgra32); $b.Render($v)
  $e = New-Object Windows.Media.Imaging.PngBitmapEncoder; $e.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($b)); $m = New-Object IO.MemoryStream; $e.Save($m); ,$m.ToArray()
}
$sizes = 16,20,24,32,48,64,256; $imgs = $sizes | % { ,(Draw $_) }
$f = [IO.File]::Create($Out); $w = New-Object IO.BinaryWriter $f
$w.Write([uint16]0);$w.Write([uint16]1);$w.Write([uint16]$sizes.Count); $off=6+16*$sizes.Count
for($i=0;$i -lt $sizes.Count;$i++){ $z=if($sizes[$i] -eq 256){0}else{$sizes[$i]}; $w.Write([byte]$z);$w.Write([byte]$z);$w.Write([byte]0);$w.Write([byte]0);$w.Write([uint16]1);$w.Write([uint16]32);$w.Write([uint32]$imgs[$i].Length);$w.Write([uint32]$off);$off+=$imgs[$i].Length }
foreach($i in $imgs){$w.Write($i)}; $w.Close()
[IO.File]::WriteAllBytes("$Out.png",$imgs[6])
