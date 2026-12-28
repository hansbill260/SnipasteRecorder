$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$bin=Join-Path $PSScriptRoot 'bin'
$null=[System.IO.Directory]::CreateDirectory($bin)
$ico=Join-Path $bin 'Recorder.ico'
$target=Join-Path $bin 'SnipasteRecorder.exe'
$sizes=@(16,24,32,48,64,128,256)
$images=[System.Collections.Generic.List[byte[]]]::new()
foreach ($s in $sizes) {
    $b=[System.Drawing.Bitmap]::new($s,$s)
    $g=[System.Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode=[System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.ScaleTransform($s/64.0,$s/64.0)
    $blue=[System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(37,99,235))
    $line=[System.Drawing.Pen]::new([System.Drawing.Color]::White,4)
    $line.StartCap=$line.EndCap=[System.Drawing.Drawing2D.LineCap]::Round
    $red=[System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255,107,109))
    $g.FillEllipse($blue,0,0,64,64)
    foreach ($i in 1..4) {
        $g.DrawLine($line,13,23,13,13)
        $g.DrawLine($line,13,13,23,13)
        $g.TranslateTransform(64,0)
        $g.RotateTransform(90)
    }
    $g.FillEllipse([System.Drawing.Brushes]::White,19,19,26,26)
    $g.FillEllipse($red,22,22,20,20)
    $memory=[System.IO.MemoryStream]::new()
    $b.Save($memory,[System.Drawing.Imaging.ImageFormat]::Png)
    $images.Add($memory.ToArray())
    $memory.Dispose()
    $line.Dispose()
    $red.Dispose()
    $blue.Dispose()
    $g.Dispose()
    $b.Dispose()
}
$writer=[System.IO.BinaryWriter]::new([System.IO.File]::Create($ico))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $offset=6+16*$sizes.Count
    for ($idx=0;$idx -lt $sizes.Count;$idx++) {
        $d=[byte]($sizes[$idx]%256)
        $writer.Write($d)
        $writer.Write($d)
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$images[$idx].Length)
        $writer.Write([uint32]$offset)
        $offset+=$images[$idx].Length
    }
    foreach($png in $images) { $writer.Write([byte[]]$png) }
} finally { $writer.Dispose() }
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources=@(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' -File | ForEach-Object { $_.FullName })
& $compiler /nologo /platform:x64 /langversion:5 /warnaserror /codepage:65001 /target:winexe /optimize+ "/out:$target" "/win32icon:$ico" /r:System.Drawing.dll /r:System.Windows.Forms.dll @sources
if ($LASTEXITCODE -ne 0) { throw 'C# compilation failed' }
Write-Output $target
