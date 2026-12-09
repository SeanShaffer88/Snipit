# Snipit — build the Setup.exe with CrimsonInstall (replaces Inno Setup).
#
# Packs the self-contained publish output (dist/files, the same payload
# installer.iss used to package) into Snipit-v<Version>-x64-Setup.exe
# using packaging/installer.toml, then inspect-verifies the stamped
# identity and payload before reporting success.
#
# The packager is the pinned CrimsonInstall release exe: it is both the
# pack tool and the stub it stamps + appends the bundle to. The pin is
# verified against the hardcoded SHA256 below (same pinning discipline
# as tools/ffmpeg.json). Bump both together to move packager versions.
#
# Usage:
#   pwsh -File packaging/build-setup.ps1 [-PayloadDir dist/files]
#       [-Version 0.29.2] [-PackagerExe <path>] [-OutDir dist-installer]
# -Version defaults to Directory.Build.props (the repo's one version
# source) and is passed to pack as an override, so the manifest's copy
# can never drift the shipped version.
[CmdletBinding()]
param(
    [string]$PayloadDir = "dist/files",
    [string]$Version,
    [string]$PackagerExe,
    [string]$OutDir = "dist-installer"
)

$ErrorActionPreference = "Stop"

# Run the CrimsonInstall tool with stdout/stderr redirected to files
# and a real exit code (same fix as ytTrayDL's build-setup.ps1 and
# ChatJimmy-Tray's build-release.ps1): the old `& $exe ... --json |
# ConvertFrom-Json` pipe closed early in CI and failed the pack step
# even though the pack itself succeeded.
function Invoke-CrimsonJson([string[]]$Arguments) {
    $tag = [guid]::NewGuid().ToString('N')
    $stdoutPath = Join-Path ([IO.Path]::GetTempPath()) "crimson-$tag.out"
    $stderrPath = Join-Path ([IO.Path]::GetTempPath()) "crimson-$tag.err"
    try {
        $argLine = ($Arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
        $proc = Start-Process -FilePath $PackagerExe -ArgumentList $argLine -Wait -PassThru -NoNewWindow -RedirectStandardOutput $stdoutPath -RedirectStandardError $stderrPath
        $raw = Get-Content -LiteralPath $stdoutPath -Raw
        if ($proc.ExitCode -ne 0) {
            $errText = Get-Content -LiteralPath $stderrPath -Raw
            throw "CrimsonInstall $($Arguments[0]) failed (exit $($proc.ExitCode)): $errText $raw"
        }
        if (-not $raw) { throw "CrimsonInstall $($Arguments[0]) produced no output" }
        return ($raw | ConvertFrom-Json)
    } finally {
        Remove-Item -LiteralPath $stdoutPath, $stderrPath -Force -ErrorAction SilentlyContinue
    }
}

$repo = Split-Path -Parent $PSScriptRoot

# v0.13.0 (released 2026-12-05): close-running support, one-installer lock,
# --verify --repair-if-needed, components, task phases, high contrast.
$CrimsonVersion = "0.15.0"
$CrimsonSha256  = "32a8f3d6dee8779a49deb9e36a58aa232d2c488572f4fbe9345f7cbbde49cd7a"
$CrimsonAsset   = "CrimsonInstall-v$CrimsonVersion-x64-Setup.exe"
$CrimsonUrl     = "https://github.com/SeanShaffer88/CrimsonInstall/releases/download/v$CrimsonVersion/$CrimsonAsset"

if (-not $Version) {
    $props = [xml](Get-Content (Join-Path $repo "Directory.Build.props"))
    $Version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
    if (-not $Version) { throw "Could not read <Version> from Directory.Build.props." }
}

$payloadPath = Join-Path $repo $PayloadDir
if (-not (Test-Path (Join-Path $payloadPath "Snipit.exe"))) {
    throw "Payload '$payloadPath' has no Snipit.exe at its root — publish the app first (dotnet publish src/Snipit.App -c Release -r win-x64 --self-contained true -o dist/files)."
}

# --- Packager: supplied, cached, or downloaded (hash-pinned) ---
if (-not $PackagerExe) {
    $cacheDir = Join-Path $repo "packaging/.tools"
    $PackagerExe = Join-Path $cacheDir $CrimsonAsset
    if (-not (Test-Path $PackagerExe)) {
        New-Item -ItemType Directory -Force $cacheDir | Out-Null
        Write-Host "Downloading CrimsonInstall v$CrimsonVersion packager…"
        Invoke-WebRequest -Uri $CrimsonUrl -OutFile $PackagerExe
    }
}
$hash = (Get-FileHash $PackagerExe -Algorithm SHA256).Hash.ToLower()
if ($hash -ne $CrimsonSha256) { throw "CrimsonInstall packager SHA256 mismatch: got $hash, pin says $CrimsonSha256." }

# Pack from a copy: the tool and the stub are the same file, and pack
# must never read a file it might also be treated as output for.
$work = Join-Path ([System.IO.Path]::GetTempPath()) ("snipit-pack-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force $work | Out-Null
try {
    $stub = Join-Path $work "stub.exe"
    Copy-Item $PackagerExe $stub

    $stubInfo = Invoke-CrimsonJson @('inspect', $stub, '--json')
    if ($stubInfo.bundle) { throw "Packager exe already carries a bundle — it is not a clean stub." }

    New-Item -ItemType Directory -Force (Join-Path $repo $OutDir) | Out-Null
    $outName = "Snipit-v$Version-x64-Setup.exe"
    $outPath = Join-Path (Join-Path $repo $OutDir) $outName

    $pack = Invoke-CrimsonJson @('pack', `
        '--manifest', (Join-Path $repo "packaging/installer.toml"), `
        '--payload', $payloadPath, `
        '--stub', $stub, `
        '--out', $outPath, `
        '--version', $Version, `
        '--json')
    if (-not $pack.ok) { throw "CrimsonInstall pack failed." }
    if (-not $pack.stamped.version -or -not $pack.stamped.icon) {
        throw "Pack did not stamp version info and icon (stamped: $($pack.stamped | ConvertTo-Json -Compress))."
    }

    # --- Verify the packed installer against the manifest ---
    $insp = Invoke-CrimsonJson @('inspect', $outPath, '--json')
    $problems = @()
    if (-not $insp.bundle)                       { $problems += "bundle missing" }
    if (-not $insp.crc_ok)                       { $problems += "bundle CRC not ok" }
    if ($insp.program_name -ne "Snipit")         { $problems += "program_name is '$($insp.program_name)'" }
    if ($insp.version -ne $Version)              { $problems += "version is '$($insp.version)', expected '$Version'" }
    if ($insp.exe_name -ne "Snipit.exe")         { $problems += "exe_name is '$($insp.exe_name)'" }
    if ($insp.version_info.ProductName -ne "Snipit")      { $problems += "VERSIONINFO ProductName is '$($insp.version_info.ProductName)'" }
    if ($insp.version_info.FileVersion -ne $Version)      { $problems += "VERSIONINFO FileVersion is '$($insp.version_info.FileVersion)'" }
    if ($insp.version_info.CompanyName -ne "Sean Shaffer") { $problems += "VERSIONINFO CompanyName is '$($insp.version_info.CompanyName)'" }
    if ($insp.version_info.OriginalFilename -ne $outName) { $problems += "VERSIONINFO OriginalFilename is '$($insp.version_info.OriginalFilename)'" }
    if (-not $insp.payload -or $insp.payload.Count -lt 50) { $problems += "payload has only $($insp.payload.Count) entries" }
    if ($problems.Count) { throw "Packed installer failed verification: $($problems -join '; ')." }

    Write-Host "Packed $outName — $($pack.size) bytes, sha256 $($pack.sha256)"
    Write-Host "Verified: Snipit $Version, $($insp.payload.Count) payload files, stamped VERSIONINFO + icon, CRC ok."
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
