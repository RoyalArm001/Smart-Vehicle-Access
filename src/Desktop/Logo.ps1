$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
[xml]$svg=Get-Content svg/Brand.svg -Raw
$images=@()
foreach($n in 16,24,32,48,64,128,256){
 $v=New-Object Windows.Media.DrawingVisual
 $dc=$v.RenderOpen()
 $dc.PushTransform([Windows.Media.ScaleTransform]::new($n/64,$n/64))
 foreach($item in $svg.svg.path){$dc.DrawGeometry([Windows.Media.Brush]$item.fill,$null,[Windows.Media.Geometry]::Parse($item.d))}
 $dc.Pop()
 $dc.Close()
 $bitmap=[Windows.Media.Imaging.RenderTargetBitmap]::new($n,$n,96,96,[Windows.Media.PixelFormats]::Pbgra32)
 $bitmap.Render($v)
 $encoder=New-Object Windows.Media.Imaging.PngBitmapEncoder
 $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
 $ms=New-Object IO.MemoryStream
 $encoder.Save($ms)
 $images+=@([pscustomobject]@{size=$n;bytes=$ms.ToArray()})
}
$w=[IO.BinaryWriter]::new([IO.File]::Create("$PWD\Brand.ico"))
try{
 $w.Write([int16]0)
 $w.Write([int16]1)
 $w.Write([int16]$images.Count)
 $offset=6+16*$images.Count
 foreach($entry in $images){
  $w.Write([int](($entry.size%256)*257))
  $w.Write([int16]1)
  $w.Write([int16]32)
  $w.Write([int]$entry.bytes.Length)
  $w.Write([int]$offset)
  $offset+=$entry.bytes.Length
 }
 foreach($entry in $images){$w.Write([byte[]]$entry.bytes)}
}finally{$w.Close()}
