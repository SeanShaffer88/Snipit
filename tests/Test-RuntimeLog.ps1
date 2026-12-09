# Test-RuntimeLog.ps1 — prove the runtime log end to end.
#
# QUALITY.md marks logging Verified (headless): the sanitizer and the
# retention rule are unit-proven, but no proof ran the real app and
# read the file it wrote. This script drives the built exe:
#   1. Seed the log folder with two expired daily logs (one current
#      "run-" name, one legacy "sharpsnip-" name) and one fresh
#      control log from yesterday.
#   2. Start the app. The first write must prune both expired files
#      and keep the control.
#   3. Today's log must be named run-yyyyMMdd.log, and its [launch]
#      line must carry the full line format: a millisecond timestamp
#      and a level tag.
#   4. Close the app clean (WM_CLOSE to its top-level windows, the
#      installer's close path); it must exit on its own, code 0.
# The seeded files are removed when the script ends, pass or fail.
#
# Usage: pwsh -File tests/Test-RuntimeLog.ps1 [-Executable <path>]
# Exit 0 = the runtime log held.

param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe')
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Executable).Path
$logDir = Join-Path $env:APPDATA 'Snipit\logs'

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class WindowCloser
{
    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    public static int CloseAll(int processId)
    {
        var sent = 0;
        EnumWindows((h, l) =>
        {
            GetWindowThreadProcessId(h, out var pid);
            if (pid == (uint)processId && PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero)) sent++;
            return true;
        }, IntPtr.Zero);
        return sent;
    }
}
'@

function Get-LaunchLines {
    $file = Join-Path $logDir ('run-' + (Get-Date -Format 'yyyyMMdd') + '.log')
    if (-not (Test-Path -LiteralPath $file)) { return @() }
    return @(Select-String -LiteralPath $file -Pattern '\[launch\]' -ErrorAction SilentlyContinue | ForEach-Object { $_.Line })
}

function Wait-LaunchCount([int]$target, [string]$what) {
    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    while ([DateTime]::UtcNow -lt $deadline) {
        if ((Get-LaunchLines).Count -ge $target) { return }
        Start-Sleep -Milliseconds 500
    }
    throw "Timed out waiting for $what."
}

$expiredRun = Join-Path $logDir 'run-20000101.log'
$expiredLegacy = Join-Path $logDir 'sharpsnip-20000101.log'
$control = Join-Path $logDir ('run-' + (Get-Date).AddDays(-1).ToString('yyyyMMdd') + '.log')
$controlWasThere = Test-Path -LiteralPath $control

try {
    New-Item -ItemType Directory -Force $logDir | Out-Null
    Set-Content -LiteralPath $expiredRun -Value 'expired current-name seed'
    Set-Content -LiteralPath $expiredLegacy -Value 'expired legacy-name seed'
    if (-not $controlWasThere) { Set-Content -LiteralPath $control -Value 'fresh control seed' }

    $launches = (Get-LaunchLines).Count

    $app = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -PassThru
    try {
        Wait-LaunchCount ($launches + 1) 'the app start'

        $todayFile = Join-Path $logDir ('run-' + (Get-Date -Format 'yyyyMMdd') + '.log')
        if (-not (Test-Path -LiteralPath $todayFile)) { throw "Today's log is missing: $todayFile" }

        $launchLine = (Get-LaunchLines)[-1]
        if ($launchLine -notmatch '^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} \[INFO\] \[launch\]') {
            throw "The launch line lacks the timestamped format: $launchLine"
        }

        if (Test-Path -LiteralPath $expiredRun) { throw 'The expired run- log survived the first write.' }
        if (Test-Path -LiteralPath $expiredLegacy) { throw 'The expired sharpsnip- log survived the first write.' }
        if (-not (Test-Path -LiteralPath $control)) { throw 'The fresh control log was pruned; only expired logs may go.' }

        $sent = [WindowCloser]::CloseAll($app.Id)
        if ($sent -lt 1) { throw 'WM_CLOSE reached no window of the app.' }
        if (!$app.WaitForExit(30000)) { throw 'The app did not end on its own after WM_CLOSE.' }
        if ($app.ExitCode -ne 0) { throw "The app exited with code $($app.ExitCode) after WM_CLOSE." }
    } finally {
        if (!$app.HasExited) {
            Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue
            $app.WaitForExit()
        }
    }

    $line = 'Runtime log: dated file name, timestamped launch line, expired logs pruned, fresh log kept'
    Write-Host $line
    Write-Output "::notice title=Runtime log::$line"
    if ($env:GITHUB_STEP_SUMMARY) { "### $line" >> $env:GITHUB_STEP_SUMMARY }
} finally {
    Remove-Item -LiteralPath $expiredRun, $expiredLegacy -Force -ErrorAction SilentlyContinue
    if (-not $controlWasThere) { Remove-Item -LiteralPath $control -Force -ErrorAction SilentlyContinue }
}
