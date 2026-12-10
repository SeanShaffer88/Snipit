# Test-PortableUpgrade.ps1 — prove a portable upgrade keeps the
# package Data folder.
#
# AUDIT.md marks the portable runtime Unverified: the package layout
# and the data-root rule are proven headless, and the installer-side
# upgrade rule is read back from the built .paf.exe by the packaging
# guards — but no proof replaced the program files under a live
# package and checked that the state survived. This script lays out
# the real PortableApps.com shape (App\Snipit beside a package Data
# folder) and drives it:
#   1. Copy the built app into App\Snipit, create Data, start the
#      copy. It must run portable: settings and the trust key land
#      in Data, and the Print Screen takeover holds.
#   2. Close it clean (exit 0, switch back). Read the trust key hash
#      and drop a marker file into Data.
#   3. The upgrade: wipe App\Snipit and copy the build in fresh,
#      exactly what a package upgrade does to the App side. Data is
#      not touched.
#   4. Start the copy again. The restore record must stand in the
#      same package settings while it holds the key, the trust key
#      hash must be unchanged, the marker must be byte-identical,
#      and the copy must close clean again.
# The scratch folder is deleted and the switch value removed when
# the script ends, so the machine is left as it was found.
#
# Usage: pwsh -File tests/Test-PortableUpgrade.ps1 [-Executable <path>]
# Exit 0 = the portable upgrade kept Data.

param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe')
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Executable).Path
$sourceDir = Split-Path $exe
$keyPath = 'HKCU:\Control Panel\Keyboard'
$valueName = 'PrintScreenKeyForSnippingEnabled'
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('snipit-portable-upgrade-' + [Guid]::NewGuid().ToString('N'))
$appDir = Join-Path $scratch 'App\Snipit'
$dataDir = Join-Path $scratch 'Data'
$logDir = Join-Path $dataDir 'logs'
$prefsFile = Join-Path $dataDir 'settings.json'
$trustFile = Join-Path $dataDir 'trust.key'
$markerFile = Join-Path $dataDir 'keep-me.txt'
$portableExe = Join-Path $appDir 'Snipit.exe'
$markerText = 'portable-upgrade-marker'

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class WindowCloser
{
    private delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    private const uint WM_CLOSE = 0x0010;
    public static int CloseAll(int pid)
    {
        int sent = 0;
        EnumWindows((h, l) =>
        {
            uint owner;
            GetWindowThreadProcessId(h, out owner);
            if (owner == (uint)pid) { PostMessage(h, WM_CLOSE, IntPtr.Zero, IntPtr.Zero); sent++; }
            return true;
        }, IntPtr.Zero);
        return sent;
    }
}
'@

function Get-Switch {
    $item = Get-ItemProperty -Path $keyPath -Name $valueName -ErrorAction SilentlyContinue
    if ($null -eq $item) { return $null }
    return $item.$valueName
}

function Set-Switch([int]$value) {
    Set-ItemProperty -Path $keyPath -Name $valueName -Value $value -Type DWord
}

function Get-LaunchCount {
    $file = Get-ChildItem -LiteralPath $logDir -Filter 'run-*.log' -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($null -eq $file) { return 0 }
    return @(Select-String -LiteralPath $file.FullName -Pattern '\[launch\]' -ErrorAction SilentlyContinue).Count
}

function Wait-LaunchCount([int]$target, [string]$what) {
    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    while ([DateTime]::UtcNow -lt $deadline) {
        if ((Get-LaunchCount) -ge $target) { return }
        Start-Sleep -Milliseconds 500
    }
    throw "Timed out waiting for $what."
}

function Invoke-Portable([string[]]$CliArgs, [int]$timeoutMs = 30000) {
    $info = [System.Diagnostics.ProcessStartInfo]::new($portableExe)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    foreach ($item in $CliArgs) { $info.ArgumentList.Add($item) }
    $child = [System.Diagnostics.Process]::Start($info)
    try {
        $stdout = $child.StandardOutput.ReadToEndAsync()
        $stderr = $child.StandardError.ReadToEndAsync()
        if (!$child.WaitForExit($timeoutMs)) {
            $child.Kill()
            throw ('Portable Snipit did not exit: ' + ($CliArgs -join ' '))
        }
        return @{
            ExitCode = $child.ExitCode
            Stdout = $stdout.GetAwaiter().GetResult()
            Stderr = $stderr.GetAwaiter().GetResult()
        }
    } finally {
        $child.Dispose()
    }
}

function Get-TrustHash {
    $check = Invoke-Portable @('--trust-key-check')
    if ($check.ExitCode -ne 0) { throw "Portable --trust-key-check exited $($check.ExitCode): $($check.Stderr)" }
    if ($check.Stdout -notmatch 'trust-key-hash=([0-9a-f]{64})') { throw "Portable --trust-key-check printed no hash: $($check.Stdout)" }
    return $Matches[1]
}

function Start-Run([int]$launchTarget, [string]$what) {
    $proc = Start-Process -FilePath $portableExe -WorkingDirectory $appDir -PassThru
    try {
        Wait-LaunchCount $launchTarget $what
        if ((Get-Switch) -ne 0) { throw "Takeover failed for ${what}: the switch is not 0 while the portable copy runs." }
        # The restore record stands in the package settings while the
        # copy holds the key (a clean exit consumes it by design).
        if (-not (Test-Path -LiteralPath $prefsFile)) { throw "The portable copy wrote no settings file into the package Data folder ($what)." }
        $text = Get-Content -LiteralPath $prefsFile -Raw
        if ($text -notmatch 'PrintScreenPriorRecorded"\s*:\s*true') { throw "The package settings hold no Print Screen restore record ($what)." }
        if ($text -notmatch 'PrintScreenSnippingPrior"\s*:\s*1') { throw "The package settings did not record the prior switch state (1) ($what)." }
        return $proc
    } catch {
        Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
        $proc.WaitForExit()
        $proc.Dispose()
        throw
    }
}

function Close-Run($proc, [string]$what) {
    try {
        $sent = [WindowCloser]::CloseAll($proc.Id)
        if ($sent -lt 1) { throw "No top-level window of the portable copy took the close request ($what)." }
        if (-not $proc.WaitForExit(30000)) { throw "The portable copy did not exit within 30 s of the close request ($what)." }
        if ($proc.ExitCode -ne 0) { throw "The portable graceful exit ended with code $($proc.ExitCode), not 0 ($what)." }
    } finally {
        if (-not $proc.HasExited) {
            Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
            $proc.WaitForExit()
        }
        $proc.Dispose()
    }
    if ((Get-Switch) -ne 1) { throw "The portable graceful exit did not hand the key back ($what)." }
}

try {
    New-Item -ItemType Directory -Path $appDir -Force | Out-Null
    New-Item -ItemType Directory -Path $dataDir -Force | Out-Null
    Copy-Item -Path (Join-Path $sourceDir '*') -Destination $appDir -Recurse -Force

    Set-Switch 1
    $run = Start-Run 1 'the first portable start'
    Close-Run $run 'the first portable start'
    $hashBefore = Get-TrustHash
    if (-not (Test-Path -LiteralPath $trustFile)) { throw 'The portable copy holds no trust key file in the package Data folder.' }
    [IO.File]::WriteAllText($markerFile, $markerText)

    # The upgrade: replace the whole App side, keep Data untouched.
    Remove-Item -LiteralPath $appDir -Recurse -Force
    New-Item -ItemType Directory -Path $appDir -Force | Out-Null
    Copy-Item -Path (Join-Path $sourceDir '*') -Destination $appDir -Recurse -Force

    Set-Switch 1
    $run = Start-Run 2 'the upgraded portable start'
    Close-Run $run 'the upgraded portable start'

    $hashAfter = Get-TrustHash
    if ($hashAfter -ne $hashBefore) { throw 'The trust key changed across the upgrade; the upgraded copy is a new identity.' }
    if (-not (Test-Path -LiteralPath $markerFile)) { throw 'The upgrade lost a file from the package Data folder.' }
    if ([IO.File]::ReadAllText($markerFile) -ne $markerText) { throw 'The upgrade changed a file in the package Data folder.' }

    $line = 'Portable upgrade: package layout, App side replaced, Data kept — trust key, settings record and marker file all survived'
    Write-Host $line
    Write-Output "::notice title=Portable upgrade::$line"
    if ($env:GITHUB_STEP_SUMMARY) { "### $line" >> $env:GITHUB_STEP_SUMMARY }
} finally {
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
    Remove-ItemProperty -Path $keyPath -Name $valueName -ErrorAction SilentlyContinue
}
