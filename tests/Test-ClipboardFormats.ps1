# Test-ClipboardFormats.ps1 — prove the capture's clipboard formats
# end to end.
#
# AUDIT.md marks the clipboard PNG and DIB data (§4.5) Unverified:
# ClipboardWriter puts the image on the clipboard as a registered
# "PNG" format (lossless, keeps alpha) and as a device-independent
# bitmap (CF_DIB) for every other paste target, but no proof read the
# clipboard after a real capture. This script drives the built exe:
#   1. Copy the built app into a scratch folder with a "data" folder
#      beside the exe (a portable copy: nothing lands in %APPDATA%).
#   2. Empty the clipboard, so nothing stale can satisfy the checks.
#   3. Run one real capture with the clipboard on:
#      --fullscreen --monitor 1 --out <file>.png. It must exit 0.
#      The process is gone before the clipboard is read, so the data
#      must have been rendered onto the clipboard, not promised.
#   4. Read the clipboard through Win32. It must hold both formats:
#      - "PNG": the bytes start with the PNG signature and decode to
#        the capture's exact size.
#      - CF_DIB: a BITMAPINFOHEADER of the capture's exact size, with
#        32 or 24 bits per pixel, and enough pixel bytes behind it.
# The scratch folder is deleted and the clipboard emptied when the
# script ends.
#
# Usage: pwsh -File tests/Test-ClipboardFormats.ps1 [-Executable <path>]
# Exit 0 = the clipboard held both formats.

param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe')
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Executable).Path
$sourceDir = Split-Path $exe
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('snipit-clip-' + [Guid]::NewGuid().ToString('N'))
$portableDir = Join-Path $scratch 'app'
$portableExe = Join-Path $portableDir 'Snipit.exe'
$capturePath = Join-Path $scratch 'capture.png'

Add-Type -AssemblyName PresentationCore
Add-Type -AssemblyName WindowsBase
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

public static class ClipboardReader
{
    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern uint EnumClipboardFormats(uint format);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClipboardFormatName(uint format, System.Text.StringBuilder name, int max);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr mem);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr mem);
    [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr mem);

    public const uint CF_DIB = 8;

    public static uint PngFormat { get { return RegisterClipboardFormat("PNG"); } }

    // Another process (a clipboard manager, the writer itself) may hold the
    // clipboard for a moment; retry the open instead of failing on it.
    private static void Open()
    {
        for (int attempt = 0; attempt < 40; attempt++)
        {
            if (OpenClipboard(IntPtr.Zero)) return;
            Thread.Sleep(50);
        }
        throw new InvalidOperationException("The clipboard stayed locked for 2 s (error " + Marshal.GetLastWin32Error() + ").");
    }

    public static void Clear()
    {
        Open();
        try { if (!EmptyClipboard()) throw new InvalidOperationException("EmptyClipboard failed (error " + Marshal.GetLastWin32Error() + ")."); }
        finally { CloseClipboard(); }
    }

    public static string[] FormatNames()
    {
        var names = new List<string>();
        Open();
        try
        {
            uint f = 0;
            while ((f = EnumClipboardFormats(f)) != 0)
            {
                var sb = new System.Text.StringBuilder(256);
                names.Add(GetClipboardFormatName(f, sb, sb.Capacity) > 0 ? sb.ToString() : ("#" + f));
            }
        }
        finally { CloseClipboard(); }
        return names.ToArray();
    }

    public static bool Has(uint format) { return IsClipboardFormatAvailable(format); }

    public static byte[] Read(uint format)
    {
        Open();
        try
        {
            IntPtr h = GetClipboardData(format);
            if (h == IntPtr.Zero) return null;
            IntPtr p = GlobalLock(h);
            if (p == IntPtr.Zero) return null;
            try
            {
                int size = checked((int)GlobalSize(h).ToUInt64());
                var bytes = new byte[size];
                Marshal.Copy(p, bytes, 0, size);
                return bytes;
            }
            finally { GlobalUnlock(h); }
        }
        finally { CloseClipboard(); }
    }
}
'@

try {
    New-Item -ItemType Directory -Path $portableDir -Force | Out-Null
    Copy-Item -Path (Join-Path $sourceDir '*') -Destination $portableDir -Recurse -Force
    New-Item -ItemType Directory -Path (Join-Path $portableDir 'data') -Force | Out-Null

    [ClipboardReader]::Clear()
    $png = [ClipboardReader]::PngFormat
    if ([ClipboardReader]::Has($png) -or [ClipboardReader]::Has([ClipboardReader]::CF_DIB)) { throw 'The clipboard still holds image data after it was emptied.' }

    $info = [System.Diagnostics.ProcessStartInfo]::new($portableExe)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.WorkingDirectory = $portableDir
    foreach ($item in @('--fullscreen', '--monitor', '1', '--out', $capturePath)) { $info.ArgumentList.Add($item) }
    $child = [System.Diagnostics.Process]::Start($info)
    try {
        $stdout = $child.StandardOutput.ReadToEndAsync()
        $stderr = $child.StandardError.ReadToEndAsync()
        if (-not $child.WaitForExit(60000)) { $child.Kill(); throw 'The capture did not exit within 60 s.' }
        if ($child.ExitCode -ne 0) { throw "The capture exited $($child.ExitCode): $($stdout.Result) $($stderr.Result)" }
    } finally {
        $child.Dispose()
    }

    # The file is the reference for the clipboard image's size.
    $fileFrame = [System.Windows.Media.Imaging.BitmapDecoder]::Create([Uri]::new($capturePath),
        [System.Windows.Media.Imaging.BitmapCreateOptions]::None,
        [System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad).Frames[0]
    $width = $fileFrame.PixelWidth
    $height = $fileFrame.PixelHeight

    $names = [ClipboardReader]::FormatNames()
    $seen = $names -join ', '
    if (-not [ClipboardReader]::Has($png)) { throw "The clipboard has no PNG format after the capture. Formats: $seen" }
    if (-not [ClipboardReader]::Has([ClipboardReader]::CF_DIB)) { throw "The clipboard has no CF_DIB format after the capture. Formats: $seen" }

    # PNG: signature, then a real decode at the capture's size.
    $pngBytes = [ClipboardReader]::Read($png)
    if ($null -eq $pngBytes -or $pngBytes.Length -lt 64) { throw 'The clipboard PNG data is empty.' }
    $sig = [byte[]](0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)
    for ($i = 0; $i -lt $sig.Length; $i++) { if ($pngBytes[$i] -ne $sig[$i]) { throw 'The clipboard PNG data does not start with the PNG signature.' } }
    $ms = [IO.MemoryStream]::new($pngBytes)
    try {
        $clipFrame = [System.Windows.Media.Imaging.BitmapDecoder]::Create($ms,
            [System.Windows.Media.Imaging.BitmapCreateOptions]::PreservePixelFormat,
            [System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad).Frames[0]
    } finally {
        $ms.Dispose()
    }
    if ($clipFrame.PixelWidth -ne $width -or $clipFrame.PixelHeight -ne $height) {
        throw "The clipboard PNG decodes as $($clipFrame.PixelWidth)x$($clipFrame.PixelHeight), not the capture's ${width}x${height}."
    }

    # CF_DIB: a BITMAPINFOHEADER (or a later version) of the same size.
    $dib = [ClipboardReader]::Read([ClipboardReader]::CF_DIB)
    if ($null -eq $dib -or $dib.Length -lt 40) { throw 'The clipboard CF_DIB data is shorter than a BITMAPINFOHEADER.' }
    $headerSize = [BitConverter]::ToUInt32($dib, 0)
    $dibWidth = [BitConverter]::ToInt32($dib, 4)
    $dibHeight = [Math]::Abs([BitConverter]::ToInt32($dib, 8))
    $planes = [BitConverter]::ToUInt16($dib, 12)
    $bpp = [BitConverter]::ToUInt16($dib, 14)
    if ($headerSize -lt 40) { throw "The CF_DIB header size is $headerSize, not a BITMAPINFOHEADER." }
    if ($planes -ne 1) { throw "The CF_DIB header has $planes planes, not 1." }
    if ($bpp -ne 32 -and $bpp -ne 24) { throw "The CF_DIB data is $bpp bits per pixel, not 24 or 32." }
    if ($dibWidth -ne $width -or $dibHeight -ne $height) { throw "The CF_DIB data is ${dibWidth}x${dibHeight}, not the capture's ${width}x${height}." }
    $stride = [int][Math]::Floor(($dibWidth * $bpp + 31) / 32) * 4
    $need = $headerSize + $stride * $dibHeight
    if ($dib.Length -lt $need) { throw "The CF_DIB data holds $($dib.Length) bytes, fewer than the $need its header needs." }

    Write-Host "  formats: $seen"
    Write-Host "  PNG $($pngBytes.Length) B; DIB ${dibWidth}x${dibHeight} ${bpp} bpp, $($dib.Length) B"
    $line = "Clipboard formats: a real capture left PNG and CF_DIB on the clipboard, both ${width}x${height}, readable after the process ended"
    Write-Host $line
    Write-Output "::notice title=Clipboard formats::$line"
    if ($env:GITHUB_STEP_SUMMARY) { "### $line" >> $env:GITHUB_STEP_SUMMARY }
} finally {
    try { [ClipboardReader]::Clear() } catch { }
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
}
