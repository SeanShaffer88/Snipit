# Test-LaunchBaseline.ps1 — measure a cold start and warm starts of
# the built app and add both rows to the performance baseline file.
#
# QUALITY.md marks performance budgets Partial: the baseline doc held
# one CI row (a second start). This script measures both kinds of
# start the baseline rules ask about, on the same runner:
#   1. Copy the app into a fresh scratch folder with a "data" folder
#      beside the exe (a portable copy: an empty profile, and the
#      logs land in the scratch folder, not %APPDATA%). The single-
#      file bundle extracts its native libraries into a fresh scratch
#      folder too (DOTNET_BUNDLE_EXTRACT_BASE_DIR), so the first start
#      pays the extraction, as a first start after install does.
#   2. Cold start: the first start of that copy. Wait for its
#      [launch] line, then close it clean (WM_CLOSE; exit 0).
#   3. Warm starts: start and close the same copy -WarmRuns more
#      times. The warm row holds the median startup and the median
#      working set; the notes give the range.
#   4. Add two rows to the baseline table in -BaselineFile (the
#      checked-out docs/PERFORMANCE_BASELINE.md in CI) and print
#      them, with a notice and a step summary line each, so the run
#      records the numbers even though CI does not commit them.
# Honest limits: the OS file cache is not flushed (that needs a
# reboot or an admin tool), so "cold" means a fresh copy, an empty
# profile and a fresh bundle extraction, not a cold disk. A CI runner
# is not a retail machine; the rows say so.
# The scratch folder is deleted and the switch value removed when the
# script ends.
#
# Usage: pwsh -File tests/Test-LaunchBaseline.ps1 [-Executable <path>]
#            [-BaselineFile <path>] [-WarmRuns <n>] [-Build <label>]
# Exit 0 = every start wrote a [launch] line and closed clean.

param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe'),
    [string]$BaselineFile = (Join-Path $PSScriptRoot '..\docs\PERFORMANCE_BASELINE.md'),
    [ValidateRange(1, 20)][int]$WarmRuns = 5,
    [string]$Build = '',
    [string]$Machine = 'GitHub Actions `windows-latest` runner'
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Executable).Path
$sourceDir = Split-Path $exe
$baseline = (Resolve-Path -LiteralPath $BaselineFile).Path
$keyPath = 'HKCU:\Control Panel\Keyboard'
$valueName = 'PrintScreenKeyForSnippingEnabled'
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('snipit-launch-' + [Guid]::NewGuid().ToString('N'))
$portableDir = Join-Path $scratch 'app'
$dataDir = Join-Path $portableDir 'data'
$logDir = Join-Path $dataDir 'logs'
$extractDir = Join-Path $scratch 'bundle'
$portableExe = Join-Path $portableDir (Split-Path $exe -Leaf)
$pattern = '\[launch\] startup=(\d+)ms working-set=([\d.]+)MB'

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

function Get-LaunchHits {
    $file = Get-ChildItem -LiteralPath $logDir -Filter 'run-*.log' -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($null -eq $file) { return @() }
    return @([regex]::Matches((Get-Content -LiteralPath $file.FullName -Raw), $pattern))
}

function Measure-Start([string]$what) {
    $before = (Get-LaunchHits).Count
    $app = Start-Process -FilePath $portableExe -WorkingDirectory $portableDir -PassThru
    try {
        $deadline = [DateTime]::UtcNow.AddSeconds(120)
        $hit = $null
        while ([DateTime]::UtcNow -lt $deadline) {
            $hits = Get-LaunchHits
            if ($hits.Count -gt $before) { $hit = $hits[$hits.Count - 1]; break }
            if ($app.HasExited) { throw "The $what ended (code $($app.ExitCode)) before it wrote a [launch] line." }
            Start-Sleep -Milliseconds 200
        }
        if ($null -eq $hit) { throw "The $what wrote no [launch] line in 120 s." }

        if ([WindowCloser]::CloseAll($app.Id) -lt 1) { throw "No top-level window of the $what took the close request." }
        if (-not $app.WaitForExit(30000)) { throw "The $what did not exit within 30 s of the close request." }
        if ($app.ExitCode -ne 0) { throw "The $what exit ended with code $($app.ExitCode), not 0." }
        $app = $null
        return [pscustomobject]@{
            StartupMs = [int]$hit.Groups[1].Value
            WorkingSetMb = [double]::Parse($hit.Groups[2].Value, [Globalization.CultureInfo]::InvariantCulture)
        }
    } finally {
        if ($null -ne $app -and -not $app.HasExited) {
            Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue
            $app.WaitForExit()
        }
    }
}

function Get-Median([double[]]$values) {
    $sorted = @($values | Sort-Object)
    $n = $sorted.Count
    if ($n % 2 -eq 1) { return $sorted[[int][Math]::Floor($n / 2)] }
    return ($sorted[$n / 2 - 1] + $sorted[$n / 2]) / 2
}

function Format-Mb([double]$mb) { return $mb.ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) }

$hadExtractVar = Test-Path Env:DOTNET_BUNDLE_EXTRACT_BASE_DIR
$oldExtractVar = $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR
try {
    if ([string]::IsNullOrWhiteSpace($Build)) {
        $info = [System.Diagnostics.ProcessStartInfo]::new($exe, '--version')
        $info.UseShellExecute = $false
        $info.CreateNoWindow = $true
        $info.RedirectStandardOutput = $true
        $p = [System.Diagnostics.Process]::Start($info)
        $version = $p.StandardOutput.ReadToEnd().Trim() -replace '^Snipit\s+', ''
        $p.WaitForExit()
        $sha = if ($env:GITHUB_SHA) { $env:GITHUB_SHA.Substring(0, 7) } else { (git -C $PSScriptRoot rev-parse --short HEAD 2>$null) }
        $Build = if ($sha) { "$version (``$sha``)" } else { $version }
    }

    New-Item -ItemType Directory -Path $portableDir -Force | Out-Null
    Copy-Item -Path (Join-Path $sourceDir '*') -Destination $portableDir -Recurse -Force
    New-Item -ItemType Directory -Path $dataDir -Force | Out-Null
    New-Item -ItemType Directory -Path $extractDir -Force | Out-Null
    $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = $extractDir

    $cold = Measure-Start 'cold start'
    $warm = @()
    for ($i = 1; $i -le $WarmRuns; $i++) { $warm += Measure-Start "warm start $i" }

    $warmStartup = Get-Median ($warm | ForEach-Object { [double]$_.StartupMs })
    $warmWs = Get-Median ($warm | ForEach-Object { $_.WorkingSetMb })
    $startupRange = "$(($warm | Measure-Object StartupMs -Minimum).Minimum)–$(($warm | Measure-Object StartupMs -Maximum).Maximum) ms"
    $wsRange = "$(Format-Mb ($warm | Measure-Object WorkingSetMb -Minimum).Minimum)–$(Format-Mb ($warm | Measure-Object WorkingSetMb -Maximum).Maximum) MB"
    $run = if ($env:GITHUB_RUN_ID) { "CI run $($env:GITHUB_RUN_ID). " } else { 'Local run. ' }

    $coldRow = "| $Build | $Machine | $($cold.StartupMs) ms | $(Format-Mb $cold.WorkingSetMb) MB | ${run}Cold start: the first start of a fresh portable copy (empty profile, fresh bundle extraction; OS file cache not flushed). CI runner numbers, not a retail machine. |"
    $warmRow = "| $Build | $Machine | $([int]$warmStartup) ms | $(Format-Mb $warmWs) MB | ${run}Warm start: median of $WarmRuns starts after the cold start (startup $startupRange, working set $wsRange). CI runner numbers, not a retail machine. |"

    # Append after the last row of the Baseline table; old rows stay.
    $lines = [Collections.Generic.List[string]]::new([IO.File]::ReadAllLines($baseline))
    $start = $lines.IndexOf('## Baseline')
    if ($start -lt 0) { throw "$baseline has no '## Baseline' section." }
    $last = -1
    for ($i = $start + 1; $i -lt $lines.Count; $i++) {
        if ($lines[$i].StartsWith('## ')) { break }
        if ($lines[$i].StartsWith('|')) { $last = $i }
    }
    if ($last -lt 0) { throw "$baseline has no baseline table." }
    $lines.Insert($last + 1, $warmRow)
    $lines.Insert($last + 1, $coldRow)
    [IO.File]::WriteAllLines($baseline, $lines, [Text.UTF8Encoding]::new($false))

    Write-Host "Rows added to $baseline"
    Write-Host $coldRow
    Write-Host $warmRow
    $coldLine = "CI launch (cold start): startup=$($cold.StartupMs)ms working-set=$(Format-Mb $cold.WorkingSetMb)MB"
    $warmLine = "CI launch (warm, median of $WarmRuns): startup=$([int]$warmStartup)ms working-set=$(Format-Mb $warmWs)MB (startup $startupRange)"
    Write-Output "::notice title=Launch baseline (cold)::$coldLine"
    Write-Output "::notice title=Launch baseline (warm)::$warmLine"
    if ($env:GITHUB_STEP_SUMMARY) {
        "### $coldLine" >> $env:GITHUB_STEP_SUMMARY
        "### $warmLine" >> $env:GITHUB_STEP_SUMMARY
        '' >> $env:GITHUB_STEP_SUMMARY
        'Baseline rows:' >> $env:GITHUB_STEP_SUMMARY
        '' >> $env:GITHUB_STEP_SUMMARY
        $coldRow >> $env:GITHUB_STEP_SUMMARY
        $warmRow >> $env:GITHUB_STEP_SUMMARY
    }
} finally {
    if ($hadExtractVar) { $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = $oldExtractVar } else { Remove-Item Env:DOTNET_BUNDLE_EXTRACT_BASE_DIR -ErrorAction SilentlyContinue }
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
    Remove-ItemProperty -Path $keyPath -Name $valueName -ErrorAction SilentlyContinue
}
