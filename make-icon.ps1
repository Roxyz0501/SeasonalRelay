# Original vector artwork for Seasonal Relay. Render at 3x and downsample for the installer.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$canvas = [Drawing.Bitmap]::new(1536,1536)
$g = [Drawing.Graphics]::FromImage($canvas)
$g.ScaleTransform(3,3)
$g.SmoothingMode = 'AntiAlias'
function ConvertTo-RelayColor([string]$hex) { [Drawing.ColorTranslator]::FromHtml($hex) }
function New-RelayGradient([string]$top,[string]$bottom,[int]$y,[int]$h) {
    [Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Rectangle]::new(0,$y,512,$h),
        (ConvertTo-RelayColor $top),(ConvertTo-RelayColor $bottom),[single]80)
}
function New-RelayShape([int[]]$xy) {
    $pts = for ($i=0; $i -lt $xy.Length; $i+=2) { [Drawing.Point]::new($xy[$i],$xy[$i+1]) }
    $path = [Drawing.Drawing2D.GraphicsPath]::new()
    $path.AddPolygon([Drawing.Point[]]$pts)
    $path
}
function New-RelayTile([int]$inset,[int]$radius) {
    $path = [Drawing.Drawing2D.GraphicsPath]::new()
    $end = 512-$inset-2*$radius
    $d = 2*$radius
    $path.AddArc($inset,$inset,$d,$d,180,90)
    $path.AddArc($end,$inset,$d,$d,270,90)
    $path.AddArc($end,$end,$d,$d,0,90)
    $path.AddArc($inset,$end,$d,$d,90,90)
    $path.CloseFigure()
    $path
}
$night = New-RelayGradient '#19495C' '#101534' 0 512
$sea = New-RelayGradient '#A5FFF2' '#10B4BA' 0 512
$gold = New-RelayGradient '#FFFBCB' '#FFA848' 65 330
$shade = [Drawing.SolidBrush]::new((ConvertTo-RelayColor '#10243D'))
$shine = [Drawing.SolidBrush]::new((ConvertTo-RelayColor '#FFFAE6'))
$tile = New-RelayTile 3 112
$g.FillPath($night,$tile)
$rim = [Drawing.Pen]::new($sea,5)
$g.DrawPath($rim,(New-RelayTile 15 101))
# Two relay arcs around a four-point guiding star.
$orbit = [Drawing.Pen]::new($sea,35)
$orbit.StartCap = 'Round'
$g.DrawArc($orbit,86,86,340,340,166,111)
$g.DrawArc($orbit,86,86,340,340,-14,111)
$g.FillPath($sea,(New-RelayShape @(255,34,343,91,247,136)))
$g.FillPath($sea,(New-RelayShape @(257,478,169,421,265,376)))
foreach ($dot in @(@(387,146,21),@(125,366,21),@(411,182,8),@(101,330,8))) {
    $r = $dot[2]
    $g.FillEllipse($gold,($dot[0]-$r),($dot[1]-$r),(2*$r),(2*$r))
}
$star = New-RelayShape @(256,106,301,211,400,256,301,301,256,406,211,301,112,256,211,211)
$border = [Drawing.Pen]::new($shade,16)
$g.DrawPath($border,$star)
$g.FillPath($gold,$star)
$g.FillPath($shine,(New-RelayShape @(256,106,256,256,211,211)))
$g.FillPath($shine,(New-RelayShape @(400,256,256,256,301,211)))
$g.FillPath($shade,(New-RelayShape @(256,194,305,256,256,318,207,256)))
$g.FillPath($sea,(New-RelayShape @(256,224,278,256,256,288,234,256)))
$out = [Drawing.Bitmap]::new(512,512)
$final = [Drawing.Graphics]::FromImage($out)
$final.InterpolationMode = 'HighQualityBicubic'
$final.DrawImage($canvas,0,0,512,512)
$out.Save((Join-Path $PSScriptRoot 'SeasonalRelay/images/icon.png'),[Drawing.Imaging.ImageFormat]::Png)
foreach ($item in @($final,$out,$star,$border,$orbit,$tile,$rim,$shade,$shine,$gold,$sea,$night,$g,$canvas)) { $item.Dispose() }
