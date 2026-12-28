param([switch]$MockMix)
# Runs only on an interactive Windows desktop. A small opaque colour swatch
# alternates red/blue for two seconds. Leave the pointer outside that window.
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$ffmpeg = (Get-Command ffmpeg.exe -CommandType Application -ErrorAction Stop).Source
$probe = (Get-Command ffprobe.exe -CommandType Application -ErrorAction Stop).Source
$project = Split-Path -Parent $PSScriptRoot
$sources = @(Get-ChildItem -LiteralPath (Join-Path $project 'src') -Filter '*.cs' -File | ForEach-Object { $_.FullName })
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('Recording test ' + [Guid]::NewGuid().ToString('N'))
$exe = Join-Path $scratch 'TestRecorder.exe'
$report = Join-Path $scratch 'result.txt'
$samples = Join-Path $scratch 'swatches.rgb'
$mockHub = Join-Path $scratch 'HubMock.cs'
$encoder = Join-Path $scratch 'ffmpeg.exe'
$null = New-Item -ItemType Directory -Path $scratch
try {
    # Exercise the same local encoder as the app, keeping the full build for test decoding.
    $local = Join-Path $project 'bin\ffmpeg.exe'
    if (Test-Path -LiteralPath $local) { Copy-Item -LiteralPath $local -Destination $encoder }
    if($MockMix) {
        $hubSource = [IO.File]::ReadAllText((Join-Path $project 'src\Hub.cs'))
        $flags = '!testing && desktopBox.Checked,!testing && micBox.Checked'
        if(-not $hubSource.Contains($flags)) { throw 'Hub signature changed' }
        [IO.File]::WriteAllText($mockHub,$hubSource.Replace($flags,'true,true'),[Text.Encoding]::UTF8)
        $sources = @($sources | Where-Object { [IO.Path]::GetFileName($_) -notin @('AudioInput.cs','Hub.cs') })
        $sources += @($mockHub,(Join-Path $PSScriptRoot 'MockAudioInput.cs'))
    }
    & $compiler /nologo /target:exe /platform:x64 /codepage:65001 /optimize+ /main:SnipasteRecorder.Smoke /r:System.Drawing.dll /r:System.Windows.Forms.dll "/out:$exe" @sources (Join-Path $PSScriptRoot 'Smoke.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Smoke harness compilation failed.' }
    & $exe $scratch
    if ($LASTEXITCODE -eq 77) { throw 'SKIP: requires an unobstructed interactive desktop with per-monitor DPI support.' }
    if ($LASTEXITCODE -ne 0) { throw 'Recording smoke test failed.' }
    $movie = [IO.Path]::GetFullPath([IO.File]::ReadAllText($report))
    if ([IO.Path]::GetDirectoryName($movie) -ne $scratch -or [IO.Path]::GetExtension($movie) -ne '.mp4') {
        throw 'Unexpected recording path.'
    }
    $json = & $probe -v error -show_entries stream=codec_type,codec_name,pix_fmt,width,height,duration:format=duration -of json $movie
    if ($LASTEXITCODE -ne 0) { throw 'ffprobe could not open the output.' }
    $details = ($json -join ' ') | ConvertFrom-Json
    $stream = $details.streams[0]
    $duration = [double]::Parse($details.format.duration, [Globalization.CultureInfo]::InvariantCulture)
    if ($details.streams.Count -ne (1+[int]$MockMix.IsPresent) -or $stream.codec_name -ne 'h264' -or $stream.pix_fmt -ne 'yuv420p' -or
        $stream.width -ne 384 -or $stream.height -ne 216 -or $duration -lt 0.8 -or $duration -gt 12) {
        throw "Unexpected recording metadata. $json"
    }
    & $ffmpeg -v error -nostdin -xerror -i $movie -an -vf 'scale=1:1:flags=area,format=rgb24' -frames:v 512 -c:v rawvideo -f rawvideo $samples
    if ($LASTEXITCODE -ne 0) { throw 'Video decoding failed.' }
    $rgb = [IO.File]::ReadAllBytes($samples)
    $red = 0
    $blue = 0
    for ($i = 0; $i + 2 -lt $rgb.Length; $i += 3) {
        if ([int]$rgb[$i] - [int]$rgb[$i + 2] -gt 85) { ++$red }
        if ([int]$rgb[$i + 2] - [int]$rgb[$i] -gt 85) { ++$blue }
    }
    if ($red -lt 2 -or $blue -lt 2) { throw "Moving test pattern missing. Red $red, blue $blue" }
    if ($MockMix) {
        $audio=$details.streams[1]
        $diff=[Math]::Abs([double]$audio.duration - [double]$stream.duration)
        if ($audio.codec_name -ne 'aac' -or $diff -gt .30) {throw "A/V mismatch: $json"}
        Write-Output "PASS | mixed synthetic AAC | duration difference $diff s"
    }
    Write-Output "PASS | MP4 H.264 yuv420p | 384 x 216 | $duration s | red frames $red | blue frames $blue"
}
finally {
    if ([IO.File]::Exists($report)) {
        $recording = [IO.File]::ReadAllText($report)
        if ([IO.Path]::IsPathRooted($recording) -and [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($recording)) -eq $scratch -and [IO.Path]::GetExtension($recording) -eq '.mp4') {
            [IO.File]::Delete($recording)
        }
    }
    foreach ($ownedFile in @($samples, $report, $exe, $mockHub, $encoder)) { [IO.File]::Delete($ownedFile) }
    if ([IO.Directory]::GetFileSystemEntries($scratch).Count -eq 0) { [IO.Directory]::Delete($scratch, $false) }
    else { Write-Warning "Unrecognized test output left untouched in $scratch" }
}
