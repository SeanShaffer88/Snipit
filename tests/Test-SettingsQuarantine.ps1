# Test-SettingsQuarantine.ps1 — prove the settings safety paths at
# runtime: quarantine of an unreadable file and refusal of a newer
# schema.
#
# QUALITY.md marks runtime error handling Partial: PrefsStore.Load is
# headless-tested, but no run had proven the real app against a bad
# settings file in its real data folder. This script seeds
# %APPDATA%\Snipit\settings.json and starts the real GUI twice:
#   1. Corrupt file: the seed is not JSON at all. The app must move
#      the seed aside to settings.json.bad-<timestamp> with its bytes
#      intact, start on defaults, and write a fresh settings file.
#   2. Newer schema: the seed is valid JSON with SchemaVersion 99.
#      The app must refuse it the same way — quarantined intact,
#      never overwritten in place, never loaded — and start on
#      defaults.
# Each start must also complete the Print Screen cycle (takeover,
# then a clean WM_CLOSE exit restores the switch), so a bad settings
# file cannot wedge the host state either.
#
# Usage: pwsh -File tests/Test-SettingsQuarantine.ps1 [-Executable <path>]
# Exit 0 = both seeds were quarantined intact and the app ran clean.

param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe')
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Executable).Path
$keyPath = 'HKCU:\Control Panel\Keyboard'
$valueName = 'PrintScreenKeyForSnippingEnabled'
$dataDir = Join-Path $env:APPDATA 'Snipit'
$logDir = Join-Path $dataDir 'logs'
$prefsFile = Join-Path $dataDir 'settings.json'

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

function Get-BadFiles {
    if (-not (Test-Path -LiteralPath $dataDir)) { return @() }
    return @(Get-ChildItem -LiteralPath $dataDir -Filter 'settings.json.bad-*' | ForEach-Object { $_.Name })
}

function Start-And-Close([int]$launchTarget, [string]$what) {
    $app = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -PassThru
    try {
        Wait-LaunchCount $launchTarget $what
        if ((Get-Switch) -ne 0) { throw "Takeover failed during $what`: the switch is not 0 while the app runs." }
        $sent = [WindowCloser]::CloseAll($app.Id)
        if ($sent -lt 1) { throw "No top-level window took the close request during $what." }
        if (-not $app.WaitForExit(30000)) { throw "The app did not exit within 30 s during $what." }
        if ($app.ExitCode -ne 0) { throw "The app exit during $what ended with code $($app.ExitCode), not 0." }
    } finally {
        if (-not $app.HasExited) {
            Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue
            $app.WaitForExit()
        }
    }
    if ((Get-Switch) -ne 1) { throw "The clean exit during $what did not hand the key back (the switch is not 1)." }
}

try {
    New-Item -ItemType Directory -Path $dataDir -Force | Out-Null
    $launches = Get-LaunchCount

    # Leg 1: a corrupt settings file.
    $seedCorrupt = 'this is not json {'
    [IO.File]::WriteAllText($prefsFile, $seedCorrupt)
    $badBefore = Get-BadFiles
    Set-Switch 1
    Start-And-Close ($launches + 1) 'the corrupt-settings start'
    $newBad = @(Get-BadFiles | Where-Object { $_ -notin $badBefore })
    if ($newBad.Count -eq 0) { throw 'The corrupt settings file was not quarantined (no new settings.json.bad-* file).' }
    $badText = Get-Content -LiteralPath (Join-Path $dataDir $newBad[0]) -Raw
    if ($badText -ne $seedCorrupt) { throw 'The quarantined file does not hold the corrupt seed intact.' }
    if (-not (Test-Path -LiteralPath $prefsFile)) { throw 'The app wrote no fresh settings file after the quarantine.' }
    $freshText = Get-Content -LiteralPath $prefsFile -Raw
    if ($freshText -notmatch 'SchemaVersion') { throw 'The fresh settings file holds no schema version; it is not a real settings file.' }

    # Leg 2: a settings file from a newer schema.
    $seedNewer = '{ "SchemaVersion": 99 }'
    [IO.File]::WriteAllText($prefsFile, $seedNewer)
    $badBefore = Get-BadFiles
    Set-Switch 1
    Start-And-Close ($launches + 2) 'the newer-schema start'
    $newBad = @(Get-BadFiles | Where-Object { $_ -notin $badBefore })
    if ($newBad.Count -eq 0) { throw 'The newer-schema settings file was not quarantined (no new settings.json.bad-* file).' }
    $badText = Get-Content -LiteralPath (Join-Path $dataDir $newBad[0]) -Raw
    if ($badText -ne $seedNewer) { throw 'The quarantined file does not hold the newer-schema seed intact; the file was changed before it was set aside.' }
    $freshText = Get-Content -LiteralPath $prefsFile -Raw
    if ($freshText -match 'SchemaVersion"\s*:\s*99') { throw 'The live settings file still holds schema 99; the newer file was loaded or copied instead of refused.' }

    $line = 'Settings safety: a corrupt file and a newer-schema file were each quarantined intact; the app started on defaults both times'
    Write-Host $line
    Write-Output "::notice title=Settings safety::$line"
    if ($env:GITHUB_STEP_SUMMARY) { "### $line" >> $env:GITHUB_STEP_SUMMARY }
} finally {
    Remove-ItemProperty -Path $keyPath -Name $valueName -ErrorAction SilentlyContinue
}
