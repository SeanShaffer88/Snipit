# Builds the Snipit portable installer: SnipitPortable_<version>.paf.exe.
#
# What a release hands out is two files: the setup program
# (packaging/build-setup.ps1) and this one, a PortableApps.com Format
# installer of the same payload. It replaces the portable zip the
# releases carried up to v0.34.0.
#
# SINCE THE SHARED-TOOLING ADOPTION (2026-12-08, DevTools
# portableapps/docs/24): this file is the thin per-project wrapper.
# The build itself — the installer pin check against the shared
# manifest, the release-mode preflight on the tree, the branding of
# a copy of the builder package, the wizard run under a time cap,
# the output-name normalization, and the read-back check on the
# built file — lives in ONE shared script, DevTools'
# portableapps/tools/build-paf.ps1, fetched at the pinned commit in
# packaging/crimsoninstall.json (devtools_paf_tools) and held to its
# recorded size + SHA-256 like every other pin here. No project
# forks that script: the PAF failure study (docs/24) traced the
# repeat release failures to seven hand-written copies of this
# build, no two alike, each fix landing in one copy only. What stays
# in THIS file is only what is Snipit's own:
#
#   1. The pins in packaging/crimsoninstall.json: CrimsonInstall
#      (the paf-tree tool) and the PortableApps.com Installer
#      package, each downloaded (or taken from -PackagerExe /
#      -Package) and used only if its size and SHA-256 are the ones
#      written there. What is downloaded for the Installer is an
#      NSIS package of the builder, not the builder:
#      PortableApps.comInstaller.exe is taken out of it with 7-Zip
#      (which a windows-latest runner carries) and the package
#      itself is never run.
#   2. The tree: `paf-tree` — the pinned CrimsonInstall — reads
#      packaging/installer.toml (its [paf] section is Snipit's part
#      of it) and the payload folder, and makes the PortableApps
#      tree. The tree is completed for Snipit:
#      - App\AppInfo\installer.ini with the upgrade rule written
#        out: App and Other are replaced, Data is preserved
#        ([MainDirectories] RemoveAppDirectory=true,
#        RemoveDataDirectory=false, RemoveOtherDirectory=true —
#        the PortableApps.com defaults, stated so they are read,
#        not assumed). This is the package-side cleanup contract:
#        an upgrade can never take the user's settings with it.
#      - The Data folder, present in the tree (the release-mode
#        preflight requires it; the package format keeps user data
#        there).
#      The app itself does the rest of the cleanup, by design: in
#      the package layout it resolves its data root to the package's
#      Data folder (Core AppDataPath.PortableAppsData), so settings
#      and logs live in Data and survive upgrades; a portable copy
#      keeps its workflow trust key in a file in Data instead of
#      HKCU (TrustKey), cannot set Start at login (StartAtLogin only
#      acts for installed copies), and restores the Print Screen
#      switch itself on exit, crash and logoff (PrintScreenKey). No
#      launcher handles Snipit's data: the stock PortableApps launcher
#      starts the real EXE under App\Snipit, where the runtime is.
#   3. The hand-off: the shared build is called with the tree, the
#      extracted builder folder, Snipit's banner
#      (packaging/paf-banner.bmp, 328x628, 24-bit — validated below
#      before the hand-off) and the program icon
#      (assets/icon.ico), with the time cap this build has always
#      used (900 s).
#
# The shared build then runs check-package.py --release on the tree
# BEFORE the wizard starts (a tree the preflight rejects never
# reaches the wizard), brands its own copy of the builder package —
# the wizard copies the builder package's App\installer\
# PortableApps.comInstaller.bmp/.ico into the tree and compiles
# them, and deletes any bitmap of that name placed in the tree
# itself, so the builder slot is the only branding place that
# survives (v0.35.0 shipped the wizard's default banner because the
# branding sat in the tree and nothing read the artifact back) —
# and runs check-package.py --check-built on the produced
# .paf.exe AFTER it: the compiled $PLUGINSDIR\modern-wizard.bmp
# must hash-match packaging/paf-banner.bmp, the PE icon frames must
# match the program icon, and installer.ini must keep Data. A
# portable is verified only when that read-back passes. The shared
# build also normalizes the output name: the wizard names its file
# with the four-part package version, and the name check renames it
# to SnipitPortable_<version>.paf.exe, the release name.
#
# Example (release pipeline):
#   packaging/build-paf.ps1 -PayloadDir dist/files -OutputDir dist-installer

[CmdletBinding()]
param(
    # Folder whose CONTENTS are the payload (the dotnet publish output,
    # with Snipit.exe at its root).
    [string]$PayloadDir = "dist/files",

    # Version to stamp. Defaults to Directory.Build.props, the repo's
    # one version source (the same default build-setup.ps1 uses).
    [string]$Version,

    # A copy of the pinned CrimsonInstall packager already on this
    # machine. If omitted, packaging/.tools is used, downloading the
    # pinned release asset there first when it is missing. Either way
    # the file is held to the pin in packaging/crimsoninstall.json.
    [string]$PackagerExe,

    # A copy of the PortableApps.com Installer package that is already
    # on this machine, to use instead of downloading one. It is held
    # to the same size and SHA-256.
    [string]$Package,

    # Where the built .paf.exe goes. Defaults to <repo>\dist-installer,
    # beside the Setup.exe build-setup.ps1 makes.
    [string]$OutputDir,

    # The hosted Windows runner opens the compiled root launcher with a
    # non-interactive command and checks that it reaches the nested app.
    [switch]$VerifyRootLaunch
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

function Sha256([string]$path) {
    return (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash.ToLowerInvariant()
}

# Read a BMP's size/format from its header (no decoder needed):
# BITMAPFILEHEADER (14 bytes, "BM") + BITMAPINFOHEADER (40 bytes).
# Returns width, height (absolute), bits-per-pixel and compression.
function Get-BmpInfo([string]$path) {
    $bytes = [System.IO.File]::ReadAllBytes($path)
    if ($bytes.Length -lt 54 -or $bytes[0] -ne 0x42 -or $bytes[1] -ne 0x4D) {
        throw "$path is not a BMP file."
    }
    $headerSize = [System.BitConverter]::ToInt32($bytes, 14)
    if ($headerSize -ne 40) { throw "$path is not a 40-byte BITMAPINFOHEADER BMP." }
    return [pscustomobject]@{
        Width        = [System.BitConverter]::ToInt32($bytes, 18)
        Height       = [Math]::Abs([System.BitConverter]::ToInt32($bytes, 22))
        BitsPerPixel = [System.BitConverter]::ToInt16($bytes, 28)
        Compression  = [System.BitConverter]::ToInt32($bytes, 30)
    }
}

# Run a program to the end with its output captured and a timeout:
# a windowed program is not waited for by PowerShell unless it is made
# to, and the official builder waits forever on a prompt when a tree
# is incomplete. Used here for 7-Zip extraction: the one external
# program this wrapper still drives itself (the shared build drives
# the wizard).
function Invoke-Program([string]$file, [string[]]$arguments, [int]$seconds = 600) {
    $psi = [System.Diagnostics.ProcessStartInfo]::new()
    $psi.FileName = $file
    foreach ($a in $arguments) { $psi.ArgumentList.Add($a) }
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
    $psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8
    $psi.CreateNoWindow = $true
    $process = [System.Diagnostics.Process]::Start($psi)
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    $finished = $process.WaitForExit($seconds * 1000)
    if (-not $finished) {
        try { $process.Kill($true) } catch { }
        return [pscustomobject]@{ Code = -1; Out = ""; Err = "timed out after $seconds s" }
    }
    $process.WaitForExit()
    return [pscustomobject]@{ Code = $process.ExitCode; Out = $stdout.Result; Err = $stderr.Result }
}

# Run CrimsonInstall with stdout/stderr redirected to files and a real
# exit code, parsing its JSON (the same fix as build-setup.ps1: the
# old pipe closed early in CI and failed steps that had succeeded).
function Invoke-CrimsonJson([string]$tool, [string[]]$arguments) {
    $tag = [guid]::NewGuid().ToString('N')
    $stdoutPath = Join-Path ([IO.Path]::GetTempPath()) "crimson-$tag.out"
    $stderrPath = Join-Path ([IO.Path]::GetTempPath()) "crimson-$tag.err"
    try {
        $argLine = ($arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
        $proc = Start-Process -FilePath $tool -ArgumentList $argLine -Wait -PassThru -NoNewWindow -RedirectStandardOutput $stdoutPath -RedirectStandardError $stderrPath
        $raw = Get-Content -LiteralPath $stdoutPath -Raw
        if ($proc.ExitCode -ne 0) {
            $errText = Get-Content -LiteralPath $stderrPath -Raw
            throw "CrimsonInstall $($arguments[0]) failed (exit $($proc.ExitCode)): $errText $raw"
        }
        if (-not $raw) { throw "CrimsonInstall $($arguments[0]) produced no output" }
        return ($raw | ConvertFrom-Json)
    } finally {
        Remove-Item -LiteralPath $stdoutPath, $stderrPath -Force -ErrorAction SilentlyContinue
    }
}

# Download one pinned file, or take the copy that is already here, and
# hold it to the pin either way. A file that is not the pinned one is
# deleted and the script stops: it is somebody else's program, and it
# is not run.
function Get-Pinned([string]$name, [string]$url, [long]$size, [string]$sha256, [string]$dest, [string]$local) {
    if ($local) {
        Copy-Item -LiteralPath (Resolve-Path $local).Path -Destination $dest
        Write-Host "  taken from $local"
    } else {
        for ($attempt = 1; $attempt -le 4 -and -not (Test-Path -LiteralPath $dest); $attempt++) {
            try {
                Invoke-WebRequest -Uri $url -OutFile $dest -UseBasicParsing -MaximumRedirection 5
                Write-Host "  downloaded from $url"
            } catch {
                Write-Host "  attempt ${attempt}: $($_.Exception.Message)"
                Remove-Item -LiteralPath $dest -Force -ErrorAction SilentlyContinue
                Start-Sleep -Seconds (5 * $attempt)
            }
        }
    }
    if (-not (Test-Path -LiteralPath $dest)) {
        throw "$name could not be downloaded from $url"
    }
    $gotSize = (Get-Item -LiteralPath $dest).Length
    $gotSum = Sha256 $dest
    Write-Host "  $gotSize bytes, sha256 $gotSum"
    if ($gotSize -ne $size -or $gotSum -ne $sha256) {
        Remove-Item -LiteralPath $dest -Force -ErrorAction SilentlyContinue
        throw "That is not the file packaging/crimsoninstall.json names ($size bytes, sha256 $sha256). It was not run."
    }
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$pins = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'crimsoninstall.json') | ConvertFrom-Json

if (-not $Version) {
    $props = [xml](Get-Content (Join-Path $repoRoot 'Directory.Build.props'))
    $Version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
    if (-not $Version) { throw 'Could not read the version from Directory.Build.props.' }
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "The version is '$Version', not three numbers" }
$padded = "$Version.0"
$pafName = "SnipitPortable_$Version.paf.exe"
Write-Host "=== portable installer: Snipit $Version ==="

$PayloadDir = (Resolve-Path (Join-Path $repoRoot $PayloadDir)).Path
if (-not (Test-Path (Join-Path $PayloadDir 'Snipit.exe'))) {
    throw "Payload $PayloadDir does not contain Snipit.exe — pass the dotnet publish folder."
}
$carried = @(Get-ChildItem -LiteralPath $PayloadDir -Recurse -File -Force).Count
if (-not $OutputDir) { $OutputDir = Join-Path $repoRoot 'dist-installer' }
New-Item -ItemType Directory -Force $OutputDir | Out-Null
$OutputDir = (Resolve-Path $OutputDir).Path

$sevenZip = $null
foreach ($candidate in @("C:\Program Files\7-Zip\7z.exe", "C:\Program Files (x86)\7-Zip\7z.exe")) {
    if (Test-Path -LiteralPath $candidate) { $sevenZip = $candidate; break }
}
if (-not $sevenZip) {
    $found = Get-Command '7z.exe' -ErrorAction SilentlyContinue
    if ($found) { $sevenZip = $found.Source }
}
if (-not $sevenZip) {
    throw '7-Zip is not on this machine, and the PortableApps.com Installer is taken out of its package with nothing else. A windows-latest runner carries it.'
}

$work = Join-Path ([IO.Path]::GetTempPath()) "snipit-paf-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Force $work | Out-Null
try {
    # ---- 0. the shared DevTools build tools, at the pinned commit ---
    # build-paf.ps1 + check-package.py + tools-manifest.json from
    # SeanShaffer88/DevTools, fetched at the commit packaging/
    # crimsoninstall.json pins (devtools_paf_tools) and held to the
    # size + SHA-256 recorded there. The three files must sit side by
    # side: the shared build finds the preflight and the manifest
    # next to itself.
    $toolsPin = $pins.devtools_paf_tools
    if (-not $toolsPin) { throw "packaging/crimsoninstall.json has no devtools_paf_tools pin — the shared build cannot be fetched at a pinned commit." }
    $sharedDir = Join-Path $work 'devtools-paf'
    New-Item -ItemType Directory -Force $sharedDir | Out-Null
    Write-Host "--- shared DevTools PAF tools at commit $($toolsPin.commit)"
    foreach ($name in @('build-paf.ps1', 'check-package.py', 'tools-manifest.json')) {
        $filePin = $toolsPin.files.$name
        if (-not $filePin) { throw "packaging/crimsoninstall.json pins no size/SHA-256 for the shared tool file '$name'." }
        $url = "https://raw.githubusercontent.com/SeanShaffer88/DevTools/$($toolsPin.commit)/portableapps/tools/$name"
        Get-Pinned $name $url ([long]$filePin.size) $filePin.sha256 (Join-Path $sharedDir $name) $null
    }
    $sharedBuild = Join-Path $sharedDir 'build-paf.ps1'

    # ---- CrimsonInstall: the pinned packager, checked ------------------
    $ci = $pins.crimsoninstall
    Write-Host "--- CrimsonInstall $($ci.version): $($ci.asset)"
    $stubDest = Join-Path $work $ci.asset
    if ($PackagerExe) {
        Get-Pinned $ci.asset $ci.url ([long]$ci.size) $ci.sha256 $stubDest $PackagerExe
    } else {
        $cacheDir = Join-Path $PSScriptRoot '.tools'
        New-Item -ItemType Directory -Force $cacheDir | Out-Null
        $cached = Join-Path $cacheDir $ci.asset
        if (Test-Path -LiteralPath $cached) {
            Get-Pinned $ci.asset $ci.url ([long]$ci.size) $ci.sha256 $stubDest $cached
        } else {
            Get-Pinned $ci.asset $ci.url ([long]$ci.size) $ci.sha256 $cached ''
            Copy-Item -LiteralPath $cached -Destination $stubDest
        }
    }
    $tool = $stubDest
    $stubInfo = Invoke-CrimsonJson $tool @('inspect', $tool, '--json')
    if ($stubInfo.bundle) {
        throw 'The packager exe already carries a bundle — it is not a clean stub, and it is not used as the paf-tree tool.'
    }

    # ---- 1. the PortableApps.com Installer, out of its package --------
    $pin = $pins.portableapps_installer
    $pkgDir = Join-Path $work 'portableapps'
    New-Item -ItemType Directory -Force $pkgDir | Out-Null
    $pkg = Join-Path $pkgDir $pin.asset
    Write-Host "--- PortableApps.com Installer $($pin.version): $($pin.asset)"
    Get-Pinned $pin.asset $pin.url ([long]$pin.size) $pin.sha256 $pkg $Package

    $builderDir = Join-Path $pkgDir 'builder'
    Write-Host "--- take the builder out of its package: $sevenZip"
    $r = Invoke-Program $sevenZip @('x', '-y', "-o$builderDir", $pkg) 120
    if ($r.Code -ne 0) { throw "7-Zip could not open the package (exit $($r.Code)): $($r.Out) $($r.Err)" }
    $builder = Join-Path $builderDir 'PortableApps.comInstaller.exe'
    if (-not (Test-Path -LiteralPath $builder)) {
        throw "The package holds no PortableApps.comInstaller.exe at its root."
    }
    Write-Host "  builder: $((Get-Item -LiteralPath $builder).Length) bytes"

    # The official wizard insists on a root EXE even when [Control] Start
    # names a nested app. Generate a real launcher, not a .NET apphost copy.
    $launcherPin = $pins.portableapps_launcher_generator
    if (-not $launcherPin) { throw 'No PortableApps Launcher Generator pin.' }
    $launcherPackage = Join-Path $pkgDir $launcherPin.asset
    Get-Pinned $launcherPin.asset $launcherPin.url ([long]$launcherPin.size) $launcherPin.sha256 $launcherPackage $null
    $launcherDir = Join-Path $pkgDir 'launcher-generator'
    $r = Invoke-Program $sevenZip @('x', '-y', "-o$launcherDir", $launcherPackage) 120
    if ($r.Code -ne 0) { throw "Cannot read the Launcher Generator package: $($r.Err)" }
    $generatorExe = Join-Path $launcherDir 'PortableApps.comLauncherGenerator.exe'
    if ((Get-Item -LiteralPath $generatorExe).VersionInfo.FileVersion -ne "$($launcherPin.version).0") {
        throw 'The extracted Launcher Generator version does not match its pin.'
    }
    # No branding here any more: the shared build copies this folder
    # to a temp dir and brands the COPY (banner + icon into its
    # App\installer slot, hash-checked) — the wizard compiles the
    # slot files into the .paf.exe and deletes any bitmap placed in
    # the tree, so the slot in the builder package is the only
    # branding place that survives.

    # ---- the banner, validated before the hand-off ---------------------
    $bannerSrc = Join-Path $PSScriptRoot 'paf-banner.bmp'
    $bannerInfo = Get-BmpInfo $bannerSrc
    if ($bannerInfo.Width -ne 328 -or $bannerInfo.Height -ne 628 -or
        $bannerInfo.BitsPerPixel -ne 24 -or $bannerInfo.Compression -ne 0) {
        throw "packaging/paf-banner.bmp must be 328x628, 24-bit, uncompressed (got $($bannerInfo.Width)x$($bannerInfo.Height), $($bannerInfo.BitsPerPixel)-bit, compression $($bannerInfo.Compression))."
    }
    $iconSrc = Join-Path $repoRoot 'assets\icon.ico'
    if (-not (Test-Path -LiteralPath $iconSrc)) { throw "The program icon is missing: $iconSrc" }

    # ---- 2. the tree ----------------------------------------------------
    # The manifest is passed in place: its license_file and icon_file are
    # written relative to packaging\ (../LICENSE, ../assets/icon.ico),
    # exactly as build-setup.ps1's pack step sees them.
    $tree = Join-Path $work 'SnipitPortable'
    Write-Host '--- paf-tree'
    $made = Invoke-CrimsonJson $tool @(
        'paf-tree', '--manifest', (Join-Path $PSScriptRoot 'installer.toml'),
        '--payload', $PayloadDir, '--out', $tree,
        '--version', $Version, '--json')
    $problems = New-Object System.Collections.Generic.List[string]
    if ($made.ok -ne $true) { $problems.Add('paf-tree did not say ok') }
    if ($made.appid -cne 'SnipitPortable') { $problems.Add("paf-tree built appid '$($made.appid)', not SnipitPortable") }
    if ($made.package_version -cne $padded) { $problems.Add("paf-tree reports package version '$($made.package_version)'; $pafName was packed for $padded") }
    if ([int]$made.payload_files -ne $carried) { $problems.Add("paf-tree reports $($made.payload_files) payload files; the folder holds $carried") }
    if ($problems.Count -gt 0) { throw "The portable tree failed verification: $($problems -join '; ')." }

    # ---- 3. complete the tree for Snipit --------------------------------
    Write-Host '--- complete the tree'
    $payloadInTree = Join-Path $tree 'App\Snipit'
    $payloadExe = Join-Path $payloadInTree 'Snipit.exe'
    if (-not (Test-Path -LiteralPath $payloadExe)) {
        throw "The tree holds no payload exe at App\Snipit\Snipit.exe."
    }
    # The compiler will write the real launcher at this name; first remove
    # the unusable apphost copy left by paf-tree, only when it matches.
    $unusedCopy = Join-Path $tree 'SnipitPortable.exe'
    if (Test-Path -LiteralPath $unusedCopy) {
        if ((Sha256 $unusedCopy) -ne (Sha256 $payloadExe)) {
            throw 'The root SnipitPortable.exe differs from the payload; refusing to remove it.'
        }
        Remove-Item -LiteralPath $unusedCopy
    }
    $appInfo = Join-Path $tree 'App\AppInfo\appinfo.ini'
    $infoText = [System.IO.File]::ReadAllText($appInfo)
    $oldStart = '(?m)^Start=App[\\/]Snipit[\\/]Snipit\.exe(?=\r?$)'
    if ($infoText -notmatch $oldStart) { throw 'Unexpected original PortableApps start path.' }
    [System.IO.File]::WriteAllText($appInfo, ($infoText -replace $oldStart, 'Start=SnipitPortable.exe'))
    $launcherConfigDir = Join-Path $tree 'App\AppInfo\Launcher'
    New-Item -ItemType Directory -Path $launcherConfigDir | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'SnipitPortable.ini') -Destination $launcherConfigDir
    $portableSource = Join-Path $tree 'Other\Source'
    New-Item -ItemType Directory -Path $portableSource -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $launcherDir 'Other\Source') -Destination (Join-Path $portableSource 'PortableAppsLauncher') -Recurse
    # The upgrade rule, written out (the PortableApps.com defaults):
    # App and Other are replaced on upgrade, Data is preserved.
    $installerIni = Join-Path $tree 'App\AppInfo\installer.ini'
    if (Test-Path -LiteralPath $installerIni) {
        throw "paf-tree already wrote App\AppInfo\installer.ini; refusing to overwrite it blindly."
    }
    [System.IO.File]::WriteAllText($installerIni,
        "[CheckRunning]`r`nCloseEXE=Snipit.exe`r`n`r`n[MainDirectories]`r`nRemoveAppDirectory=true`r`nRemoveDataDirectory=false`r`nRemoveOtherDirectory=true`r`n")
    # The Data folder belongs in the tree: the package format keeps
    # user data there, and the shared preflight in release mode
    # requires the folder present before the wizard starts.
    $dataDir = Join-Path $tree 'Data'
    if (-not (Test-Path -LiteralPath $dataDir)) {
        New-Item -ItemType Directory -Force $dataDir | Out-Null
        Write-Host '  Data folder created in the tree (paf-tree left none)'
    }
    # No banner goes in the tree: the wizard deletes tree-side
    # bitmaps and compiles the builder package's own (the shared
    # build brands its copy of the builder package).

    # ---- 4. the shared build ---------------------------------------------
    # The shared script runs, in order: the manifest pin check on the
    # installer tool, the release-mode preflight on this tree, the
    # branding of its own installer copy, the wizard run under the
    # time cap, the output-name check (the wizard's four-part name is
    # renamed to SnipitPortable_<version>.paf.exe), and the read-back
    # check on the built file. A failure in any step stops this
    # script with it. 900 s is the cap this build has always used:
    # the builder's own work takes minutes, so a timeout here means
    # a prompt, not slow compression.
    Write-Host '--- shared DevTools build (build-paf.ps1)'
    & $sharedBuild -PackageDir $tree -InstallerDir $builderDir `
        -Banner $bannerSrc -Icon $iconSrc -SevenZip $sevenZip `
        -LauncherGeneratorDir $launcherDir -BuildTimeoutSec 900

    $paf = Join-Path $work $pafName
    if (-not (Test-Path -LiteralPath $paf)) {
        throw "The shared build reported success but $pafName does not sit beside the tree."
    }
    $bytes = [System.IO.File]::ReadAllBytes($paf)
    if ($bytes.Length -lt 2 -or $bytes[0] -ne 0x4D -or $bytes[1] -ne 0x5A) {
        throw "$pafName does not start with MZ: it is not a Windows program."
    }
    $inventory = Invoke-Program $sevenZip @('l', '-slt', $paf) 120
    if ($inventory.Code -ne 0 -or $inventory.Out -notmatch '(?m)^Path = App[\\/]Snipit[\\/]Snipit\.exe\r?$' -or
        $inventory.Out -notmatch '(?m)^Path = SnipitPortable\.exe\r?$') {
        throw "$pafName must contain both the generated root launcher and the nested Snipit executable."
    }
    if ($VerifyRootLaunch) {
        if (Get-Process -Name Snipit,SnipitPortable -ErrorAction SilentlyContinue) {
            throw 'Close the Snipit processes before running the isolated portable launch check.'
        }
        $checkTree = Join-Path $work 'launch-proof\SnipitPortable'
        $proofExtract = Invoke-Program $sevenZip @('x', '-y', "-o$checkTree", $paf) 120
        if ($proofExtract.Code -ne 0) { throw "Cannot read back the built portable package: $($proofExtract.Err)" }
        $packedRoot = Join-Path $checkTree 'SnipitPortable.exe'
        $packedApp = Join-Path $checkTree 'App\Snipit\Snipit.exe'
        if ((Sha256 $packedRoot) -eq (Sha256 $packedApp)) { throw 'The packaged launcher is a copy of the payload.' }
        $checkData = Join-Path $checkTree 'Data'
        New-Item -ItemType Directory -Path $checkData -Force | Out-Null
        $check = Invoke-Program $packedRoot @('--trust-key-check') 20
        if ($check.Code -ne 0 -or -not (Test-Path -LiteralPath (Join-Path $checkData 'trust.key'))) {
            throw "The packaged root launcher did not reach Snipit and write into its own Data folder: $($check.Err)"
        }
        Write-Host 'Verified the generated root launcher reaches the packaged app and the app keeps its test key in Data.'
        & (Join-Path $PSScriptRoot '..\tests\Test-LibraryRelocation.ps1') -PackagedRoot $checkTree
    }

    $outFile = Join-Path $OutputDir $pafName
    Copy-Item -LiteralPath $paf -Destination $outFile -Force
    Write-Host "Built $outFile"
    Write-Host "  size:   $((Get-Item -LiteralPath $outFile).Length) bytes"
    Write-Host "  sha256: $(Sha256 $outFile)"
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
