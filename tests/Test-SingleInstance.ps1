# Test-SingleInstance.ps1 — prove the single-instance hand-off end to
# end (P1 audit item R7).
#
# One Snipit process may own the tray and the Print Screen key. A
# second launch must hand off to the running instance — set its show
# signal so it surfaces — and exit at once with code 0. It must not
# start a second host: no second [launch] line, no second process
# left running, and the first instance keeps the key throughout.
# This script drives the built exe through exactly that:
#   1. Set the Windows switch to 1. Start the first instance; the
#      switch must read 0 once it is up.
#   2. Launch a second copy with no arguments. It must exit within
#      15 s with code 0.
#   3. The [launch] count must still be one, exactly one Snipit
#      process from this exe may be alive, and the switch must
#      still read 0.
#   4. Close the first instance the installer's way (WM_CLOSE); it
#      must exit 0 and hand the key back.
# The script removes the switch value when it ends, so the machine
# is left as it was found.
#
# Usage: pwsh -File tests/Test-SingleInstance.ps1 [-Executable <path>]
# Exit 0 = the hand-off held.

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

$app = $null
try {
    Set-ItemProperty -Path $keyPath -Name $valueName -Value 1 -Type DWord
    $launches = Get-LaunchCount

    $app = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -PassThru
    Wait-LaunchCount ($launches + 1) 'the first instance start'
    if ((Get-Switch) -ne 0) { throw 'Takeover failed: the switch is not 0 while the first instance runs.' }

    $info = [System.Diagnostics.ProcessStartInfo]::new($exe)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $second = [System.Diagnostics.Process]::Start($info)
    try {
        $null = $second.StandardOutput.ReadToEndAsync()
        $null = $second.StandardError.ReadToEndAsync()
        if (-not $second.WaitForExit(15000)) {
            $second.Kill()
            throw 'The second launch did not exit within 15 s; it started a rival instance instead of handing off.'
        }
        if ($second.ExitCode -ne 0) { throw "The second launch exited with code $($second.ExitCode), not 0." }
    } finally {
        $second.Dispose()
    }

    Start-Sleep -Seconds 2
    if ((Get-LaunchCount) -ne ($launches + 1)) { throw 'A second [launch] line appeared; the second launch started its own host.' }
    $alive = @(Get-Process -Name 'Snipit' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe })
    if ($alive.Count -ne 1) { throw "Expected exactly one Snipit process from this exe; found $($alive.Count)." }
    if ($app.HasExited) { throw 'The first instance died when the second launch handed off.' }
    if ((Get-Switch) -ne 0) { throw 'The switch is not 0 after the hand-off; the first instance lost the key.' }

    $sent = [WindowCloser]::CloseAll($app.Id)
    if ($sent -lt 1) { throw 'No top-level window of the first instance took the close request.' }
    if (-not $app.WaitForExit(30000)) { throw 'The first instance did not exit within 30 s of the close request.' }
    if ($app.ExitCode -ne 0) { throw "The first instance exit ended with code $($app.ExitCode), not 0." }
    $app = $null
    if ((Get-Switch) -ne 1) { throw 'The first instance exit did not hand the key back (the switch is not 1).' }

    $line = 'Single instance: the second launch exited 0 at once, wrote no launch line, left one process, and the first instance kept the key'
    Write-Host $line
    Write-Output "::notice title=Single instance::$line"
    if ($env:GITHUB_STEP_SUMMARY) { "### $line" >> $env:GITHUB_STEP_SUMMARY }
} finally {
    if ($null -ne $app) {
        Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue
        $app.WaitForExit()
    }
    Remove-ItemProperty -Path $keyPath -Name $valueName -ErrorAction SilentlyContinue
}
