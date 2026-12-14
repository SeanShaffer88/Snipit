# Execute a real predecessor and the exact candidate, only on a fresh hosted Windows runner.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Setup,
    [Parameter(Mandatory)][string]$PayloadExe
)

$ErrorActionPreference = 'Stop'
if (-not $IsWindows -or $env:GITHUB_ACTIONS -cne 'true' -or $env:RUNNER_ENVIRONMENT -cne 'github-hosted' -or
    -not $env:RUNNER_TEMP -or -not (Test-Path -LiteralPath $env:RUNNER_TEMP -PathType Container)) {
    throw 'Legacy upgrade qualification requires a disposable GitHub-hosted Windows runner.'
}
$setupPath = (Resolve-Path -LiteralPath $Setup).Path
$exeHash = (Get-FileHash -LiteralPath $PayloadExe -Algorithm SHA256).Hash
$setupHash = (Get-FileHash -LiteralPath $setupPath -Algorithm SHA256).Hash
Write-Host "Testing Setup SHA-256 $setupHash."

$legacyPrefix = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall'
# The actual v0.29.1 registration has two right braces, as set by its Inno AppId.
$innoKey = Join-Path $legacyPrefix '{3114132b-886c-4c1f-9e39-8d9cd4fa970d}}_is1'
$userKey = Join-Path $legacyPrefix 'Snipit'
$systemKey = 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Snipit'
$local = Join-Path $env:LOCALAPPDATA 'Programs\Snipit'
$system = Join-Path $env:ProgramFiles 'Snipit'
$data = Join-Path $env:APPDATA 'Snipit'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (Get-Process -Name Snipit -ErrorAction SilentlyContinue) { throw 'Snipit is already running.' }
foreach ($path in @($innoKey, $userKey, $systemKey, $local, $system, $data, (Join-Path $env:APPDATA 'SharpSnip'))) {
    if (Test-Path -LiteralPath $path) { throw "Release test requires a clean runner. Found $path." }
}
# A missing registry value is the expected clean state. On hosted Windows,
# Get-ItemPropertyValue can throw for an absent value, even with SilentlyContinue.
if (Test-Path -LiteralPath $runKey) {
    $startup = Get-Item -LiteralPath $runKey
    try {
        if ($startup.GetValueNames() -contains 'Snipit') {
            throw 'Release test requires a clean runner. Found a Snipit sign-in entry.'
        }
    } finally {
        $startup.Dispose()
    }
}
$lab = Join-Path $env:RUNNER_TEMP ('snipit-legacy-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $lab | Out-Null
$legacyExe = Join-Path $lab 'Snipit-0.29.1-Setup.exe'
Invoke-WebRequest -Uri 'https://github.com/SeanShaffer88/Snipit/releases/download/v0.29.1/Snipit-0.29.1-Setup.exe' -OutFile $legacyExe -TimeoutSec 120
if ((Get-Item -LiteralPath $legacyExe).Length -ne 115292382 -or
    (Get-FileHash -LiteralPath $legacyExe -Algorithm SHA256).Hash -ine '4542dbb284599ed1b76c2f899803cb0a9e2075cdbeca22b63bed80c07d9a7834') {
    throw 'The Snipit 0.29.1 fixture did not match the published package.'
}

function Invoke-TestProcess([string]$Exe, [string]$Arguments, [string]$Label) {
    $stdout = Join-Path $lab "$Label.out"
    $stderr = Join-Path $lab "$Label.err"
    $p = Start-Process -FilePath $Exe -ArgumentList $Arguments -PassThru -WindowStyle Hidden -RedirectStandardOutput $stdout -RedirectStandardError $stderr
    try {
        $null = $p.Handle
        if (-not $p.WaitForExit(120000)) {
            $p.Kill()
            throw "$Label did not finish in two minutes."
        }
        [pscustomobject]@{ Exit = $p.ExitCode; Output = (Get-Content -LiteralPath $stdout -Raw) }
    } finally {
        $p.Dispose()
    }
}

function Invoke-Setup([string]$Arguments, [string]$Label) {
    $r = Invoke-TestProcess $setupPath $Arguments $Label
    if ([string]::IsNullOrWhiteSpace($r.Output)) { throw "$Label returned no installer result (exit $($r.Exit))." }
    $j = $r.Output | ConvertFrom-Json
    if ($j.ok -isnot [bool] -or ($j.ok -ne ($r.Exit -eq 0))) {
        throw "$Label returned an inconsistent installer result."
    }
    Write-Host "$Label (exit $($r.Exit), OK: $($j.ok)): $($j.error)"
    return $j
}

$old = Invoke-TestProcess $legacyExe '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' 'legacy-install'
$entry = Get-ItemProperty -LiteralPath $innoKey
$installedExe = Join-Path $local 'Snipit.exe'
$marker = Join-Path $local 'install.json'
if ($old.Exit -ne 0 -or $entry.DisplayVersion -ne '0.29.1' -or $entry.InstallLocation.TrimEnd('\') -ine $local -or
    -not (Test-Path -LiteralPath $installedExe -PathType Leaf) -or (Test-Path -LiteralPath $marker)) {
    throw 'The fixture is not the expected Snipit 0.29.1 Inno install.'
}
$legacyHash = (Get-FileHash -LiteralPath $installedExe -Algorithm SHA256).Hash
New-Item -ItemType Directory -Path $data | Out-Null
$prefs = Join-Path $data 'settings.json'
$capture = Join-Path $lab 'test-capture.png'
# A tiny valid image and non-default settings. Do not load or touch user data.
[IO.File]::WriteAllBytes($capture, [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGP4z8AAAAMBAQDJ/pLvAAAAAElFTkSuQmCC'))
@{ SchemaVersion = 1; OutputFolder = $lab; ImageFormat = 'jpg'; FixedWidth = 927; ShowToasts = $false } |
    ConvertTo-Json | Set-Content -LiteralPath $prefs -Encoding utf8
$prefsHash = (Get-FileHash -LiteralPath $prefs).Hash
$captureHash = (Get-FileHash -LiteralPath $capture).Hash
function Assert-PreservedData {
    if ((Get-FileHash -LiteralPath $prefs).Hash -ne $prefsHash -or (Get-FileHash -LiteralPath $capture).Hash -ne $captureHash) {
        throw 'Setup changed or removed the fixture settings or capture.'
    }
}
function Assert-OneInstall {
    $new = Get-ItemProperty -LiteralPath $userKey
    if ((Test-Path -LiteralPath $innoKey) -or (Test-Path -LiteralPath $systemKey) -or (Test-Path -LiteralPath $system) -or
        $new.InstallLocation -ine $local -or -not (Test-Path -LiteralPath $marker -PathType Leaf) -or
        (Get-FileHash -LiteralPath $installedExe).Hash -ne $exeHash) {
        throw 'Setup did not leave exactly one registered copy of the staged app.'
    }
    Assert-PreservedData
}

# A system-scope dry run must refuse before it can offer a second copy.
# It never runs an elevated install. Stop on a missing guard before any real install.
$systemPlan = Invoke-Setup '--install --scope system --silent --dry-run --json' 'system-preview'
Assert-PreservedData
if ($systemPlan.ok -or $systemPlan.error -notmatch '\buninstall\b') {
    throw 'Setup did not block a parallel all-users install with clear uninstall-first guidance.'
}
$same = Invoke-Setup '--install --scope user --silent --json' 'same-scope'
Assert-PreservedData
if ($same.ok) {
    Assert-OneInstall
} else {
    if ($same.error -notmatch '\buninstall\b' -or -not (Test-Path -LiteralPath $innoKey) -or
        (Test-Path -LiteralPath $marker) -or (Get-FileHash -LiteralPath $installedExe).Hash -ne $legacyHash) {
        throw 'Direct upgrade failed without safe uninstall-first guidance or changed the old install.'
    }
    # Test the documented fallback. Only this owned test copy is removed.
    $legacyUninstaller = Get-Item -LiteralPath (Join-Path $local 'unins000.exe')
    if ($legacyUninstaller.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Refusing to launch a linked legacy uninstaller.'
    }
    $remove = Invoke-TestProcess $legacyUninstaller.FullName '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' 'legacy-remove'
    if ($remove.Exit -ne 0 -or (Test-Path -LiteralPath $innoKey) -or (Test-Path -LiteralPath $installedExe)) {
        throw 'The legacy uninstaller did not remove the old application.'
    }
    Assert-PreservedData
    $new = Invoke-Setup '--install --scope user --silent --json' 'clean-install'
    if (-not $new.ok) { throw 'New Setup failed after uninstalling the older copy.' }
    Assert-OneInstall
}
if ((Get-FileHash -LiteralPath $setupPath).Hash -ne $setupHash) { throw 'Setup bytes changed during qualification.' }
Write-Host 'Legacy Snipit migration passed. One install remains, with settings and test capture unchanged.'
