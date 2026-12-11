# Packaging guard: the packager pin must be the latest CrimsonInstall release, and the
# manifest must say the things the shipped installer depends on.
#
# Why this exists: the pin sat on CrimsonInstall v0.7.1 through eleven releases (v0.13.0
# was current), so the 0.33.x setups shipped without close-running, the one-installer
# lock, atomic uninstall and high contrast. A comment cannot drift-check itself; this can.
#
# The manifest checks need no network, so they run on every CI pass. The latest-release
# check needs the GitHub API and only runs when it can reach it (CI supplies a token);
# otherwise it reports that it skipped instead of failing.
param(
    [string]$Manifest = (Join-Path $PSScriptRoot '..\packaging\installer.toml'),
    [string]$BuildScript = (Join-Path $PSScriptRoot '..\packaging\build-setup.ps1'),
    [string]$Repo = 'SeanShaffer88/CrimsonInstall',
    [switch]$SkipLatest
)

$ErrorActionPreference = 'Stop'
$problems = New-Object System.Collections.Generic.List[string]
$manifestPath = (Resolve-Path -LiteralPath $Manifest).Path
$scriptPath = (Resolve-Path -LiteralPath $BuildScript).Path
$manifestText = Get-Content -LiteralPath $manifestPath -Raw
$scriptText = Get-Content -LiteralPath $scriptPath -Raw

# --- The pin in build-setup.ps1 ---
$pinVersion = [regex]::Match($scriptText, '\$CrimsonVersion\s*=\s*"([^"]+)"').Groups[1].Value
$pinSha = [regex]::Match($scriptText, '\$CrimsonSha256\s*=\s*"([^"]+)"').Groups[1].Value
# The asset name is written with $CrimsonVersion interpolated inside the string, so expand
# it here before comparing: a regex reads the literal text, not the evaluated value.
$pinAsset = [regex]::Match($scriptText, '\$CrimsonAsset\s*=\s*"([^"]+)"').Groups[1].Value.Replace('$CrimsonVersion', $pinVersion)

if (-not $pinVersion) { $problems.Add('build-setup.ps1 has no $CrimsonVersion pin') }
if ($pinSha -notmatch '^[0-9a-f]{64}$') { $problems.Add("build-setup.ps1 `$CrimsonSha256 is not a sha256 hex digest ('$pinSha')") }
if ($pinAsset -ne "CrimsonInstall-v$pinVersion-x64-Setup.exe") {
    $problems.Add("packager asset name '$pinAsset' does not match the pinned version $pinVersion")
}

# --- The manifest fields the shipped installer relies on ---
if ($manifestText -notmatch '(?m)^\s*program_name\s*=\s*"Snipit"') { $problems.Add('installer.toml: program_name is not "Snipit"') }
if ($manifestText -notmatch '(?m)^\s*exe_name\s*=\s*"Snipit\.exe"') { $problems.Add('installer.toml: exe_name is not "Snipit.exe"') }
if ($manifestText -notmatch '(?m)^\s*close_running\s*=\s*true') { $problems.Add('installer.toml: close_running must be true (a tray app cannot be closed by hand mid-upgrade)') }
if ($manifestText -notmatch '(?m)^\s*compression\s*=\s*"(deflate|store)"') { $problems.Add('installer.toml: compression is missing') }
if ($manifestText -notmatch '(?m)^\s*license_file\s*=') { $problems.Add('installer.toml: no license_file (the installer would show no license)') }
if ($manifestText -notmatch '(?m)^\s*default_scope\s*=\s*"user"') { $problems.Add('installer.toml: default_scope should stay "user" (per-user, no UAC)') }
if ($manifestText -notmatch '(?ms)\[\[task\]\]\s+phase\s*=\s*"pre_uninstall"\s+run\s*=\s*"Snipit\.exe"\s+args\s*=\s*"--restore-printscreen"') { $problems.Add('installer.toml: the pre_uninstall task that runs Snipit.exe --restore-printscreen is missing (uninstall would strand the Print Screen switch after a hard kill)') }

# --- The PortableApps.com package (the portable zip is gone) ---
$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$pafScriptPath = Join-Path $repoRoot 'packaging\build-paf.ps1'
$pinsPath = Join-Path $repoRoot 'packaging\crimsoninstall.json'
$bannerPath = Join-Path $repoRoot 'packaging\paf-banner.bmp'
$releaseYml = Get-Content -LiteralPath (Join-Path $repoRoot '.github\workflows\release.yml') -Raw
$ciYml = Get-Content -LiteralPath (Join-Path $repoRoot '.github\workflows\ci.yml') -Raw

if ($manifestText -notmatch '(?ms)\[paf\].*?appid\s*=\s*"SnipitPortable"') { $problems.Add('installer.toml: the [paf] section with appid "SnipitPortable" is missing (paf-tree would build the wrong package identity)') }
if ($manifestText -notmatch '(?ms)\[paf\].*?base_app_name\s*=\s*"Snipit"') { $problems.Add('installer.toml: [paf] base_app_name is not "Snipit" (the payload would land in the wrong App folder)') }

if (-not (Test-Path -LiteralPath $pafScriptPath)) {
    $problems.Add('packaging/build-paf.ps1 is missing (the release has no way to build the portable package)')
} else {
    $pafScript = Get-Content -LiteralPath $pafScriptPath -Raw
    if ($pafScript -notmatch 'paf-tree') { $problems.Add('build-paf.ps1 does not call paf-tree') }
    if ($pafScript -notmatch 'SnipitPortable_') { $problems.Add('build-paf.ps1 does not name its output SnipitPortable_<version>.paf.exe') }
    if ($pafScript -notmatch 'RemoveDataDirectory=false') { $problems.Add('build-paf.ps1 does not write the upgrade rule that preserves Data (installer.ini [MainDirectories])') }
    # Since the shared-tooling adoption (DevTools portableapps/docs/24), the wizard run,
    # the builder-slot branding and the read-back of the built .paf.exe live in the ONE
    # shared DevTools build, fetched at a pinned commit — not in this file. These guards
    # fail if the wrapper stops fetching it, stops holding it to the pin, or stops
    # handing it the banner (a banner placed only in the tree is deleted by the wizard
    # before compiling; v0.35.0 shipped the default banner that way, and the shared
    # build's read-back check is what proves the custom banner shipped now).
    if ($pafScript -notmatch 'devtools_paf_tools') { $problems.Add('build-paf.ps1 does not read the devtools_paf_tools pin (the shared DevTools build would be fetched unpinned)') }
    if ($pafScript -notmatch 'raw\.githubusercontent\.com/SeanShaffer88/DevTools') { $problems.Add('build-paf.ps1 does not fetch the shared tools from the DevTools repo') }
    if ($pafScript -notmatch 'portableapps/tools/') { $problems.Add('build-paf.ps1 does not fetch from the DevTools portableapps/tools folder') }
    if ($pafScript -notmatch 'check-package\.py') { $problems.Add('build-paf.ps1 does not fetch the shared check-package.py (the shared build finds its preflight next to itself)') }
    if ($pafScript -notmatch 'tools-manifest\.json') { $problems.Add('build-paf.ps1 does not fetch the shared tools-manifest.json (the shared build checks the installer pin against it)') }
    if ($pafScript -notmatch '\$sharedBuild') { $problems.Add('build-paf.ps1 never calls the shared build it fetches') }
    if ($pafScript -notmatch '-Banner \$bannerSrc') { $problems.Add('build-paf.ps1 does not hand the shared build the custom banner (packaging/paf-banner.bmp)') }
    if ($pafScript -notmatch '-LauncherGeneratorDir\s+\$launcherDir') { $problems.Add('build-paf.ps1 does not generate the real root launcher') }
    $launcherConfig = Join-Path $repoRoot 'packaging\SnipitPortable.ini'
    if (-not (Test-Path -LiteralPath $launcherConfig) -or
        (Get-Content -LiteralPath $launcherConfig -Raw) -notmatch '(?m)^ProgramExecutable=Snipit\\Snipit\.exe\r?$') {
        $problems.Add('SnipitPortable.ini must start the nested executable with its runtime')
    }
    if ($ciYml -notmatch 'build-paf\.ps1[^\r\n]*-VerifyRootLaunch' -or
        $releaseYml -notmatch 'build-paf\.ps1[^\r\n]*-VerifyRootLaunch') {
        $problems.Add('The build and release workflows must test the root launcher from the compiled portable package')
    }
}

if (-not (Test-Path -LiteralPath $pinsPath)) {
    $problems.Add('packaging/crimsoninstall.json is missing (build-paf.ps1 holds its tool pins there)')
} else {
    try {
        $pins = Get-Content -LiteralPath $pinsPath -Raw | ConvertFrom-Json
        if ($pins.crimsoninstall.version -ne $pinVersion -or $pins.crimsoninstall.sha256 -ne $pinSha) {
            $problems.Add("crimsoninstall.json pins CrimsonInstall v$($pins.crimsoninstall.version) / $($pins.crimsoninstall.sha256) but build-setup.ps1 pins v$pinVersion / $pinSha — the two scripts must run the same packager")
        }
        if ($pins.portableapps_installer.sha256 -notmatch '^[0-9a-f]{64}$' -or [long]$pins.portableapps_installer.size -le 0) {
            $problems.Add('crimsoninstall.json: the portableapps_installer pin needs a sha256 and a size')
        }
        if ($pins.portableapps_launcher_generator.sha256 -notmatch '^[0-9a-f]{64}$' -or [long]$pins.portableapps_launcher_generator.size -le 0) {
            $problems.Add('crimsoninstall.json: the Launcher Generator package needs a sha256 and a size')
        }
        $toolsPin = $pins.devtools_paf_tools
        if (-not $toolsPin) {
            $problems.Add('crimsoninstall.json: the devtools_paf_tools pin is missing (build-paf.ps1 fetches the shared DevTools build at that pin)')
        } else {
            if ($toolsPin.commit -notmatch '^[0-9a-f]{40}$') { $problems.Add("crimsoninstall.json: devtools_paf_tools.commit is not a full commit hash ('$($toolsPin.commit)')") }
            foreach ($toolFile in @('build-paf.ps1', 'check-package.py', 'tools-manifest.json')) {
                $fp = $toolsPin.files.$toolFile
                if (-not $fp -or $fp.sha256 -notmatch '^[0-9a-f]{64}$' -or [long]$fp.size -le 0) {
                    $problems.Add("crimsoninstall.json: devtools_paf_tools has no size/sha256 pin for $toolFile")
                }
            }
        }
    } catch {
        $problems.Add("crimsoninstall.json does not parse: $($_.Exception.Message)")
    }
}

if (-not (Test-Path -LiteralPath $bannerPath)) {
    $problems.Add('packaging/paf-banner.bmp is missing (the portable installer would carry no custom banner)')
} else {
    $banner = [System.IO.File]::ReadAllBytes($bannerPath)
    $bw = [BitConverter]::ToInt32($banner, 18)
    $bh = [BitConverter]::ToInt32($banner, 22)
    if ($banner.Length -lt 26 -or $banner[0] -ne 0x42 -or $banner[1] -ne 0x4D -or $bw -ne 328 -or $bh -ne 628) {
        $problems.Add("paf-banner.bmp is not a 328x628 BMP (it is ${bw}x${bh}) — that is the size of the installer wizard's left-side bitmap")
    }
}

if ($releaseYml -match 'Portable\.zip' -or $releaseYml -match 'Compress-Archive') { $problems.Add('release.yml still builds a portable zip — the portable asset is the .paf.exe now') }
if ($releaseYml -notmatch 'build-paf\.ps1') { $problems.Add('release.yml does not run packaging/build-paf.ps1') }
if ($releaseYml -notmatch '\*\.paf\.exe') { $problems.Add('release.yml does not attach the .paf.exe to the release') }
if ($ciYml -notmatch 'build-paf\.ps1') { $problems.Add('ci.yml does not validate the portable packaging (the release workflow would be its first run)') }
if ($ciYml -notmatch 'Test-PeHardening\.ps1') { $problems.Add('ci.yml does not run the PE hardening check on the published exe') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-PeHardening.ps1'))) { $problems.Add('tests/Test-PeHardening.ps1 is missing') }
if ($ciYml -notmatch 'Test-TrustKey\.ps1') { $problems.Add('ci.yml does not run the DPAPI trust key proof') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-TrustKey.ps1'))) { $problems.Add('tests/Test-TrustKey.ps1 is missing') }
if ($ciYml -notmatch 'Test-TrustKeyPortable\.ps1') { $problems.Add('ci.yml does not run the portable DPAPI trust key proof') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-TrustKeyPortable.ps1'))) { $problems.Add('tests/Test-TrustKeyPortable.ps1 is missing') }
if ($ciYml -notmatch 'Test-CrashDump\.ps1') { $problems.Add('ci.yml does not run the crash dump proof') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-CrashDump.ps1'))) { $problems.Add('tests/Test-CrashDump.ps1 is missing') }
if ($ciYml -notmatch 'Test-CrashDumpGui\.ps1') { $problems.Add('ci.yml does not run the GUI-session crash dump proof') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-CrashDumpGui.ps1'))) { $problems.Add('tests/Test-CrashDumpGui.ps1 is missing') }
if ($ciYml -notmatch 'Test-PrintScreenRestore\.ps1') { $problems.Add('ci.yml does not run the Print Screen restore proof') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-PrintScreenRestore.ps1'))) { $problems.Add('tests/Test-PrintScreenRestore.ps1 is missing') }
if ($ciYml -notmatch 'Test-LogoffRestore\.ps1') { $problems.Add('ci.yml does not run the logoff restore proof') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-LogoffRestore.ps1'))) { $problems.Add('tests/Test-LogoffRestore.ps1 is missing') }
if ($ciYml -notmatch 'Test-UninstallRestore\.ps1') { $problems.Add('ci.yml does not run the uninstall restore proof') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-UninstallRestore.ps1'))) { $problems.Add('tests/Test-UninstallRestore.ps1 is missing') }
if ($ciYml -notmatch 'Test-UpgradeClose\.ps1') { $problems.Add('ci.yml does not run the upgrade close proof') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-UpgradeClose.ps1'))) { $problems.Add('tests/Test-UpgradeClose.ps1 is missing') }
if ($ciYml -notmatch 'Test-PortableUpgrade\.ps1') { $problems.Add('ci.yml does not run the portable upgrade proof') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-PortableUpgrade.ps1'))) { $problems.Add('tests/Test-PortableUpgrade.ps1 is missing') }
if ($ciYml -notmatch 'Test-SettingsA11y\.ps1') { $problems.Add('ci.yml does not run the Settings accessibility proof') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-SettingsA11y.ps1'))) { $problems.Add('tests/Test-SettingsA11y.ps1 is missing') }
if ($ciYml -notmatch 'Test-RuntimeLog\.ps1') { $problems.Add('ci.yml does not run the runtime log proof') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-RuntimeLog.ps1'))) { $problems.Add('tests/Test-RuntimeLog.ps1 is missing') }
if ($ciYml -notmatch 'Test-PrintScreenCleanPaths\.ps1') { $problems.Add('ci.yml does not run the Print Screen clean paths proof') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-PrintScreenCleanPaths.ps1'))) { $problems.Add('tests/Test-PrintScreenCleanPaths.ps1 is missing') }
if ($ciYml -notmatch 'Test-PrintScreenPortable\.ps1') { $problems.Add('ci.yml does not run the portable Print Screen proof') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-PrintScreenPortable.ps1'))) { $problems.Add('tests/Test-PrintScreenPortable.ps1 is missing') }
if ($ciYml -notmatch 'Test-SettingsQuarantine\.ps1') { $problems.Add('ci.yml does not run the settings quarantine proof') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-SettingsQuarantine.ps1'))) { $problems.Add('tests/Test-SettingsQuarantine.ps1 is missing') }
if ($ciYml -notmatch 'Test-EditorA11y\.ps1') { $problems.Add('ci.yml does not run the editor accessibility proof') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-EditorA11y.ps1'))) { $problems.Add('tests/Test-EditorA11y.ps1 is missing') }
if ($ciYml -notmatch 'Test-ExportFormats\.ps1') { $problems.Add('ci.yml does not run the export formats proof') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-ExportFormats.ps1'))) { $problems.Add('tests/Test-ExportFormats.ps1 is missing') }
if ($ciYml -notmatch 'Test-ClipboardFormats\.ps1') { $problems.Add('ci.yml does not run the clipboard formats proof') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-ClipboardFormats.ps1'))) { $problems.Add('tests/Test-ClipboardFormats.ps1 is missing') }
if ($ciYml -notmatch 'Test-LaunchBaseline\.ps1') { $problems.Add('ci.yml does not run the cold/warm launch baseline proof') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-LaunchBaseline.ps1'))) { $problems.Add('tests/Test-LaunchBaseline.ps1 is missing') }
if ($ciYml -notmatch 'Test-SingleInstance\.ps1') { $problems.Add('ci.yml does not run the single-instance proof') }
if (-not (Test-Path -LiteralPath (Join-Path $repoRoot 'tests\Test-SingleInstance.ps1'))) { $problems.Add('tests/Test-SingleInstance.ps1 is missing') }

# Numeric dotted-version comparison, no PowerShell 7 requirement.
function Compare-Version([string]$a, [string]$b) {
    $pa = $a.Split('.') | ForEach-Object { [int]$_ }
    $pb = $b.Split('.') | ForEach-Object { [int]$_ }
    for ($i = 0; $i -lt [Math]::Max($pa.Count, $pb.Count); $i++) {
        $x = if ($i -lt $pa.Count) { $pa[$i] } else { 0 }
        $y = if ($i -lt $pb.Count) { $pb[$i] } else { 0 }
        if ($x -ne $y) { return [Math]::Sign($x - $y) }
    }
    return 0
}

# --- Latest release (network, best effort by design) ---
if (-not $SkipLatest) {
    $headers = @{ 'User-Agent' = 'snipit-packaging-check'; 'Accept' = 'application/vnd.github+json' }
    if ($env:GH_TOKEN) { $headers['Authorization'] = "Bearer $env:GH_TOKEN" }
    try {
        $rel = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repo/releases/latest" -Headers $headers -TimeoutSec 30
        $latest = $rel.tag_name -replace '^v', ''
        if ($pinVersion -and (Compare-Version $pinVersion $latest) -lt 0) {
            $problems.Add("packager pin is CrimsonInstall v$pinVersion but v$latest is released; bump `$CrimsonVersion and `$CrimsonSha256 together")
        }
        $asset = $rel.assets | Where-Object { $_.name -eq "CrimsonInstall-v$latest-x64-Setup.exe" } | Select-Object -First 1
        if ($asset -and $asset.digest -and $pinVersion -eq $latest) {
            $digest = ($asset.digest -replace '^sha256:', '').ToLower()
            if ($digest -ne $pinSha) { $problems.Add("packager sha256 pin is $pinSha but v$latest's asset digest is $digest") }
            else {
                # A notice (not just a console line) so the run page shows the check really
                # compared against the live release, and which version that was.
                Write-Host "::notice title=CrimsonInstall pin::pinned v$pinVersion is the latest release; asset sha256 matches the pin."
                Write-Host "Latest CrimsonInstall release is v$latest and its asset digest matches the pin."
            }
        } else {
            Write-Host "::notice title=CrimsonInstall pin::pinned v$pinVersion (latest release: v$latest)."
            Write-Host "Pinned CrimsonInstall v$pinVersion (latest release: v$latest)."
        }
    } catch {
        Write-Host "::notice title=CrimsonInstall pin::Latest-release check skipped ($($_.Exception.Message))."
    }
}

if ($problems.Count) {
    $problems | ForEach-Object { Write-Host "::error title=Packaging check::$_" }
    throw "Packaging check failed: $($problems -join '; ')."
}
Write-Host "Packaging check passed: CrimsonInstall v$pinVersion, sha256 $pinSha, close_running on."
