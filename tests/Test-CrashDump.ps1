# Test-CrashDump.ps1 — prove the crash dump path end to end.
#
# QUALITY.md marks the crash artifact Partial: CrashDump.WriteLocalDump
# runs only when a real unhandled exception ends the process, a path the
# headless self-test cannot reach. This script runs the built exe with
# --crash-test, which throws an unhandled exception after the app's
# safety nets are registered — the same handler a real crash hits.
# The proof requires:
#   - a nonzero exit code (the process really died), and
#   - a new, non-empty crash-*.dmp in the app's log folder.
# The script deletes the dump it made, so the machine is left as found.
#
# Usage: pwsh -File tests/Test-CrashDump.ps1 [-Executable <path>]
# Exit 0 = the dump was written by the crash handler.

param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe')
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Executable).Path
$logDir = Join-Path $env:APPDATA 'Snipit\logs'

function Get-DumpNames {
    if (-not (Test-Path -LiteralPath $logDir)) { return @() }
    return @(Get-ChildItem -LiteralPath $logDir -Filter 'crash-*.dmp' | ForEach-Object { $_.Name })
}

$before = Get-DumpNames
$info = [System.Diagnostics.ProcessStartInfo]::new($exe)
$info.UseShellExecute = $false
$info.CreateNoWindow = $true
$info.RedirectStandardOutput = $true
$info.RedirectStandardError = $true
$info.ArgumentList.Add('--crash-test')
$child = [System.Diagnostics.Process]::Start($info)
try {
    $stdout = $child.StandardOutput.ReadToEndAsync()
    $stderr = $child.StandardError.ReadToEndAsync()
    if (!$child.WaitForExit(30000)) {
        $child.Kill()
        throw 'The crash-test process did not die within 30 s.'
    }
    $null = $stdout.GetAwaiter().GetResult()
    $null = $stderr.GetAwaiter().GetResult()
    if ($child.ExitCode -eq 0) { throw 'The crash-test process exited 0; the deliberate crash did not happen.' }
} finally {
    $child.Dispose()
}

$new = @(Get-DumpNames | Where-Object { $_ -notin $before })
try {
    if ($new.Count -eq 0) {
        # Say what the app itself recorded: the handler logs the dump path on
        # success and the Win32 error on failure, so the log tail names the
        # cause instead of leaving a bare assertion behind.
        $diag = @()
        if ($run.Stderr.Trim()) { $diag += 'stderr: ' + $run.Stderr.Trim() }
        if ($run.Stdout.Trim()) { $diag += 'stdout: ' + $run.Stdout.Trim() }
        $logFile = Get-ChildItem -LiteralPath $logDir -Filter 'run-*.log' -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if ($logFile) { $diag += Get-Content -LiteralPath $logFile.FullName -Tail 12 }
        $diag += Get-ChildItem -LiteralPath $logDir -ErrorAction SilentlyContinue |
            ForEach-Object { "logdir holds: $($_.Name)" }
        throw ("The crash handler wrote no dump into the log folder. " + ($diag -join ' | '))
    }
    $dump = Get-Item -LiteralPath (Join-Path $logDir $new[0])
    if ($dump.Length -eq 0) { throw 'The crash dump is empty.' }
    $line = "Crash dump: the crash handler wrote $($dump.Name) ($($dump.Length) bytes) on an unhandled exception"
    Write-Host $line
    Write-Output "::notice title=Crash dump::$line"
    if ($env:GITHUB_STEP_SUMMARY) { "### $line" >> $env:GITHUB_STEP_SUMMARY }
} finally {
    foreach ($name in $new) { Remove-Item -LiteralPath (Join-Path $logDir $name) -ErrorAction SilentlyContinue }
}
