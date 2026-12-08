# Builds the Snipit portable installer: SnipitPortable_<version>.paf.exe.
#
# What a release hands out is two files: the setup program
# (packaging/build-setup.ps1) and this one, a PortableApps.com Format
# installer of the same payload. It replaces the portable zip the
# releases carried up to v0.34.0. The steps:
#
#   1. The PortableApps.com Installer, the release pinned as
#      portableapps_installer in packaging/crimsoninstall.json. It is
#      downloaded (or taken from -Package), and it is used only if its
#      size and SHA-256 are the ones written there. What is downloaded
#      is an NSIS package of the builder, not the builder:
#      PortableApps.comInstaller.exe is taken out of it with 7-Zip
#      (which a windows-latest runner carries) and the package itself
#      is never run. The extracted builder package is also where the
#      branding goes: its App\installer\PortableApps.comInstaller.bmp
#      and .ico are replaced with Snipit's banner and program icon,
#      hash-checked, before the wizard runs — the wizard copies those
#      two files into the tree and compiles them, and deletes any
#      bitmap of that name placed in the tree itself (see the note at
#      the bottom of this file).
#   2. `paf-tree`: CrimsonInstall — the pinned packager the release
#      workflow already downloads, held to its pin in
#      packaging/crimsoninstall.json — reads packaging/installer.toml
#      (its [paf] section is Snipit's part of it) and the payload
#      folder, and makes the PortableApps tree.
#   3. The tree is completed for Snipit:
#      - App\AppInfo\installer.ini with the upgrade rule written out:
#        App and Other are replaced, Data is preserved
#        ([MainDirectories] RemoveAppDirectory=true,
#        RemoveDataDirectory=false, RemoveOtherDirectory=true —
#        the PortableApps.com defaults, stated so they are read, not
#        assumed). This is the package-side cleanup contract: an
#        upgrade can never take the user's settings with it.
#      The app itself does the rest of the cleanup, by design: in the
#      package layout it resolves its data root to the package's Data
#      folder (Core AppDataPath.PortableAppsData), so settings and
#      logs live in Data and survive upgrades; a portable copy keeps
#      its workflow trust key in a file in Data instead of HKCU
#      (TrustKey), cannot set Start at login (StartAtLogin only acts
#      for installed copies), and restores the Print Screen switch
#      itself on exit, crash and logoff (PrintScreenKey). No launcher
#      registry redirection is needed because a portable run leaves
#      no host state behind for one to clean.
#   4. The builder runs on the tree under a timeout (an incomplete
#      tree makes it wait forever on a prompt; the timeout turns that
#      into an error). The produced file is found on disk, not taken
#      from any report: exactly one SnipitPortable_*.paf.exe must sit
#      beside the tree. The builder names it with the package version
#      (four parts); a four-part padded name is renamed to the
#      three-part release name. Before the file is handed out it is
#      read back: 7-Zip opens the built .paf.exe and the preflight
#      proves the compiled-in banner is Snipit's (the wizard image,
#      hash-equal to packaging/paf-banner.bmp), the installer's file
#      icon carries the program icon's frame, the Data-preserving
#      upgrade rule is inside, and no portable .zip was produced.
#      A failure there stops the build — v0.35.0 shipped the wizard's
#      default banner because nothing read the artifact back.
#
# NOTE on the banner (verified against the official installer
# 3.9.26's own wizard source, Other\Source\InstallerWizard.nsi in
# the pinned package, and against the shipped v0.35.0 artifact):
# before compiling, the wizard deletes any
# Other\Source\PortableApps.comInstaller.bmp already in the tree and
# copies in the one from the builder package's own App\installer
# folder. A banner placed only in the tree therefore never shows —
# v0.35.0's .paf.exe carried the wizard's default image, proven by
# extracting the shipped file and finding the default bitmap at
# $PLUGINSDIR\modern-wizard.bmp. The branding that compiles is the
# builder package's: step 1b above replaces App\installer\
# PortableApps.comInstaller.bmp with packaging/paf-banner.bmp and
# App\installer\PortableApps.comInstaller.ico with assets/icon.ico
# inside the extracted builder package, and step 4 reads the built
# .paf.exe back to prove both landed. (The header bitmap, generated
# from AppInfo's appicon.ico with the wizard's MakeHeader tool, was
# never the problem.)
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
    [string]$OutputDir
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

# The largest PNG frame of an .ico file (the 256px frame, width byte
# 0), returned as raw bytes — the same bytes a compiled exe carries
# in its icon resources, so a byte search proves an exe was built
# from this icon.
function Get-IcoPngFrame([string]$path) {
    $bytes = [System.IO.File]::ReadAllBytes($path)
    if ($bytes.Length -lt 6 -or $bytes[0] -ne 0 -or $bytes[1] -ne 0 -or $bytes[2] -ne 1 -or $bytes[3] -ne 0) {
        throw "$path is not an .ico file."
    }
    $count = [System.BitConverter]::ToUInt16($bytes, 4)
    for ($i = 0; $i -lt $count; $i++) {
        $off = 6 + ($i * 16)
        $width = $bytes[$off]
        $size = [System.BitConverter]::ToInt32($bytes, $off + 8)
        $dataOff = [System.BitConverter]::ToInt32($bytes, $off + 12)
        if ($width -eq 0 -and $size -gt 8 -and $dataOff + $size -le $bytes.Length -and
            $bytes[$dataOff] -eq 0x89 -and $bytes[$dataOff + 1] -eq 0x50 -and
            $bytes[$dataOff + 2] -eq 0x4E -and $bytes[$dataOff + 3] -eq 0x47) {
            return ,$bytes[$dataOff..($dataOff + $size - 1)]
        }
    }
    throw "$path has no 256px PNG frame."
}

# True when $needle's bytes occur verbatim inside $haystack's bytes.
function Test-BytesContain([byte[]]$haystack, [byte[]]$needle) {
    if ($needle.Length -eq 0 -or $needle.Length -gt $haystack.Length) { return $false }
    for ($i = 0; $i -le $haystack.Length - $needle.Length; $i++) {
        if ($haystack[$i] -ne $needle[0]) { continue }
        $found = $true
        for ($j = 1; $j -lt $needle.Length; $j++) {
            if ($haystack[$i + $j] -ne $needle[$j]) { $found = $false; break }
        }
        if ($found) { return $true }
    }
    return $false
}

# Run a program to the end with its output captured and a timeout:
# a windowed program is not waited for by PowerShell unless it is made
# to, and the official builder waits forever on a prompt when a tree
# is incomplete.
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

$work = Join-Path ([IO.Path]::GetTempPath()) "snipit-paf-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Force $work | Out-Null
try {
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
    $builderDir = Join-Path $pkgDir 'builder'
    Write-Host "--- take the builder out of its package: $sevenZip"
    $r = Invoke-Program $sevenZip @('x', '-y', "-o$builderDir", $pkg) 120
    if ($r.Code -ne 0) { throw "7-Zip could not open the package (exit $($r.Code)): $($r.Out) $($r.Err)" }
    $builder = Join-Path $builderDir 'PortableApps.comInstaller.exe'
    if (-not (Test-Path -LiteralPath $builder)) {
        throw "The package holds no PortableApps.comInstaller.exe at its root."
    }
    Write-Host "  builder: $((Get-Item -LiteralPath $builder).Length) bytes"

    # ---- 1b. branding into the wizard's own slot -----------------------
    # The wizard copies $EXEDIR\App\installer\*.* into the tree's
    # Other\Source and compiles PortableApps.comInstaller.bmp/.ico
    # into the .paf.exe — and deletes any bitmap of that name placed
    # in the tree first. So the custom banner and installer icon go
    # HERE, in the extracted builder package, never in the tree.
    $bannerSrc = Join-Path $PSScriptRoot 'paf-banner.bmp'
    $bannerInfo = Get-BmpInfo $bannerSrc
    if ($bannerInfo.Width -ne 328 -or $bannerInfo.Height -ne 628 -or
        $bannerInfo.BitsPerPixel -ne 24 -or $bannerInfo.Compression -ne 0) {
        throw "packaging/paf-banner.bmp must be 328x628, 24-bit, uncompressed (got $($bannerInfo.Width)x$($bannerInfo.Height), $($bannerInfo.BitsPerPixel)-bit, compression $($bannerInfo.Compression))."
    }
    $iconSrc = Join-Path $repoRoot 'assets\icon.ico'
    $wizardBmp = Join-Path $builderDir 'App\installer\PortableApps.comInstaller.bmp'
    $wizardIco = Join-Path $builderDir 'App\installer\PortableApps.comInstaller.ico'
    if (-not (Test-Path -LiteralPath $wizardBmp)) { throw "The builder package holds no App\installer\PortableApps.comInstaller.bmp — the pin moved; re-check the branding slot." }
    if (-not (Test-Path -LiteralPath $wizardIco)) { throw "The builder package holds no App\installer\PortableApps.comInstaller.ico — the pin moved; re-check the branding slot." }
    $bannerHash = Sha256 $bannerSrc
    $iconHash = Sha256 $iconSrc
    $iconFrame = Get-IcoPngFrame $iconSrc
    Copy-Item -LiteralPath $bannerSrc -Destination $wizardBmp -Force
    Copy-Item -LiteralPath $iconSrc -Destination $wizardIco -Force
    if ((Sha256 $wizardBmp) -ne $bannerHash) { throw "The custom banner did not land in the builder package." }
    if ((Sha256 $wizardIco) -ne $iconHash) { throw "The program icon did not land in the builder package." }
    Write-Host "  branding: custom banner + program icon in the builder's App\installer slot"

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
    if (-not (Test-Path (Join-Path $payloadInTree 'Snipit.exe'))) {
        throw "The tree holds no payload exe at App\Snipit\Snipit.exe."
    }
    # The upgrade rule, written out (the PortableApps.com defaults):
    # App and Other are replaced on upgrade, Data is preserved.
    $installerIni = Join-Path $tree 'App\AppInfo\installer.ini'
    if (Test-Path -LiteralPath $installerIni) {
        throw "paf-tree already wrote App\AppInfo\installer.ini; refusing to overwrite it blindly."
    }
    [System.IO.File]::WriteAllText($installerIni,
        "[MainDirectories]`r`nRemoveAppDirectory=true`r`nRemoveDataDirectory=false`r`nRemoveOtherDirectory=true`r`n")
    # No banner goes in the tree: the wizard deletes tree-side
    # bitmaps and compiles the builder package's own (step 1b).

    # ---- 4. the builder, and the read-back ------------------------------
    Write-Host '--- PortableApps.com Installer'
    $r = Invoke-Program $builder @($tree) 900
    if ($r.Code -ne 0) { throw "The PortableApps.com Installer failed (exit $($r.Code)): $($r.Out) $($r.Err)" }
    $onDisk = @(Get-ChildItem -LiteralPath $work -Filter 'SnipitPortable_*.paf.exe' -File -Force)
    if ($onDisk.Count -ne 1) {
        throw "The builder left $($onDisk.Count) portable installers beside the tree ($($onDisk.Name -join ', ')); one was expected."
    }
    $paf = $onDisk[0].FullName
    if ($onDisk[0].Name -cne $pafName) {
        # The one disagreement the builder is known to make: a name
        # padded to four parts. The release names the file with the
        # version as written, so rename — anything else is a failure.
        if ($onDisk[0].Name -ceq "SnipitPortable_$padded.paf.exe") {
            Write-Host "  NOTE: the builder made '$($onDisk[0].Name)'; the release name is '$pafName' — renaming."
            Move-Item -LiteralPath $paf -Destination (Join-Path $work $pafName)
            $paf = Join-Path $work $pafName
        } else {
            throw "The builder made '$($onDisk[0].Name)'; '$pafName' was expected."
        }
    }
    $bytes = [System.IO.File]::ReadAllBytes($paf)
    if ($bytes.Length -lt 2 -or $bytes[0] -ne 0x4D -or $bytes[1] -ne 0x5A) {
        throw "$pafName does not start with MZ: it is not a Windows program."
    }

    # ---- preflight: read the branding + cleanup back out of the ------
    # BUILT .paf.exe. The wizard compiles the banner and icon INTO the
    # installer (MUI_WELCOMEFINISHPAGE_BITMAP + Icon); it does not
    # ship Other\Source in the payload, so no tree-side file can ever
    # be read back. The banner is read back as the NSIS reserved file
    # 7-Zip surfaces as $PLUGINSDIR\modern-wizard.bmp and must be
    # hash-equal to packaging/paf-banner.bmp; the icon as the
    # installer's PE file icon (its 256px PNG frame). A failure here
    # is a release blocker, not a warning — v0.35.0 shipped the
    # wizard's default banner precisely because nothing checked.
    $verifyDir = Join-Path $work 'verify'
    $r = Invoke-Program $sevenZip @('x', '-y', "-o$verifyDir", $paf) 120
    if ($r.Code -ne 0) { throw "7-Zip could not open the built $pafName (exit $($r.Code)): $($r.Out) $($r.Err)" }
    $preflight = New-Object System.Collections.Generic.List[string]
    $builtBmp = Join-Path $verifyDir '$PLUGINSDIR\modern-wizard.bmp'
    if (-not (Test-Path -LiteralPath $builtBmp)) { $preflight.Add('built .paf.exe holds no $PLUGINSDIR\modern-wizard.bmp (the compiled-in installer banner is missing)') }
    elseif ((Sha256 $builtBmp) -ne $bannerHash) { $preflight.Add('built .paf.exe banner is not packaging/paf-banner.bmp') }
    else {
        $builtBmpInfo = Get-BmpInfo $builtBmp
        if ($builtBmpInfo.Width -ne 328 -or $builtBmpInfo.Height -ne 628) { $preflight.Add("built .paf.exe banner is $($builtBmpInfo.Width)x$($builtBmpInfo.Height), not 328x628") }
    }
    if (-not (Test-BytesContain $bytes $iconFrame)) { $preflight.Add('built .paf.exe does not carry the program icon frame (its file icon is not assets/icon.ico)') }
    $builtInstallerIni = Join-Path $verifyDir 'App\AppInfo\installer.ini'
    if (-not (Test-Path -LiteralPath $builtInstallerIni)) { $preflight.Add('built .paf.exe holds no App\AppInfo\installer.ini (the upgrade rule is missing)') }
    else {
        $builtIniText = [System.IO.File]::ReadAllText($builtInstallerIni)
        foreach ($need in @('RemoveAppDirectory=true', 'RemoveDataDirectory=false', 'RemoveOtherDirectory=true')) {
            if (-not $builtIniText.Contains($need)) { $preflight.Add("installer.ini in the built .paf.exe is missing '$need'") }
        }
    }
    $zips = @(Get-ChildItem -LiteralPath $work -Filter '*.zip' -File -Force -Recurse -ErrorAction SilentlyContinue)
    if ($zips.Count -gt 0) { $preflight.Add("a portable .zip was produced ($($zips[0].Name)); the portable is a .paf.exe only") }
    if ($preflight.Count -gt 0) { throw "PAF preflight failed: $($preflight -join '; ')." }
    Write-Host '  preflight: .paf.exe only, compiled banner + icon match, Data-preserving upgrade rule inside the built artifact'

    $outFile = Join-Path $OutputDir $pafName
    Copy-Item -LiteralPath $paf -Destination $outFile -Force
    Write-Host "Built $outFile"
    Write-Host "  size:   $((Get-Item -LiteralPath $outFile).Length) bytes"
    Write-Host "  sha256: $(Sha256 $outFile)"
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
