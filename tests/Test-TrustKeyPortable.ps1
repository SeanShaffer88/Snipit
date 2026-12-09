# Test-TrustKeyPortable.ps1 — prove the portable copy's DPAPI trust key
# store end to end.
#
# QUALITY.md marks the portable trust key store Unverified: the installed
# (registry) store has a CI proof (tests/Test-TrustKey.ps1), but the
# portable file store had none. This script copies the built app into a
# scratch folder, adds a "data" folder beside the exe — the switch that
# makes a copy portable — and drives its --trust-key-check mode in three
# separate processes:
#   1. The first run creates the key and stores it DPAPI-wrapped in
#      data\trust.key. The stored file must be longer than the raw
#      32-byte key (it is wrapped, not raw), and no HKCU value may
#      appear: a portable copy writes nothing to the host registry.
#   2. The second run must print the same hash — it can only do that by
#      unwrapping the file the first run stored.
#   3. After the stored file bytes are replaced with junk, a run must
#      still exit 0 with a different hash: the store fails closed (a
#      fresh key for that run), never crashes, never trusts the junk.
# The scratch folder is deleted when the script ends, so the machine is
# left as it was found.
#
# Usage: pwsh -File tests/Test-TrustKeyPortable.ps1 [-Executable <path>]
# Exit 0 = the portable round-trip and the fail-closed case both hold.

param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe')
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Executable).Path
$sourceDir = Split-Path $exe
$keyPath = 'HKCU:\Software\Snipit'
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('snipit-portable-' + [Guid]::NewGuid().ToString('N'))
$portableDir = Join-Path $scratch 'app'
$dataDir = Join-Path $portableDir 'data'
$keyFile = Join-Path $dataDir 'trust.key'
$portableExe = Join-Path $portableDir 'Snipit.exe'

function Invoke-Portable([string[]]$CliArgs) {
    $info = [System.Diagnostics.ProcessStartInfo]::new($portableExe)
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
            throw ('Portable Snipit did not exit: ' + ($CliArgs -join ' '))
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
    $result = Invoke-Portable @('--trust-key-check')
    if ($result.ExitCode -ne 0) { throw "trust-key-check exited $($result.ExitCode): $($result.Stderr)" }
    if ($result.Stdout -notmatch 'trust-key-hash=([0-9A-F]{64})') { throw "trust-key-check printed no hash: $($result.Stdout)" }
    return $Matches[1]
}

try {
    New-Item -ItemType Directory -Path $portableDir -Force | Out-Null
    Copy-Item -Path (Join-Path $sourceDir '*') -Destination $portableDir -Recurse -Force
    New-Item -ItemType Directory -Path $dataDir -Force | Out-Null
    Remove-ItemProperty -Path $keyPath -Name TrustKey -ErrorAction SilentlyContinue

    $first = Get-KeyHash
    if (-not (Test-Path -LiteralPath $keyFile)) { throw 'The portable run wrote no trust.key file into its data folder.' }
    $stored = Get-Item -LiteralPath $keyFile
    if ($stored.Length -le 32) { throw "The portable trust.key holds $($stored.Length) bytes; a DPAPI-wrapped key is longer than the raw 32-byte key." }
    $reg = Get-ItemProperty -Path $keyPath -Name TrustKey -ErrorAction SilentlyContinue
    if ($null -ne $reg) { throw 'The portable run wrote the trust key to the host registry; a portable copy must keep it in its data folder.' }

    $second = Get-KeyHash
    if ($first -ne $second) { throw 'Portable DPAPI round-trip failed: the second run did not unwrap the key the first run stored.' }

    $junk = [byte[]]::new(64)
    for ($i = 0; $i -lt $junk.Length; $i++) { $junk[$i] = 0xAB }
    [IO.File]::WriteAllBytes($keyFile, $junk)
    $third = Get-KeyHash
    if ($third -eq $first) { throw 'A corrupt portable trust key store did not fail closed.' }

    $line = 'DPAPI trust key (portable): round-trip matched across processes; a corrupt store failed closed; the host registry stayed untouched'
    Write-Host $line
    Write-Output "::notice title=DPAPI trust key (portable)::$line"
    if ($env:GITHUB_STEP_SUMMARY) { "### $line" >> $env:GITHUB_STEP_SUMMARY }
} finally {
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
    Remove-ItemProperty -Path $keyPath -Name TrustKey -ErrorAction SilentlyContinue
}
