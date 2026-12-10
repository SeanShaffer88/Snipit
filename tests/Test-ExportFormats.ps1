# Test-ExportFormats.ps1 — prove the still-image encoders end to end.
#
# AUDIT.md marks the BMP, GIF and TIFF encoders Unverified on Windows:
# the format choice is proven headless (ImageFormats), but no proof
# ran a real capture through the WPF encoders and read the file back.
# This script drives the built exe on the runner:
#   1. Copy the built app into a scratch folder with a "data" folder
#      beside the exe (a portable copy: settings and logs stay in the
#      scratch folder, nothing lands in %APPDATA%).
#   2. Read monitor 1's size from --list-monitors.
#   3. For each format — PNG, JPEG, BMP, GIF, TIFF — run one real
#      capture: --fullscreen --monitor 1 --no-clipboard --out <file>.
#      It must exit 0 and print the path it wrote.
#   4. Each file must carry its format's signature in its first
#      bytes (and the BMP its own length in its header, the JPEG its
#      end-of-image marker).
#   5. Each file must open in two independent decoders — WIC (the
#      WPF BitmapDecoder) and GDI+ (System.Drawing) — and both must
#      report the monitor's exact pixel size.
#   6. The output folder must hold exactly the five files: the
#      atomic write leaves no temp file behind.
# The scratch folder is deleted when the script ends.
#
# Usage: pwsh -File tests/Test-ExportFormats.ps1 [-Executable <path>]
# Exit 0 = every encoder wrote a file its decoders accept.

param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe')
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Executable).Path
$sourceDir = Split-Path $exe
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('snipit-export-' + [Guid]::NewGuid().ToString('N'))
$portableDir = Join-Path $scratch 'app'
$outDir = Join-Path $scratch 'out'
$portableExe = Join-Path $portableDir 'Snipit.exe'

Add-Type -AssemblyName PresentationCore
Add-Type -AssemblyName WindowsBase
Add-Type -AssemblyName System.Drawing

function Invoke-Snipit([string[]]$CliArgs, [int]$TimeoutMs = 60000) {
    $info = [System.Diagnostics.ProcessStartInfo]::new($portableExe)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.WorkingDirectory = $portableDir
    foreach ($item in $CliArgs) { $info.ArgumentList.Add($item) }
    $child = [System.Diagnostics.Process]::Start($info)
    try {
        $stdout = $child.StandardOutput.ReadToEndAsync()
        $stderr = $child.StandardError.ReadToEndAsync()
        if (-not $child.WaitForExit($TimeoutMs)) {
            $child.Kill()
            throw ('Snipit did not exit: ' + ($CliArgs -join ' '))
        }
        return @{
            ExitCode = $child.ExitCode
            Stdout = $stdout.GetAwaiter().GetResult().Trim()
            Stderr = $stderr.GetAwaiter().GetResult().Trim()
        }
    } finally {
        $child.Dispose()
    }
}

function Test-Prefix([byte[]]$bytes, [byte[]]$prefix) {
    if ($bytes.Length -lt $prefix.Length) { return $false }
    for ($i = 0; $i -lt $prefix.Length; $i++) { if ($bytes[$i] -ne $prefix[$i]) { return $false } }
    return $true
}

function Assert-Signature([string]$format, [byte[]]$bytes) {
    switch ($format) {
        'png' {
            if (-not (Test-Prefix $bytes ([byte[]](0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)))) { throw 'The PNG file does not start with the PNG signature.' }
        }
        'jpg' {
            if (-not (Test-Prefix $bytes ([byte[]](0xFF, 0xD8, 0xFF)))) { throw 'The JPEG file does not start with the SOI marker (FF D8 FF).' }
            if ($bytes[$bytes.Length - 2] -ne 0xFF -or $bytes[$bytes.Length - 1] -ne 0xD9) { throw 'The JPEG file does not end with the EOI marker (FF D9).' }
        }
        'bmp' {
            if (-not (Test-Prefix $bytes ([byte[]](0x42, 0x4D)))) { throw 'The BMP file does not start with "BM".' }
            $declared = [BitConverter]::ToUInt32($bytes, 2)
            if ($declared -ne $bytes.Length) { throw "The BMP header declares $declared bytes but the file holds $($bytes.Length)." }
        }
        'gif' {
            $head = [Text.Encoding]::ASCII.GetString($bytes, 0, 6)
            if ($head -ne 'GIF89a' -and $head -ne 'GIF87a') { throw "The GIF file starts with '$head', not GIF87a/GIF89a." }
            if ($bytes[$bytes.Length - 1] -ne 0x3B) { throw 'The GIF file does not end with the trailer byte (0x3B).' }
        }
        'tif' {
            $le = Test-Prefix $bytes ([byte[]](0x49, 0x49, 0x2A, 0x00))
            $be = Test-Prefix $bytes ([byte[]](0x4D, 0x4D, 0x00, 0x2A))
            if (-not ($le -or $be)) { throw 'The TIFF file does not start with II*\0 or MM\0*.' }
        }
    }
}

function Read-WicSize([string]$path) {
    $fs = [IO.File]::OpenRead($path)
    try {
        $decoder = [System.Windows.Media.Imaging.BitmapDecoder]::Create($fs,
            [System.Windows.Media.Imaging.BitmapCreateOptions]::PreservePixelFormat,
            [System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad)
        if ($decoder.Frames.Count -lt 1) { throw "WIC decoded no frame from $path." }
        $frame = $decoder.Frames[0]
        # Pull every pixel through the decoder, not just the header.
        $stride = [int](($frame.PixelWidth * $frame.Format.BitsPerPixel + 7) / 8)
        $pixels = [byte[]]::new($stride * $frame.PixelHeight)
        $frame.CopyPixels($pixels, $stride, 0)
        return @{ Width = $frame.PixelWidth; Height = $frame.PixelHeight; Codec = $decoder.CodecInfo.FriendlyName; Format = $frame.Format.ToString() }
    } finally {
        $fs.Dispose()
    }
}

function Read-GdiSize([string]$path) {
    $img = [System.Drawing.Image]::FromFile($path)
    try {
        # Force a full decode: GDI+ reads lazily until the pixels are used.
        $bmp = [System.Drawing.Bitmap]::new($img)
        try { $null = $bmp.GetPixel([int]($bmp.Width / 2), [int]($bmp.Height / 2)) } finally { $bmp.Dispose() }
        return @{ Width = $img.Width; Height = $img.Height; Format = $img.RawFormat.Guid }
    } finally {
        $img.Dispose()
    }
}

$gdiFormats = @{
    png = [System.Drawing.Imaging.ImageFormat]::Png.Guid
    jpg = [System.Drawing.Imaging.ImageFormat]::Jpeg.Guid
    bmp = [System.Drawing.Imaging.ImageFormat]::Bmp.Guid
    gif = [System.Drawing.Imaging.ImageFormat]::Gif.Guid
    tif = [System.Drawing.Imaging.ImageFormat]::Tiff.Guid
}

try {
    New-Item -ItemType Directory -Path $portableDir -Force | Out-Null
    Copy-Item -Path (Join-Path $sourceDir '*') -Destination $portableDir -Recurse -Force
    New-Item -ItemType Directory -Path (Join-Path $portableDir 'data') -Force | Out-Null
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null

    $list = Invoke-Snipit @('--list-monitors') 10000
    if ($list.ExitCode -ne 0) { throw "--list-monitors exited $($list.ExitCode): $($list.Stderr)" }
    $monitor = (ConvertFrom-Json -InputObject $list.Stdout).monitors | Where-Object { $_.index -eq 1 }
    if ($null -eq $monitor) { throw 'No monitor 1 in --list-monitors.' }
    $width = [int]$monitor.width
    $height = [int]$monitor.height

    $report = @()
    foreach ($format in @('png', 'jpg', 'bmp', 'gif', 'tif')) {
        $path = Join-Path $outDir "capture.$format"
        $run = Invoke-Snipit @('--fullscreen', '--monitor', '1', '--no-clipboard', '--out', $path)
        if ($run.ExitCode -ne 0) { throw "The $format capture exited $($run.ExitCode): $($run.Stdout) $($run.Stderr)" }
        if (-not [string]::Equals([IO.Path]::GetFullPath($run.Stdout), $path, [StringComparison]::OrdinalIgnoreCase)) {
            throw "The $format capture printed '$($run.Stdout)', not the requested path."
        }
        if (-not (Test-Path -LiteralPath $path)) { throw "The $format capture wrote no file." }

        $bytes = [IO.File]::ReadAllBytes($path)
        if ($bytes.Length -lt 64) { throw "The $format file is only $($bytes.Length) bytes." }
        Assert-Signature $format $bytes

        $wic = Read-WicSize $path
        if ($wic.Width -ne $width -or $wic.Height -ne $height) {
            throw "WIC decoded the $format file as $($wic.Width)x$($wic.Height), not the monitor's ${width}x${height}."
        }
        $gdi = Read-GdiSize $path
        if ($gdi.Width -ne $width -or $gdi.Height -ne $height) {
            throw "GDI+ decoded the $format file as $($gdi.Width)x$($gdi.Height), not the monitor's ${width}x${height}."
        }
        if ($gdi.Format -ne $gdiFormats[$format]) { throw "GDI+ read the $format file as a different format ($($gdi.Format))." }

        $report += "$format $($bytes.Length) B ($($wic.Codec), $($wic.Format))"
    }

    $left = @(Get-ChildItem -LiteralPath $outDir -Force | ForEach-Object { $_.Name } | Sort-Object)
    $expected = @('capture.bmp', 'capture.gif', 'capture.jpg', 'capture.png', 'capture.tif')
    if (($left -join ',') -ne ($expected -join ',')) { throw "The output folder holds '$($left -join ', ')', not exactly the five captures (an atomic write left a file behind)." }

    $report | ForEach-Object { Write-Host "  $_" }
    $line = "Export formats: PNG, JPEG, BMP, GIF and TIFF captures at ${width}x${height} carry their signatures and decode in WIC and GDI+"
    Write-Host $line
    Write-Output "::notice title=Export formats::$line"
    if ($env:GITHUB_STEP_SUMMARY) { "### $line" >> $env:GITHUB_STEP_SUMMARY }
} finally {
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
}
