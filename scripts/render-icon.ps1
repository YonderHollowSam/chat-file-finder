# SPDX-License-Identifier: MPL-2.0
#requires -Version 7.2
# Draw from a 64-unit vector grid. No external graphics, fonts or network input.
[CmdletBinding()]
param([string]$Destination=(Join-Path $PSScriptRoot '../src/Desktop'))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName WindowsBase,PresentationCore,PresentationFramework
if(!(Test-Path -LiteralPath $Destination -PathType Container)){throw 'Missing output folder'}
function New-HelperFrame([int]$Size){
    $visual=[Windows.Media.DrawingVisual]::new()
    $ctx=$visual.RenderOpen()
    try {
        $ctx.PushTransform([Windows.Media.ScaleTransform]::new($Size/64.0,$Size/64.0))
        function Add-Shape([string]$Color,[string]$Path){
            $ctx.DrawGeometry([Windows.Media.SolidColorBrush]::new([Windows.Media.ColorConverter]::ConvertFromString($Color)),
                $null,[Windows.Media.Geometry]::Parse($Path))
        }
        Add-Shape '#666666' 'M16,1 H48 Q63,1 63,16 V48 Q63,63 48,63 H16 Q1,63 1,48 V16 Q1,1 16,1 Z'
        Add-Shape '#151515' 'M16,2 H48 Q62,2 62,16 V48 Q62,62 48,62 H16 Q2,62 2,48 V16 Q2,2 16,2 Z'
        # Folder tab and chat tail share a silhouette. The two prompt strokes are cutouts.
        Add-Shape '#ACACAC' 'M10,24 V18 Q10,12 16,12 H26 L32,17 H47 Q54,17 54,24 Z'
        Add-Shape '#F8F8F8' 'M10,22 H54 V41 Q54,47 48,47 H32 L21,55 V47 H16 Q10,47 10,41 Z'
        if($Size -le 24){
            Add-Shape '#151515' 'M17,29 L21,25 L32,34 L21,44 L17,40 L24,34 Z M33,37 H46 V42 H33 Z'
        } else {
            Add-Shape '#151515' 'M18,29 L21,26 L31,34.5 L21,43 L18,40 L24.5,34.5 Z M33,38 H46 V42 H33 Z'
        }
        $ctx.Pop()
    } finally {$ctx.Close()}
    $bitmap=[Windows.Media.Imaging.RenderTargetBitmap]::new($Size,$Size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $png=[Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $memory=[IO.MemoryStream]::new()
    try{$png.Save($memory);return ,$memory.ToArray()}finally{$memory.Dispose()}
}
$sizes=16,20,24,32,40,48,64,96,128,256
$frames=@{}
foreach($size in $sizes){$frames[$size]=New-HelperFrame $size}
$stream=[IO.MemoryStream]::new()
$writer=[IO.BinaryWriter]::new($stream)
try{
    $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]$sizes.Count)
    $offset=6+16*$sizes.Count
    foreach($size in $sizes){
        $writer.Write([byte]($size%256));$writer.Write([byte]($size%256))
        $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]32)
        $writer.Write([uint32]$frames[$size].Length);$writer.Write([uint32]$offset)
        $offset+=$frames[$size].Length
    }
    foreach($size in $sizes){$writer.Write([byte[]]$frames[$size])}
    $writer.Flush()
    [IO.File]::WriteAllBytes((Join-Path $Destination 'Graphite.ico'),$stream.ToArray())
    [IO.File]::WriteAllBytes((Join-Path $Destination 'Graphite.png'),$frames[256])
}finally{$writer.Dispose();$stream.Dispose()}
