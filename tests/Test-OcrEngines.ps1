# Test-OcrEngines.ps1 — prove the OCR engine path end to end.
#
# The engine choice (Settings), the LensText fallback, and the engine
# name in the result are logic-tested in the self-test. This proof runs
# the real path on a real screen: a window with known text, a capture of
# its rectangle, OCR, and the text on the clipboard, read back after the
# reading process has ended.
#   1. A portable copy (a "data" folder beside the exe; nothing lands
#      in %APPDATA%):
#      a. Default settings: the read must name Windows OCR, and the
#         clipboard must hold the shown text.
#      b. LensText picked, with an empty LensText folder: the read must
#         still give the text, and the notice must be the exact fallback
#         text ("LensText failed. Windows OCR read this capture.").
#      c. LensText picked, with a real bundle: only when the
#         SNIPIT_LENSTEXT_DIR environment variable names a folder that
#         holds lenstext.dll. Without a bundle this leg is skipped with
#         its reason printed, never faked.
#   2. An installed copy (the real Setup, silent install and silent
#      uninstall): the Windows OCR read must hold as in 1a.
# The drag itself is a mouse gesture over the overlay; no repo proof
# drives it, and this proof does not fake one. The rectangle form used
# here runs the same capture, routed OCR, and clipboard code as Text
# mode (Program --text-test). The drag-box gesture stays Unverified.
#
# Usage: pwsh -File tests/Test-OcrEngines.ps1 [-Executable <path>]
# Exit 0 = every leg that ran held.

param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe')
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$exe = (Resolve-Path -LiteralPath $Executable).Path
$sourceDir = Split-Path $exe
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('snipit-ocr-' + [Guid]::NewGuid().ToString('N'))
$portableDir = Join-Path $scratch 'app'
$portableExe = Join-Path $portableDir 'Snipit.exe'
$rect = '80,80,1100,360'
$expectedWord = 'SNIPIT'
$fallbackText = 'LensText failed. Windows OCR read this capture.'

Add-Type -AssemblyName PresentationFramework
Add-Type -AssemblyName PresentationCore
Add-Type -AssemblyName WindowsBase
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Threading;

public static class ClipboardText
{
    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr GetClipboardData(uint format);

    public const uint CF_UNICODETEXT = 13;

    private static void Open()
    {
        for (int attempt = 0; attempt < 40; attempt++)
        {
            if (OpenClipboard(IntPtr.Zero)) return;
            Thread.Sleep(50);
        }
        throw new InvalidOperationException("The clipboard stayed locked for 2 s.");
    }

    public static void Clear()
    {
        Open();
        try { if (!EmptyClipboard()) throw new InvalidOperationException("EmptyClipboard failed."); }
        finally { CloseClipboard(); }
    }

    public static string ReadText()
    {
        if (!IsClipboardFormatAvailable(CF_UNICODETEXT)) return null;
        Open();
        try
        {
            IntPtr h = GetClipboardData(CF_UNICODETEXT);
            if (h == IntPtr.Zero) return null;
            return Marshal.PtrToStringUni(h);
        }
        finally { CloseClipboard(); }
    }
}
'@

function Invoke-SnipitProof([string]$exePath, [string]$workDir, [string[]]$arguments) {
    [ClipboardText]::Clear()
    $info = [System.Diagnostics.ProcessStartInfo]::new($exePath)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.WorkingDirectory = $workDir
    foreach ($item in $arguments) { $info.ArgumentList.Add($item) }
    $child = [System.Diagnostics.Process]::Start($info)
    try {
        $stdout = $child.StandardOutput.ReadToEndAsync()
        $stderr = $child.StandardError.ReadToEndAsync()
        if (-not $child.WaitForExit(120000)) { $child.Kill(); throw 'The text read did not exit within 120 s.' }
        return @{ Code = $child.ExitCode; Out = $stdout.Result; Err = $stderr.Result }
    } finally {
        $child.Dispose()
    }
}

function Invoke-TextTest([string]$exePath, [string]$workDir) {
    Invoke-SnipitProof $exePath $workDir @('--text-test', $rect)
}

function Assert-Masked([string]$baselinePath, [string]$maskedPath, [string]$leg) {
    function Read-FixturePixels([string]$path) {
        $source = [System.Windows.Media.Imaging.BitmapDecoder]::Create(
            [Uri]::new($path), [System.Windows.Media.Imaging.BitmapCreateOptions]::None,
            [System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad).Frames[0]
        $image = [System.Windows.Media.Imaging.FormatConvertedBitmap]::new(
            $source, [System.Windows.Media.PixelFormats]::Bgra32, $null, 0)
        $region = [System.Windows.Int32Rect]::new(80, 80, [Math]::Min(1100, $image.PixelWidth - 80), [Math]::Min(360, $image.PixelHeight - 80))
        $pixels = [byte[]]::new($region.Width * $region.Height * 4)
        $image.CopyPixels($region, $pixels, $region.Width * 4, 0)
        return ,$pixels
    }
    $before = Read-FixturePixels $baselinePath
    $after = Read-FixturePixels $maskedPath
    $covered = 0
    for ($i = 0; $i -lt $after.Length; $i += 4) {
        if ($before[$i] -gt 240 -and $before[$i + 1] -gt 240 -and $before[$i + 2] -gt 240 -and
            $after[$i] -lt 12 -and $after[$i + 1] -lt 12 -and $after[$i + 2] -lt 12 -and $after[$i + 3] -eq 255) {
            $covered++
        }
    }
    if ($covered -lt 300) { throw "$leg did not cover the known private text. Covered pixels seen: $covered." }
    Write-Host "  $leg covered $covered previously white pixels in the synthetic window."
}
function Protect-WorkflowText([string]$text) {
    if ($null -eq $text) { return '' }
    return $text.Replace('%', '%25').Replace("`r", '%0D').Replace("`n", '%0A')
}

function Assert-Read([hashtable]$run, [string]$wantEngine, [string]$wantNotice, [string]$leg) {
    if ($run.Code -ne 0) {
        # Annotations are the one part of a failed step that stays
        # readable without the job log, so name the leg and its output.
        Write-Output "::error title=OCR leg failed::$(Protect-WorkflowText "$leg exited $($run.Code): $($run.Out) $($run.Err)")"
        throw "$leg exited $($run.Code): $($run.Out) $($run.Err)"
    }
    if ($run.Out -notmatch [regex]::Escape("engine=$wantEngine")) { throw "$leg did not name the engine '$wantEngine'. Output: $($run.Out)" }
    if ($run.Out -notmatch [regex]::Escape("notice=$wantNotice")) { throw "$leg did not give the notice '$wantNotice'. Output: $($run.Out)" }
    $clip = [ClipboardText]::ReadText()
    if ($null -eq $clip) { throw "$leg left no text on the clipboard." }
    if ($clip -notmatch $expectedWord) { throw "$leg clipboard text does not hold '$expectedWord'. It holds: $clip" }
    Write-Host "  $leg ok (clipboard: $($clip.Trim()))"
}

# The known-text window lives on an STA runspace with its own dispatcher.
$sync = [hashtable]::Synchronized(@{})
$runspace = [runspacefactory]::CreateRunspace()
$runspace.ApartmentState = 'STA'
$runspace.ThreadOptions = 'ReuseThread'
$runspace.Open()
$runspace.SessionStateProxy.SetVariable('sync', $sync)
$ps = [powershell]::Create()
$ps.Runspace = $runspace
[void]$ps.AddScript({
    Add-Type -AssemblyName PresentationFramework
    $win = [System.Windows.Window]::new()
    $win.Title = 'Snipit OCR proof'
    $win.Left = 80; $win.Top = 80; $win.Width = 1100; $win.Height = 360
    $win.WindowStartupLocation = 'Manual'
    $win.Topmost = $true
    $win.Background = [System.Windows.Media.Brushes]::White
    $tb = [System.Windows.Controls.TextBlock]::new()
    $tb.Text = ("SNIPIT OCR PROOF" + [Environment]::NewLine + "alice@example.com")
    $tb.FontSize = 72
    $tb.FontFamily = [System.Windows.Media.FontFamily]::new('Segoe UI')
    $tb.Foreground = [System.Windows.Media.Brushes]::Black
    $tb.HorizontalAlignment = 'Center'
    $tb.VerticalAlignment = 'Center'
    $win.Content = $tb
    $sync.Dispatcher = [System.Windows.Threading.Dispatcher]::CurrentDispatcher
    [void]$win.Show()
    $sync.Ready = $true
    [System.Windows.Threading.Dispatcher]::Run()
})
$handle = $ps.BeginInvoke()

try {
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    while (-not $sync.Ready) {
        if ([DateTime]::UtcNow -gt $deadline) { throw 'The proof text window did not open within 30 s.' }
        Start-Sleep -Milliseconds 250
    }
    Start-Sleep -Seconds 2   # let the window paint before the first capture

    # ---- Portable copy -------------------------------------------------
    New-Item -ItemType Directory -Path $portableDir -Force | Out-Null
    Copy-Item -Path (Join-Path $sourceDir '*') -Destination $portableDir -Recurse -Force
    $dataDir = Join-Path $portableDir 'data'
    New-Item -ItemType Directory -Path $dataDir -Force | Out-Null
    $settingsPath = Join-Path $dataDir 'settings.json'

    $run = Invoke-TextTest $portableExe $portableDir
    Assert-Read $run 'Windows OCR' 'Windows OCR read this capture.' 'portable, Windows OCR'

    $baseline = Join-Path $scratch 'baseline.png'
    $one = Join-Path $scratch 'one.png'
    $intervalOutput = Join-Path $scratch 'interval'
    $null = Invoke-SnipitProof $portableExe $portableDir @('--fullscreen', '--monitor', '1', '--no-clipboard', '--out', $baseline)
    @{ RedactAfterCapture = $true; CopyTextAfterCapture = $true } | ConvertTo-Json | Set-Content -LiteralPath $settingsPath -Encoding UTF8
    $once = Invoke-SnipitProof $portableExe $portableDir @('--fullscreen', '--monitor', '1', '--no-clipboard', '--out', $one)
    if ($once.Code -ne 0 -or $once.Err -notmatch 'item\(s\).*email') {
        throw "One-time CLI capture did not report confirmed redaction. Exit $($once.Code): $($once.Err)"
    }
    if ($null -ne [ClipboardText]::ReadText()) { throw 'One-time CLI --no-clipboard wrote private text.' }
    Assert-Masked $baseline $one 'one-time CLI still'
    $many = Invoke-SnipitProof $portableExe $portableDir @('--interval', '1', '--count', '1', '--monitor', '1', '--out', $intervalOutput)
    if ($many.Code -ne 0) { throw "Interval CLI capture exited $($many.Code): $($many.Err)" }
    Assert-Masked $baseline (Join-Path $intervalOutput 'frame-00001.png') 'interval CLI still'
    Remove-Item -LiteralPath $settingsPath -Force
    $emptyLens = Join-Path $scratch 'empty-lens'
    New-Item -ItemType Directory -Path $emptyLens -Force | Out-Null
    @{ OcrEngine = 'LensText'; LensTextFolder = $emptyLens } | ConvertTo-Json | Set-Content -LiteralPath $settingsPath -Encoding UTF8
    $run = Invoke-TextTest $portableExe $portableDir
    Assert-Read $run 'Windows OCR' $fallbackText 'portable, LensText missing -> fallback'

    $lensDir = $env:SNIPIT_LENSTEXT_DIR
    if ($lensDir -and (Test-Path -LiteralPath (Join-Path $lensDir 'lenstext.dll'))) {
        @{ OcrEngine = 'LensText'; LensTextFolder = $lensDir } | ConvertTo-Json | Set-Content -LiteralPath $settingsPath -Encoding UTF8
        $run = Invoke-TextTest $portableExe $portableDir
        Assert-Read $run 'LensText' 'LensText read this capture.' 'portable, LensText bundle'
    } else {
        $skip = 'LensText E2E skipped: SNIPIT_LENSTEXT_DIR is not set or holds no lenstext.dll. The LensText path stays Unverified in CI.'
        Write-Host "  $skip"
        Write-Output "::notice title=LensText E2E skipped::$skip"
        if ($env:GITHUB_STEP_SUMMARY) { "### $skip" >> $env:GITHUB_STEP_SUMMARY }
    }
    Remove-Item -LiteralPath $settingsPath -Force -ErrorAction SilentlyContinue

    # ---- Installed copy ------------------------------------------------
    $installScratchRel = '.ocr-proof'
    $installScratch = Join-Path $repoRoot $installScratchRel
    $installDir = Join-Path $env:LOCALAPPDATA 'Programs\Snipit'
    $installedExe = Join-Path $installDir 'Snipit.exe'
    $uninstaller = Join-Path $installDir 'Uninstall.exe'
    # The installed copy reads %APPDATA%\Snipit\settings.json. Set any
    # file a prior proof left aside, so this leg runs on defaults, and
    # put it back at the end.
    $appSettings = Join-Path $env:APPDATA 'Snipit\settings.json'
    $appSettingsAside = $appSettings + '.ocr-proof-aside'
    $hadAppSettings = Test-Path -LiteralPath $appSettings
    if ($hadAppSettings) { Move-Item -LiteralPath $appSettings -Destination $appSettingsAside -Force }
    try {
        New-Item -ItemType Directory -Force $installScratch | Out-Null
        # A prior proof's uninstaller hands its work to a detached copy
        # of itself, so an install folder can outlive the proof that
        # made it. Clear any leftover install first, and wait for the
        # folder to go, so this leg's install starts from nothing.
        if (Test-Path -LiteralPath $uninstaller) {
            Start-Process -FilePath $uninstaller -ArgumentList @('--uninstall', '--silent') -Wait -PassThru -NoNewWindow -ErrorAction SilentlyContinue | Out-Null
            $deadline = [DateTime]::UtcNow.AddSeconds(90)
            while ((Test-Path -LiteralPath $installedExe) -and [DateTime]::UtcNow -lt $deadline) {
                Start-Sleep -Seconds 2
            }
            Remove-Item -LiteralPath $installDir -Recurse -Force -ErrorAction SilentlyContinue
        }
        $payload = Join-Path $installScratch 'payload'
        & dotnet publish (Join-Path $repoRoot 'src\Snipit.App') -c Release -r win-x64 --self-contained true -o $payload
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish exited $LASTEXITCODE." }
        Write-Output '::notice title=OCR installed stage::publish done'
        & (Join-Path $repoRoot 'packaging\build-setup.ps1') -PayloadDir "$installScratchRel\payload" -OutDir "$installScratchRel\installer"
        $setup = Get-ChildItem -LiteralPath (Join-Path $installScratch 'installer') -Filter '*-Setup.exe' | Select-Object -First 1
        if ($null -eq $setup) { throw 'build-setup.ps1 produced no Setup.exe.' }
        Write-Output '::notice title=OCR installed stage::setup built'
        $installLog = Join-Path $installScratch 'install-session.log'
        $installOut = Join-Path $installScratch 'install-stdout.txt'
        $proc = Start-Process -FilePath $setup.FullName -ArgumentList @('--install', '--silent', '--json', '--log', $installLog) -Wait -PassThru -NoNewWindow -RedirectStandardOutput $installOut
        if ($proc.ExitCode -ne 0) {
            $detail = ''
            if (Test-Path -LiteralPath $installOut) { $detail += (Get-Content -LiteralPath $installOut -Raw) }
            if (Test-Path -LiteralPath $installLog) { $detail += (Get-Content -LiteralPath $installLog -Raw) }
            Write-Output "::error title=OCR install failed::$(Protect-WorkflowText "exit $($proc.ExitCode): $detail")"
            throw "The silent install exited $($proc.ExitCode)."
        }
        Write-Output '::notice title=OCR installed stage::install done'
        if (-not (Test-Path -LiteralPath $installedExe)) { throw 'The install did not place Snipit.exe in the install folder.' }

        $run = Invoke-TextTest $installedExe $installDir
        Assert-Read $run 'Windows OCR' 'Windows OCR read this capture.' 'installed, Windows OCR'
    } finally {
        if (Test-Path -LiteralPath $uninstaller) {
            $proc = Start-Process -FilePath $uninstaller -ArgumentList @('--uninstall', '--silent') -Wait -PassThru -NoNewWindow
            if ($proc.ExitCode -ne 0) { Write-Host "  the silent uninstall exited $($proc.ExitCode)" }
        }
        Remove-Item -LiteralPath $installScratch -Recurse -Force -ErrorAction SilentlyContinue
        if ($hadAppSettings) { Move-Item -LiteralPath $appSettingsAside -Destination $appSettings -Force }
    }

    $line = 'OCR engines: a real capture read by Windows OCR (portable and installed), the LensText fallback notice exact, clipboard text read back after each reader ended'
    Write-Host $line
    Write-Output "::notice title=OCR engines::$line"
    if ($env:GITHUB_STEP_SUMMARY) { "### $line" >> $env:GITHUB_STEP_SUMMARY }
} finally {
    if ($sync.Dispatcher) { try { $sync.Dispatcher.InvokeShutdown() } catch { } }
    try { $ps.EndInvoke($handle) } catch { }
    $ps.Dispose()
    $runspace.Close()
    $runspace.Dispose()
    try { [ClipboardText]::Clear() } catch { }
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
}
