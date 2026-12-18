param(
    [Parameter(Mandatory)][string]$FfmpegDirectory,
    [Parameter(Mandatory)][string]$EvidenceDirectory
)
$ErrorActionPreference = 'Stop'
$bin = (Resolve-Path -LiteralPath $FfmpegDirectory).Path
$ff = Join-Path $bin 'ffmpeg.exe'
$probe = Join-Path $bin 'ffprobe.exe'
if (!(Test-Path -LiteralPath $ff) -or !(Test-Path -LiteralPath $probe)) {
    throw 'Supply the FFmpeg and ffprobe directory from the pinned Windows bundle.'
}
if (Test-Path -LiteralPath $EvidenceDirectory) { throw 'Choose a new evidence directory.' }
$proof = (New-Item -ItemType Directory -Path $EvidenceDirectory).FullName
$from = Join-Path $proof 'source.mp4'
$silent = Join-Path $proof 'source-silent.mp4'
$colors = 'color=red:s=960x540:r=30:d=1[r];color=green:s=960x540:r=30:d=1[g];color=blue:s=960x540:r=30:d=1[b];[r][g][b]concat=n=3:v=1:a=0'
function AssertExit([int]$ExitCode, [string]$Message) { if ($ExitCode -ne 0) { throw "$Message (exit $ExitCode)" } }
& $ff -n -nostdin -v error -f lavfi -i $colors -f lavfi -i 'sine=frequency=440:sample_rate=48000:duration=3' -c:v libopenh264 -pix_fmt yuv420p -c:a aac $from
AssertExit $LASTEXITCODE 'Could not make the synthetic source'
& $ff -n -nostdin -v error -i $from -map 0:v:0 -c copy -an $silent
AssertExit $LASTEXITCODE 'Could not make the silent source'
$project = Join-Path $PSScriptRoot 'Snipit.WindowsEditorTest\Snipit.WindowsEditorTest.csproj'
dotnet build $project --configuration Release --verbosity quiet
AssertExit $LASTEXITCODE 'Could not build the Windows review test'
$test = Join-Path $PSScriptRoot 'Snipit.WindowsEditorTest\bin\Release\net10.0-windows10.0.19041.0'
# Keep test logs and settings away from the normal Snipit profile.
New-Item -ItemType Directory -Force -Path (Join-Path $test 'data') | Out-Null
$exports = Join-Path $proof 'exports'
& (Join-Path $test 'Snipit.WindowsEditorTest.exe') --recording-review $from $silent $ff $exports
AssertExit $LASTEXITCODE 'Native review test failed'
foreach ($name in @('trimmed.mp4', 'silent-trimmed.mp4')) {
    $exported = Join-Path $exports $name
    $pixels = Join-Path $proof "$name.rgb"
    & $ff -n -nostdin -v error -i $exported -vf 'crop=2:2:480:270,format=rgb24' -f rawvideo $pixels
    AssertExit $LASTEXITCODE 'Could not decode the export'
    $data = [IO.File]::ReadAllBytes($pixels)
    if ($data.Length -ne 360) { throw "$name must contain 30 frames." }
    for ($i = 0; $i -lt $data.Length; $i += 12) {
        if ($data[$i] -gt 25 -or $data[$i+1] -lt 100 -or $data[$i+2] -gt 25) {
            throw "$name retained a frame outside the selected green section."
        }
    }

    $metaText = & $probe -v error -show_entries 'format=duration:stream=codec_name,codec_type,width,height' -of json $exported
    AssertExit $LASTEXITCODE 'Could not inspect the export'
    $meta = ($metaText -join [Environment]::NewLine) | ConvertFrom-Json
    $v = @($meta.streams | Where-Object codec_type -eq 'video')
    $a = @($meta.streams | Where-Object codec_type -eq 'audio')
    if ($v.Count -ne 1 -or $v[0].codec_name -ne 'h264' -or $v[0].width -ne 960 -or $v[0].height -ne 540) {
        throw "$name did not keep the source picture size in an H.264 video stream."
    }
    if (($name -eq 'trimmed.mp4' -and ($a.Count -ne 1 -or $a[0].codec_name -ne 'aac')) -or
        ($name -eq 'silent-trimmed.mp4' -and $a.Count -ne 0)) {
        throw "$name did not preserve whether the source had audio."
    }
    $seconds = [double]::Parse($meta.format.duration, [Globalization.CultureInfo]::InvariantCulture)
    if ([Math]::Abs($seconds - 1.0) -gt 0.05) { throw "$name expected about one second; got $seconds." }
    Write-Output "PASS $name : 30 green frames, no adjacent frames, $seconds seconds, $($a.Count) audio stream(s)."
}
