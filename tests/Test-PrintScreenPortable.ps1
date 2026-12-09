# Test-PrintScreenPortable.ps1 — prove the Print Screen cycle for a
# portable copy end to end.
#
# QUALITY.md marks the portable-copy host-state path Unverified: every
# other restore proof drives the installed-path copy, whose settings
# live in %APPDATA%. A portable copy keeps its settings in its own
# data folder, and the restore record must live and work there. This
# script copies the built app into a scratch folder, adds a "data"
# folder beside the exe — the switch that makes a copy portable — and
# drives the full cycle against that copy:
#   1. Set the Windows switch to 1 (Snipping Tool owns the key).
#   2. Start the portable copy; the switch must read 0, and the
#      restore record must sit in the portable settings file.
#   3. Close it the installer's way (WM_CLOSE to every top-level
#      window); the process must exit 0 and the switch must read 1.
#   4. Start it again; the switch must read 0. Kill it hard; the
#      switch must still read 0.
#   5. Run the portable copy's --restore-printscreen; the switch must
#      read 1 again, restored from the portable settings file.
# The scratch folder is deleted and the switch value removed when the
# script ends, so the machine is left as it was found.
#
# Usage: pwsh -File tests/Test-PrintScreenPortable.ps1 [-Executable <path>]
# Exit 0 = every leg held for the portable copy.

param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe')
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Executable).Path
$sourceDir = Split-Path $exe
$keyPath = 'HKCU:\Control Panel\Keyboard'
$valueName = 'PrintScreenKeyForSnippingEnabled'
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('snipit-portable-ps-' + [Guid]::NewGuid().ToString('N'))
$portableDir = Join-Path $scratch 'app'
$dataDir = Join-Path $portableDir 'data'
$logDir = Join-Path $dataDir 'logs'
$prefsFile = Join-Path $dataDir 'settings.json'
$portableExe = Join-Path $portableDir 'Snipit.exe'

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

function Start-Portable {
    return Start-Process -FilePath $portableExe -WorkingDirectory $portableDir -PassThru
}

$app = $null
try {
    New-Item -ItemType Directory -Path $portableDir -Force | Out-Null
    Copy-Item -Path (Join-Path $sourceDir '*') -Destination $portableDir -Recurse -Force
    New-Item -ItemType Directory -Path $dataDir -Force | Out-Null

    Set-Switch 1
    $app = Start-Portable
    Wait-LaunchCount 1 'the first portable start'
    if ((Get-Switch) -ne 0) { throw 'Portable takeover failed: the switch is not 0 while the portable copy runs.' }
    if (-not (Test-Path -LiteralPath $prefsFile)) { throw 'The portable copy wrote no settings file into its data folder.' }
    $prefsText = Get-Content -LiteralPath $prefsFile -Raw
    if ($prefsText -notmatch 'PrintScreenPriorRecorded"\s*:\s*true') { throw 'The portable settings file holds no Print Screen restore record.' }
    if ($prefsText -notmatch 'PrintScreenSnippingPrior"\s*:\s*1') { throw 'The portable settings file did not record the prior switch state (1).' }

    $sent = [WindowCloser]::CloseAll($app.Id)
    if ($sent -lt 1) { throw 'No top-level window of the portable copy took the close request.' }
    if (-not $app.WaitForExit(30000)) { throw 'The portable copy did not exit within 30 s of the close request.' }
    if ($app.ExitCode -ne 0) { throw "The portable graceful exit ended with code $($app.ExitCode), not 0." }
    $app = $null
    if ((Get-Switch) -ne 1) { throw 'The portable graceful exit did not hand the key back (the switch is not 1).' }

    Set-Switch 1
    $app = Start-Portable
    try {
        Wait-LaunchCount 2 'the second portable start'
        if ((Get-Switch) -ne 0) { throw 'Second portable takeover failed: the switch is not 0 while the portable copy runs.' }
    } finally {
        Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue
        $app.WaitForExit()
        $app = $null
    }
    if ((Get-Switch) -ne 0) { throw 'A hard kill should leave the switch at 0 (the state the restore must repair).' }

    $restore = Invoke-Portable @('--restore-printscreen')
    if ($restore.ExitCode -ne 0) { throw "Portable --restore-printscreen exited $($restore.ExitCode): $($restore.Stderr)" }
    if ((Get-Switch) -ne 1) { throw 'The portable --restore-printscreen did not hand the key back (the switch is not 1).' }

    $line = 'Print Screen (portable): takeover, record in the portable settings, clean exit, takeover, hard kill, restore — every leg held'
    Write-Host $line
    Write-Output "::notice title=Print Screen (portable)::$line"
    if ($env:GITHUB_STEP_SUMMARY) { "### $line" >> $env:GITHUB_STEP_SUMMARY }
} finally {
    if ($null -ne $app) {
        Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue
        $app.WaitForExit()
    }
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
    Remove-ItemProperty -Path $keyPath -Name $valueName -ErrorAction SilentlyContinue
}
