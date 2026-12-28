# Synthetic inputs only. The production screen input is replaced in a temporary
# source copy. The test build never includes the real audio-device implementation.
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$ffmpeg = (Get-Command ffmpeg.exe -CommandType Application -ErrorAction Stop).Source
$probe = (Get-Command ffprobe.exe -CommandType Application -ErrorAction Stop).Source
$src = Join-Path (Split-Path -Parent $PSScriptRoot) 'src'
$mixer = Join-Path $src 'AudioMixer.cs'
$inputMock = Join-Path $PSScriptRoot 'MockAudioInput.cs'
$capture = [IO.File]::ReadAllText((Join-Path $src 'Capture.cs'))
$screenInput = [regex]'(?s)-probesize 32 -f gdigrab\b.{1,260}?-i desktop\b'
$expected = '-probesize 32 -f gdigrab -framerate {0} -draw_mouse {1} -offset_x {2} -offset_y {3} -video_size {4}x{5} -i desktop'
if ($screenInput.Matches($capture).Count -ne 1 -or ($screenInput.Match($capture).Value -replace '"\s*\+\s*"', '') -cne $expected) {
    throw 'Capture input changed. Aborting before compilation to avoid real screen capture.'
}
# Use a positive, one-millisecond cap. FFmpeg treats 0 as its default 500 ms burst.
$synthetic = $screenInput.Replace($capture, '-re -readrate_initial_burst 0.001 -f lavfi -i testsrc2=size=384x216:rate=30')
if (($synthetic -replace '(?m)//.*$', '') -match '(?i)gdigrab|ddagrab|dshow|wasapi|desktop\b') {
    throw 'Unreplaced device input in the test build.'
}
if (-not [IO.File]::Exists($mixer)) { throw 'Missing AudioMixer.cs' }

function Read-Seconds([string]$number) {
    return [double]::Parse($number, [Globalization.CultureInfo]::InvariantCulture)
}

$scratch = Join-Path ([IO.Path]::GetTempPath()) ('Synthetic AV ' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $scratch
$copy = Join-Path $scratch 'SyntheticCapture.cs'
$exe = Join-Path $scratch 'AudioSmoke.exe'
$knownFiles = @($exe, $copy)
try {
    [IO.File]::WriteAllText($copy, $synthetic, [Text.Encoding]::UTF8)
    & $compiler /nologo /target:exe /platform:x64 /codepage:65001 /optimize+ /main:SnipasteRecorder.AudioSmoke /r:System.Drawing.dll /r:System.Windows.Forms.dll "/out:$exe" $copy $mixer $inputMock
    if ($LASTEXITCODE -ne 0) { throw 'Synthetic test compilation failed.' }
    $modes = @('silent', 'system', 'microphone', 'mixed')
    foreach ($flags in 0..3) {
        $mode = $modes[$flags]
        $video = Join-Path $scratch "$mode.mp4"
        $pcm = Join-Path $scratch "$mode.pcm"
        $knownFiles += @($video, $pcm)
        & $exe record $flags $ffmpeg $video
        if ($LASTEXITCODE -ne 0) { throw "Synthetic recording failed for $mode." }
        $json = & $probe -v error -show_entries stream=codec_type,codec_name,width,height,start_time,duration,sample_rate,channels -of json $video
        if ($LASTEXITCODE -ne 0) { throw "MP4 probe failed for $mode." }
        $info = ($json -join ' ') | ConvertFrom-Json
        $v = @($info.streams | Where-Object { $_.codec_type -eq 'video' })
        $a = @($info.streams | Where-Object { $_.codec_type -eq 'audio' })
        if ($v.Count -ne 1 -or $v[0].width -ne 384 -or $v[0].height -ne 216 -or $v[0].codec_name -ne 'h264' -or
            $a.Count -ne [int]($flags -ne 0) -or $info.streams.Count -ne (1 + $a.Count)) {
            throw "Unexpected streams in $mode. $json"
        }
        $videoSec = Read-Seconds $v[0].duration
        if ($videoSec -lt 1.8 -or $videoSec -gt 8.0) { throw "Unexpected $mode video duration $videoSec." }
        if ($flags -eq 0) {
            Write-Output "PASS silent | video $videoSec s | no audio"
            continue
        }
        if ($a[0].codec_name -ne 'aac' -or [int]$a[0].sample_rate -ne 48000 -or $a[0].channels -ne 2) {
            throw "Expected one 48 kHz stereo AAC stream in $mode. $json"
        }
        $audioSec = Read-Seconds $a[0].duration
        $startDiff = (Read-Seconds $a[0].start_time) - (Read-Seconds $v[0].start_time)
        $endDiff = $startDiff + $audioSec - $videoSec
        if ([Math]::Abs($startDiff) -gt 0.25 -or [Math]::Abs($endDiff) -gt 0.35) {
            throw "A/V timing mismatch for $mode. $json"
        }
        & $ffmpeg -v error -nostdin -xerror -i $video -map 0:a:0 -vn -c:a pcm_f32le -f f32le $pcm
        if ($LASTEXITCODE -ne 0) { throw "Audio decode failed for $mode." }
        & $exe check $flags $pcm
        if ($LASTEXITCODE -ne 0) { throw "Tone analysis failed for $mode." }
        Write-Output ("PASS {0} | video {1:F3}s | audio {2:F3}s | start/end difference {3:F3}/{4:F3}s" -f $mode, $videoSec, $audioSec, $startDiff, $endDiff)
    }
}
finally {
    foreach ($file in $knownFiles) { [IO.File]::Delete($file) }
    if ([IO.Directory]::GetFileSystemEntries($scratch).Count -eq 0) { [IO.Directory]::Delete($scratch, $false) }
    else { Write-Warning "Unrecognized files left untouched in $scratch" }
}
