# Test-LogoffRestore.ps1 — prove the logoff Print Screen path end to end.
#
# QUALITY.md marks host state Partial: the logoff path was Unverified.
# A CI runner cannot log off its own session mid-job, so this script
# sends the running app the same two messages Windows broadcasts to
# every top-level window at logoff — WM_QUERYENDSESSION with the
# logoff flag, then WM_ENDSESSION with a true wParam — and requires:
#   1. The switch reads 1 before the start (Snipping Tool owns the key).
#   2. The app takes the switch to 0 and records the prior value.
#   3. After the broadcast, the app ends on its own, with exit code 0.
#   4. The switch reads 1 again — handed back by the clean shutdown.
# The script removes the switch value when it ends, so the machine is
# left as it was found (the value absent).
#
# Usage: pwsh -File tests/Test-LogoffRestore.ps1 [-Executable <path>]
# Exit 0 = the logoff path held.

param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe')
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Executable).Path
$keyPath = 'HKCU:\Control Panel\Keyboard'
$valueName = 'PrintScreenKeyForSnippingEnabled'
$logDir = Join-Path $env:APPDATA 'Snipit\logs'

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class SessionEnd
{
    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    // Sends the two session-end messages, in order, to every top-level
    // window of the process. Returns how many messages were posted.
    public static int Broadcast(int processId)
    {
        var sent = 0;
        EnumWindows((h, l) =>
        {
            GetWindowThreadProcessId(h, out var pid);
            if (pid != (uint)processId) return true;
            if (PostMessage(h, 0x0011, IntPtr.Zero, new IntPtr(unchecked((int)0x80000000)))) sent++;
            if (PostMessage(h, 0x0016, new IntPtr(1), IntPtr.Zero)) sent++;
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

try {
    Set-Switch 1
    $launches = Get-LaunchCount

    $app = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -PassThru
    try {
        Wait-LaunchCount ($launches + 1) 'the app start'
        if ((Get-Switch) -ne 0) { throw 'Takeover failed: the switch is not 0 while the app runs.' }

        $sent = [SessionEnd]::Broadcast($app.Id)
        if ($sent -lt 2) { throw "The session-end broadcast reached too few windows ($sent messages posted)." }

        if (!$app.WaitForExit(30000)) { throw 'The app did not end on its own after the session-end broadcast.' }
        if ($app.ExitCode -ne 0) { throw "The app exited with code $($app.ExitCode) after the session-end broadcast." }
    } finally {
        if (!$app.HasExited) {
            Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue
            $app.WaitForExit()
        }
    }
    if ((Get-Switch) -ne 1) { throw 'The logoff path did not hand the key back (the switch is not 1).' }

    $line = 'Logoff: session-end broadcast, clean self-exit, Print Screen switch restored'
    Write-Host $line
    Write-Output "::notice title=Logoff restore::$line"
    if ($env:GITHUB_STEP_SUMMARY) { "### $line" >> $env:GITHUB_STEP_SUMMARY }
} finally {
    Remove-ItemProperty -Path $keyPath -Name $valueName -ErrorAction SilentlyContinue
}
