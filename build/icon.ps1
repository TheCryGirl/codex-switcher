$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$bytes=@()
foreach($n in 16,24,32,48,64,128,256) {
    $b=[Drawing.Bitmap]::new($n,$n)
    $g=[Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode='AntiAlias'
    $g.ScaleTransform($n/128.0,$n/128.0)
    $path=[Drawing.Drawing2D.GraphicsPath]::new()
    $path.AddArc(2,2,58,58,180,90);$path.AddArc(68,2,58,58,270,90)
    $path.AddArc(68,68,58,58,0,90);$path.AddArc(2,68,58,58,90,90)
    $path.CloseFigure()
    $bg=[Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Point]::new(8,8),[Drawing.Point]::new(112,112),[Drawing.Color]::FromArgb(32,105,99),[Drawing.Color]::FromArgb(11,49,51))
    $g.FillPath($bg,$path)
    $p=[Drawing.Pen]::new([Drawing.Color]::FromArgb(158,247,210),11)
    $p.StartCap='Round';$p.EndCap='Round'
    $g.DrawArc($p,24,24,80,80,131,205)
    $p.Color=[Drawing.Color]::White
    $g.DrawArc($p,24,24,80,80,9,90)
    $g.DrawLine($p,64,44,64,66);$g.DrawLine($p,64,66,82,76)
    $g.FillEllipse([Drawing.Brushes]::White,16,72,13,13)
    $ms=[IO.MemoryStream]::new();$b.Save($ms,[Drawing.Imaging.ImageFormat]::Png)
    $bytes+=,[PSCustomObject]@{side=$n;buf=$ms.ToArray()}
    $ms.Dispose();$p.Dispose();$path.Dispose();$bg.Dispose();$g.Dispose();$b.Dispose()
}
$out=[IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot '..\assets\Tongke.ico')))
try {
    $out.Write([uint16]0);$out.Write([uint16]1);$out.Write([uint16]$bytes.Count)
    $ofs=6+16*$bytes.Count
    foreach($im in $bytes){
        $out.Write([byte]($im.side%256));$out.Write([byte]($im.side%256));$out.Write([uint16]0)
        $out.Write([uint16]1);$out.Write([uint16]32);$out.Write([uint32]$im.buf.Length);$out.Write([uint32]$ofs)
        $ofs+=$im.buf.Length
    }
    foreach($im in $bytes){$out.Write([byte[]]$im.buf)}
}finally{$out.Dispose()}
