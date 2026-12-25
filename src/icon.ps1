# 生成图标：四块矩形树图
Add-Type -AssemblyName System.Drawing; $pngs=@(); $sizes=16,24,32,48,64,128,256
foreach($n in $sizes){ $b=New-Object Drawing.Bitmap $n,$n; $g=[Drawing.Graphics]::FromImage($b); $g.SmoothingMode='AntiAlias'; $k=$n/64.0
 function Box($c,$x,$y,$w,$h,$r){ $x*=$k;$y*=$k;$w*=$k;$h*=$k;$r=[Math]::Max(1,$r*$k); $p=New-Object Drawing.Drawing2D.GraphicsPath; $p.AddArc($x,$y,$r,$r,180,90);$p.AddArc($x+$w-$r,$y,$r,$r,270,90);$p.AddArc($x+$w-$r,$y+$h-$r,$r,$r,0,90);$p.AddArc($x,$y+$h-$r,$r,$r,90,90);$p.CloseFigure(); $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml($c))),$p) }
 Box '#1B1F27' 1 1 62 62 22; Box '#3987E5' 11 11 24 42 6; Box '#8FBCF5' 39 11 14 20 6; Box '#5B9FEC' 39 35 14 18 6
 $m=New-Object IO.MemoryStream; $b.Save($m,[Drawing.Imaging.ImageFormat]::Png); $pngs+=,$m.ToArray() }
$w=New-Object IO.BinaryWriter ([IO.File]::Create("$PSScriptRoot\app.ico")); $w.Write([uint16]0);$w.Write([uint16]1);$w.Write([uint16]$sizes.Count); $o=6+16*$sizes.Count
for($i=0;$i -lt $sizes.Count;$i++){ $s=$sizes[$i]%256; $w.Write([byte]$s);$w.Write([byte]$s);$w.Write([uint16]0);$w.Write([uint16]1);$w.Write([uint16]32);$w.Write([uint32]$pngs[$i].Length);$w.Write([uint32]$o); $o+=$pngs[$i].Length }
foreach($p in $pngs){ $w.Write([byte[]]$p) }; $w.Close()
