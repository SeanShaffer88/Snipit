# Test-PrintScreenCleanPaths.ps1 — prove the two clean Print Screen
# restore paths end to end: --clean and a graceful exit.
#
# QUALITY.md marks host state Partial. tests/Test-PrintScreenRestore.ps1
# proves takeover, a hard kill, --restore-printscreen, and the crash
# restore. Two clean paths had no proof:
#   1. --clean: the app is killed hard while it holds the key, then
#      --clean runs. It must hand the key back from the recorded state
#      in the settings file before it deletes the data folder.
#   2. A graceful exit: the app is asked to close the way the installer
#      asks — a WM_CLOSE posted to every top-level window of the
#      process (the hidden close window turns it into a normal
#      shutdown). The process must exit on its own with code 0, and
#      AppHost.Dispose must hand the key back.
# The script removes the switch value when it ends, so the machine is
# left as it was found (the value absent).
#
# Usage: pwsh -File tests/Test-PrintScreenCleanPaths.ps1 [-Executable <path>]
# Exit 0 = every leg held.

param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe')
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Executable).Path
$keyPath = 'HKCU:\Control Panel\Keyboard'
$valueName = 'PrintScreenKeyForSnippingEnabled'
$dataDir = Join-Path $env:APPDATA 'Snipit'
$logDir = Join-Path $dataDir 'logs'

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

function Invoke-Cli([string[]]$CliArgs, [int]$timeoutMs = 30000) {
    $info = [System.Diagnostics.ProcessStartInfo]::new($exe)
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
            throw ('Snipit did not exit: ' + ($CliArgs -join ' '))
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

function Start-App {
    return Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -PassThru
}

$app = $null
try {
    # Leg 1: --clean after a hard kill.
    Set-Switch 1
    $launches = Get-LaunchCount
    $app = Start-App
    try {
        Wait-LaunchCount ($launches + 1) 'the app start before --clean'
        if ((Get-Switch) -ne 0) { throw 'Takeover failed: the switch is not 0 while the app runs.' }
    } finally {
        Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue
        $app.WaitForExit()
        $app = $null
    }
    if ((Get-Switch) -ne 0) { throw 'A hard kill should leave the switch at 0 (the state --clean must repair).' }

    $clean = Invoke-Cli @('--clean')
    if ($clean.ExitCode -ne 0) { throw "--clean exited $($clean.ExitCode): $($clean.Stderr)" }
    if ((Get-Switch) -ne 1) { throw '--clean did not hand the key back (the switch is not 1).' }
    if (Test-Path -LiteralPath $dataDir) { throw '--clean left the data folder behind.' }

    # Leg 2: a graceful exit through the close window.
    Set-Switch 1
    $launches = Get-LaunchCount
    $app = Start-App
    Wait-LaunchCount ($launches + 1) 'the app start before the graceful exit'
    if ((Get-Switch) -ne 0) { throw 'Second takeover failed: the switch is not 0 while the app runs.' }

    $sent = [WindowCloser]::CloseAll($app.Id)
    if ($sent -lt 1) { throw 'No top-level window of the app took the close request; the close window is missing.' }
    if (-not $app.WaitForExit(30000)) { throw 'The app did not exit within 30 s of the close request.' }
    if ($app.ExitCode -ne 0) { throw "The graceful exit ended with code $($app.ExitCode), not 0." }
    $app = $null
    if ((Get-Switch) -ne 1) { throw 'The graceful exit did not hand the key back (the switch is not 1).' }

    $line = 'Print Screen clean paths: --clean restored the key after a hard kill and removed the data folder; a WM_CLOSE exit shut the app down clean and restored the key'
    Write-Host $line
    Write-Output "::notice title=Print Screen clean paths::$line"
    if ($env:GITHUB_STEP_SUMMARY) { "### $line" >> $env:GITHUB_STEP_SUMMARY }
} finally {
    if ($null -ne $app) {
        Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue
        $app.WaitForExit()
    }
    Remove-ItemProperty -Path $keyPath -Name $valueName -ErrorAction SilentlyContinue
}
