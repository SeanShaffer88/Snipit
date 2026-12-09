# Test-CrashDumpGui.ps1 — prove the crash path inside a full GUI
# session end to end.
#
# QUALITY.md marks a crash inside a full GUI session Unverified:
# tests/Test-CrashDump.ps1 proves the handler path in a bare process
# (no host, no session). This script starts the real GUI with
# --crash-test-gui: a worker thread throws two seconds in, while the
# tray host is up and the Print Screen override is held. The proof
# requires:
#   - a nonzero exit code (the process really died),
#   - a new, non-empty crash-*.dmp in the app's log folder, and
#   - the Windows Print Screen switch back at 1: this same session
#     recorded the prior state at start, so the crash handler's
#     restore had a real record to work from.
# The script deletes the dump it made and removes the switch value,
# so the machine is left as it was found.
#
# Usage: pwsh -File tests/Test-CrashDumpGui.ps1 [-Executable <path>]
# Exit 0 = the GUI-session crash wrote a dump and restored the key.

param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe')
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Executable).Path
$keyPath = 'HKCU:\Control Panel\Keyboard'
$valueName = 'PrintScreenKeyForSnippingEnabled'
$logDir = Join-Path $env:APPDATA 'Snipit\logs'

function Get-Switch {
    $item = Get-ItemProperty -Path $keyPath -Name $valueName -ErrorAction SilentlyContinue
    if ($null -eq $item) { return $null }
    return $item.$valueName
}

function Get-DumpNames {
    if (-not (Test-Path -LiteralPath $logDir)) { return @() }
    return @(Get-ChildItem -LiteralPath $logDir -Filter 'crash-*.dmp' | ForEach-Object { $_.Name })
}

$app = $null
$new = @()
try {
    Set-ItemProperty -Path $keyPath -Name $valueName -Value 1 -Type DWord
    $before = Get-DumpNames

    $app = Start-Process -FilePath $exe -ArgumentList '--crash-test-gui' -WorkingDirectory (Split-Path $exe) -PassThru
    if (-not $app.WaitForExit(60000)) {
        throw 'The GUI crash-test process did not die within 60 s.'
    }
    if ($app.ExitCode -eq 0) { throw 'The GUI crash-test process exited 0; the deliberate crash did not happen.' }
    $app = $null

    $new = @(Get-DumpNames | Where-Object { $_ -notin $before })
    if ($new.Count -eq 0) {
        # Say what the app itself recorded: the handler logs the dump path
        # on success and the Win32 error on failure, so the log tail names
        # the cause instead of leaving a bare assertion behind.
        $diag = @()
        $logFile = Get-ChildItem -LiteralPath $logDir -Filter 'run-*.log' -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if ($logFile) { $diag += Get-Content -LiteralPath $logFile.FullName -Tail 12 }
        $diag += Get-ChildItem -LiteralPath $logDir -ErrorAction SilentlyContinue |
            ForEach-Object { "logdir holds: $($_.Name)" }
        throw ("The GUI-session crash wrote no dump into the log folder. " + ($diag -join ' | '))
    }
    $dump = Get-Item -LiteralPath (Join-Path $logDir $new[0])
    if ($dump.Length -eq 0) { throw 'The GUI-session crash dump is empty.' }
    if ((Get-Switch) -ne 1) { throw 'The GUI-session crash did not restore the Print Screen switch.' }

    $line = "Crash dump (GUI session): a worker-thread crash wrote $($dump.Name) ($($dump.Length) bytes) and restored the Print Screen switch"
    Write-Host $line
    Write-Output "::notice title=Crash dump (GUI session)::$line"
    if ($env:GITHUB_STEP_SUMMARY) { "### $line" >> $env:GITHUB_STEP_SUMMARY }
} finally {
    if ($null -ne $app) {
        Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue
        $app.WaitForExit()
    }
    foreach ($name in $new) { Remove-Item -LiteralPath (Join-Path $logDir $name) -ErrorAction SilentlyContinue }
    Remove-ItemProperty -Path $keyPath -Name $valueName -ErrorAction SilentlyContinue
}
