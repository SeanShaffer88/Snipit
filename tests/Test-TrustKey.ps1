# Test-TrustKey.ps1 — prove the workflow trust key's DPAPI store end to end.
#
# QUALITY.md marks the DPAPI round-trip Partial: the wrap/unwrap code
# (src/Snipit.App/Core/TrustKey.cs) is Windows-only, so the headless
# self-test cannot reach it. This script drives the built exe's
# --trust-key-check mode in three separate processes:
#   1. The first run creates the key and stores it DPAPI-wrapped.
#   2. The second run must print the same hash — it can only do that by
#      unwrapping what the first run stored.
#   3. After the stored bytes are replaced with junk, a run must still
#      exit 0 with a different hash: the store fails closed (a fresh key
#      for that run), never crashes, never trusts the junk.
# The script removes the stored value when it ends, so the machine is
# left as it was found.
#
# Usage: pwsh -File tests/Test-TrustKey.ps1 [-Executable <path>]
# Exit 0 = the round-trip and the fail-closed case both hold.

param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe')
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Executable).Path
$keyPath = 'HKCU:\Software\Snipit'

function Invoke-Snipit([string[]]$CliArgs) {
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
        if (!$child.WaitForExit(15000)) {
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

function Get-KeyHash {
    $result = Invoke-Snipit @('--trust-key-check')
    if ($result.ExitCode -ne 0) { throw "trust-key-check exited $($result.ExitCode): $($result.Stderr)" }
    if ($result.Stdout -notmatch 'trust-key-hash=([0-9A-F]{64})') { throw "trust-key-check printed no hash: $($result.Stdout)" }
    return $Matches[1]
}

try {
    $first = Get-KeyHash
    $second = Get-KeyHash
    if ($first -ne $second) { throw 'DPAPI round-trip failed: the second run did not unwrap the key the first run stored.' }
    $junk = [byte[]]::new(64)
    for ($i = 0; $i -lt $junk.Length; $i++) { $junk[$i] = 0xAB }
    Set-ItemProperty -Path $keyPath -Name TrustKey -Value $junk -Type Binary
    $third = Get-KeyHash
    if ($third -eq $first) { throw 'A corrupt trust key store did not fail closed.' }
    $line = 'DPAPI trust key: round-trip matched across processes; a corrupt store failed closed'
    Write-Host $line
    Write-Output "::notice title=DPAPI trust key::$line"
    if ($env:GITHUB_STEP_SUMMARY) { "### $line" >> $env:GITHUB_STEP_SUMMARY }
} finally {
    Remove-ItemProperty -Path $keyPath -Name TrustKey -ErrorAction SilentlyContinue
}
