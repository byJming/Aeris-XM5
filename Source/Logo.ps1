$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$dest=Join-Path (Split-Path -Parent $PSScriptRoot) '.build'
$sizes=16,20,24,32,40,48,64,96,128,256
$ms=[IO.MemoryStream]::new()
$bw=[IO.BinaryWriter]::new($ms)
$bw.Write([uint16]0);$bw.Write([uint16]1);$bw.Write([uint16]$sizes.Length)
$offset=6+16*$sizes.Length
$frames=@()
foreach($s in $sizes){
    $bmp=[Drawing.Bitmap]::new($s,$s); $g=[Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode='AntiAlias'
    $g.ScaleTransform($s/100.0,$s/100.0)
    $shape=[Drawing.Drawing2D.GraphicsPath]::new()
    foreach($arc in @(@(1,1,180),@(47,1,270),@(47,47,0),@(1,47,90))){$shape.AddArc([int]$arc[0],[int]$arc[1],52,52,[int]$arc[2],90)}
    $shape.CloseFigure()
    $rect=[Drawing.RectangleF]::new(0,0,100,100)
    $fill=[Drawing.Drawing2D.LinearGradientBrush]::new($rect,[Drawing.Color]::FromArgb(173,168,255),[Drawing.Color]::FromArgb(89,68,203),65)
    $g.FillPath($fill,$shape)
    $pen=[Drawing.Pen]::new([Drawing.Color]::White,8)
    $pen.StartCap='Round';$pen.EndCap='Round'
    for($i=0;$i -lt 5;$i++){
        $y=@(9,20,29,17,7)[$i]
        $g.DrawLine($pen,22+14*$i,50-$y,22+14*$i,50+$y)
    }
    $out=[IO.MemoryStream]::new()
    $bmp.Save($out,[Drawing.Imaging.ImageFormat]::Png)
    $frames+=,($out.ToArray())
    $bw.Write([byte]($s%256));$bw.Write([byte]($s%256));$bw.Write([uint16]0);$bw.Write([uint16]1);$bw.Write([uint16]32)
    $bw.Write([int]$out.Length);$bw.Write([int]$offset);$offset+=$out.Length
    $out.Dispose();$pen.Dispose();$fill.Dispose();$shape.Dispose();$g.Dispose();$bmp.Dispose()
}
foreach($fr in $frames){$bw.Write([byte[]]$fr)}
[IO.File]::WriteAllBytes("$dest\Aeris.ico",$ms.ToArray())
$bw.Dispose();$ms.Dispose()
