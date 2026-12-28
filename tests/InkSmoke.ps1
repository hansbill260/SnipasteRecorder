param([switch]$CompileOnly, [switch]$Overlap)
# With no arguments this briefly records ONLY the center of an opaque blue test
# swatch. Keep the pointer outside the swatch. No desktop sound or microphone.
# -Overlap places the actual annotation toolbar over the swatch for the entire
# recording and uses its undo/redo commands. -CompileOnly never starts the test.
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$sources = @(Get-ChildItem -LiteralPath (Join-Path $project 'src') -Filter '*.cs' -File | ForEach-Object { $_.FullName })
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$encoder = Join-Path $project 'bin\ffmpeg.exe'
if (-not $CompileOnly) {
    $probe = (Get-Command ffprobe.exe -CommandType Application -ErrorAction Stop).Source
    $decoder = (Get-Command ffmpeg.exe -CommandType Application -ErrorAction Stop).Source
    if (-not (Test-Path -LiteralPath $encoder -PathType Leaf)) { $encoder = $decoder }
}

$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$folderName = 'RecorderInkSmoke-' + [Guid]::NewGuid().ToString('N')
$scratch = Join-Path $tempRoot $folderName
$exe = Join-Path $scratch 'InkSmoke.exe'
$movie = Join-Path $scratch 'ink.mp4'
$samples = Join-Path $scratch 'sample.rgb'
$null = New-Item -ItemType Directory -Path $scratch
try {
    & $compiler /nologo /target:exe /langversion:5 /platform:x64 /codepage:65001 /optimize+ /main:SnipasteRecorder.InkSmoke /r:System.Drawing.dll /r:System.Windows.Forms.dll "/out:$exe" @sources (Join-Path $PSScriptRoot 'InkSmoke.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Ink smoke harness compilation failed.' }
    if ($CompileOnly) { Write-Output 'PASS | harness compiled, no window opened or recording started'; return }

    if ($Overlap) { & $exe $encoder $scratch --overlap }
    else { & $exe $encoder $scratch }
    if ($LASTEXITCODE -eq 77) { throw 'SKIP: requires an unobstructed interactive desktop and the pointer outside the swatch.' }
    if ($LASTEXITCODE -ne 0) { throw 'Ink smoke recording failed.' }
    $json = & $probe -v error -show_entries stream=codec_type,codec_name,pix_fmt,width,height:format=duration -of json $movie
    if ($LASTEXITCODE -ne 0) { throw 'Cannot probe ink movie.' }
    $info = ($json -join ' ') | ConvertFrom-Json
    $stream = $info.streams[0]
    $duration = [double]::Parse($info.format.duration, [Globalization.CultureInfo]::InvariantCulture)
    if ($info.streams.Count -ne 1 -or $stream.codec_type -ne 'video' -or $stream.codec_name -ne 'h264' -or
        $stream.width -ne 384 -or $stream.height -ne 216 -or $stream.pix_fmt -ne 'yuv420p' -or
        $duration -lt 1 -or $duration -gt 12) { throw "Unexpected output. $json" }

    # Decode at 1/4 scale to average out subpixel edges and H.264 chroma rounding.
    & $decoder -v error -nostdin -xerror -i $movie -an -vf 'scale=96:54:flags=area,format=rgb24' -frames:v 180 -c:v rawvideo -f rawvideo $samples
    if ($LASTEXITCODE -ne 0) { throw 'Ink test video decoding failed.' }
    $rgb = [IO.File]::ReadAllBytes($samples)
    $stride = 96 * 54 * 3
    if ($rgb.Length % $stride -ne 0) { throw 'Incomplete raw RGB frame.' }
    # One pixel at the center of each red edge plus two clear corners and the blue interior.
    $edges = @((10*96+48), (44*96+48), (27*96+16), (27*96+80))
    $blueOnly = @((3*96+3), (50*96+92), (27*96+48))
    if ($Overlap) {
        # This entire band lies under the visible palette in native pixels.
        # Check six more red strokes and 39 clear points on every encoded frame.
        foreach ($row in @(23, 25, 30)) {
            $edges += @(($row*96+16), ($row*96+80))
            foreach ($column in 6..18) { $blueOnly += ($row*96 + 4*$column) }
        }
    }
    $first = 0
    $undo = 0
    $redo = 0
    for ($frame = 0; $frame -lt $rgb.Length; $frame += $stride) {
        foreach ($point in $blueOnly) {
            $i = $frame + 3 * $point
            if ([int]$rgb[$i+2] - [int]$rgb[$i] -lt 120) { throw 'Background of test pattern changed.' }
        }
        $red = 0
        $blue = 0
        foreach ($point in $edges) {
            $i = $frame + 3 * $point
            $dominance = [int]$rgb[$i] - [int]$rgb[$i+2]
            if ($dominance -gt 100 -and $rgb[$i] -gt 165) { ++$red }
            if ($dominance -lt -120) { ++$blue }
        }
        if ($Overlap -and $red -ne $edges.Count -and $blue -ne $edges.Count) {
            throw 'Toolbar or other unexpected pixels obscured a rectangle edge.'
        }
        if ($red -eq $edges.Count) {
            if ($undo -ge 2) { ++$redo } else { ++$first }
        }
        elseif ($blue -eq $edges.Count -and $first -ge 2 -and $redo -eq 0) { ++$undo }
    }
    if ($first -lt 2 -or $undo -lt 2 -or $redo -lt 2) {
        throw "No complete red rectangle / undo / redo sequence. Frame counts: $first / $undo / $redo"
    }
    Write-Output "PASS | 384x216 H.264 silent, $duration s | red rectangle $first, undo $undo, redo $redo | bar survived editor disposal"
    if ($Overlap) { Write-Output 'PASS | visible toolbar accepted actions and was excluded from the video' }
}
finally {
    # Only three exact files in this invocation's new, direct child of TEMP are ours.
    $dir = Get-Item -LiteralPath $scratch -Force
    if ($dir.Parent.FullName -ne $tempRoot -or $dir.Name -ne $folderName -or
        ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected test directory. Cleanup refused.' }
    foreach ($path in @($samples, $movie, $exe)) {
        if ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($path)) -ne $dir.FullName) { throw 'Unexpected test file path.' }
        [IO.File]::Delete($path)
    }
    if ([IO.Directory]::GetFileSystemEntries($dir.FullName).Count -eq 0) { [IO.Directory]::Delete($dir.FullName, $false) }
    else { Write-Warning "Unrecognized files left untouched in $scratch" }
}
