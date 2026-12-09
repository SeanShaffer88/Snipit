# Test-PrintScreenRestore.ps1 — prove the Print Screen takeover and
# restore end to end.
#
# QUALITY.md marks host state Partial: the app records the Windows
# Print Screen switch (HKCU\Control Panel\Keyboard,
# PrintScreenKeyForSnippingEnabled) before it takes the key, and must
# hand the key back on exit, on crash, and through
# --restore-printscreen. Those paths are Windows runtime; the headless
# self-test cannot reach them. This script drives the built exe
# through the whole cycle on the runner:
#   1. Set the switch to 1 (Snipping Tool owns the key).
#   2. Start the app; the switch must read 0 (takeover, prior recorded).
#   3. Kill the app hard; the switch must still read 0 — the risk state
#      the safety nets exist for.
#   4. Run --restore-printscreen; the switch must read 1 again.
#   5. Start the app again; the switch must read 0 (a fresh takeover).
#   6. Kill the app hard again, then run --crash-test: the crash
#      handler must restore the switch to 1 from the settings file.
# The script removes the switch value when it ends, so the machine is
# left as it was found (the value absent).
#
# Usage: pwsh -File tests/Test-PrintScreenRestore.ps1 [-Executable <path>]
# Exit 0 = every leg held.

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

try {
    Set-Switch 1
    $launches = Get-LaunchCount

    $app = Start-App
    try {
        Wait-LaunchCount ($launches + 1) 'the first app start'
        if ((Get-Switch) -ne 0) { throw 'Takeover failed: the switch is not 0 while the app runs.' }
    } finally {
        Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue
        $app.WaitForExit()
    }
    if ((Get-Switch) -ne 0) { throw 'A hard kill should leave the switch at 0 (the state the restore paths exist for).' }

    $restore = Invoke-Cli @('--restore-printscreen')
    if ($restore.ExitCode -ne 0) { throw "--restore-printscreen exited $($restore.ExitCode): $($restore.Stderr)" }
    if ((Get-Switch) -ne 1) { throw '--restore-printscreen did not hand the key back (the switch is not 1).' }

    $app = Start-App
    try {
        Wait-LaunchCount ($launches + 2) 'the second app start'
        if ((Get-Switch) -ne 0) { throw 'Second takeover failed: the switch is not 0 while the app runs.' }
    } finally {
        Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue
        $app.WaitForExit()
    }
    if ((Get-Switch) -ne 0) { throw 'The second hard kill should leave the switch at 0.' }

    $crash = Invoke-Cli @('--crash-test')
    if ($crash.ExitCode -eq 0) { throw 'The crash-test process exited 0; the deliberate crash did not happen.' }
    if ((Get-Switch) -ne 1) { throw 'The crash handler did not restore the switch from the settings file.' }

    $line = 'Print Screen: takeover, kill, --restore-printscreen, takeover, crash restore — every leg held'
    Write-Host $line
    Write-Output "::notice title=Print Screen restore::$line"
    if ($env:GITHUB_STEP_SUMMARY) { "### $line" >> $env:GITHUB_STEP_SUMMARY }
} finally {
    Remove-ItemProperty -Path $keyPath -Name $valueName -ErrorAction SilentlyContinue
}
