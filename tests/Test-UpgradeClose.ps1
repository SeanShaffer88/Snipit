# Test-UpgradeClose.ps1 — prove an install over a running copy
# closes the copy clean.
#
# AUDIT.md marks "closing a running copy on upgrade" Unverified. The
# installer manifest (packaging/installer.toml) sets
# close_running = true, and the app holds a hidden top-level window
# (ShutdownSignal) that answers WM_CLOSE with a clean shutdown. This
# script drives the pair on the runner:
#   1. Publish the app and pack the real Setup with
#      packaging/build-setup.ps1 (the pinned CrimsonInstall packager).
#   2. Install silently. Start the installed copy; the Print Screen
#      switch must read 0 (takeover) and the process must run.
#   3. Run the same Setup again, silently, over the running copy.
#      The installer must close the copy first: the process must end
#      on its own with exit code 0 (a kill leaves a different code),
#      and its clean exit must hand the switch back (1).
#   4. The second install must report success, its session log must
#      hold the closing line, and the installed Snipit.exe must
#      still stand.
# The script uninstalls and removes the switch value when it ends,
# so the machine is left as it was found.
#
# Usage: pwsh -File tests/Test-UpgradeClose.ps1
# Exit 0 = the upgrade close path held.

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$keyPath = 'HKCU:\Control Panel\Keyboard'
$valueName = 'PrintScreenKeyForSnippingEnabled'
$logDir = Join-Path $env:APPDATA 'Snipit\logs'
$installDir = Join-Path $env:LOCALAPPDATA 'Programs\Snipit'
# build-setup.ps1 joins -PayloadDir and -OutDir onto the repo root, so
# the scratch tree lives inside the repo and goes to it in relative
# form. The CI workspace is disposable; the folder is removed at the end.
$scratchRel = '.upgrade-proof'
$scratch = Join-Path $repoRoot $scratchRel
$installedExe = Join-Path $installDir 'Snipit.exe'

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

function Invoke-Checked([string]$file, [string[]]$cliArgs, [string]$what) {
    $proc = Start-Process -FilePath $file -ArgumentList $cliArgs -Wait -PassThru -NoNewWindow
    if ($proc.ExitCode -ne 0) { throw "$what exited $($proc.ExitCode)." }
}

try {
    New-Item -ItemType Directory -Force $scratch | Out-Null
    $payload = Join-Path $scratch 'payload'
    $outDir = Join-Path $scratch 'installer'

    & dotnet publish (Join-Path $repoRoot 'src\Snipit.App') -c Release -r win-x64 --self-contained true -o $payload
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish exited $LASTEXITCODE." }

    & (Join-Path $repoRoot 'packaging\build-setup.ps1') -PayloadDir "$scratchRel\payload" -OutDir "$scratchRel\installer"
    $setup = Get-ChildItem -LiteralPath $outDir -Filter '*-Setup.exe' | Select-Object -First 1
    if ($null -eq $setup) { throw 'build-setup.ps1 produced no Setup.exe.' }

    Set-Switch 1
    $launches = Get-LaunchCount

    # An earlier proof's uninstall leaves the install folder behind
    # without its install.json (an empty subfolder is enough), and the
    # installer refuses a foreign folder. The runner is disposable
    # and this proof owns the target: clear any leftover first.
    if (Test-Path -LiteralPath $installDir) {
        Remove-Item -LiteralPath $installDir -Recurse -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path -LiteralPath $installDir) { throw 'A leftover install folder would not clear.' }

    Invoke-Checked $setup.FullName @('--install', '--silent') 'The silent install'
    if (-not (Test-Path -LiteralPath $installedExe)) { throw 'The install did not place Snipit.exe in the install folder.' }

    $app = Start-Process -FilePath $installedExe -WorkingDirectory $installDir -PassThru
    Wait-LaunchCount ($launches + 1) 'the installed app start'
    if ((Get-Switch) -ne 0) { throw 'Takeover failed: the switch is not 0 while the installed app runs.' }
    if ($app.HasExited) { throw 'The installed copy ended before the upgrade ran.' }

    # The upgrade: the same Setup, silently, over the running copy.
    # The forced session log shows the installer's own closing line.
    $upgradeLog = Join-Path $scratch 'upgrade-session.log'
    $upgradeOut = Join-Path $scratch 'upgrade-stdout.txt'
    $proc = Start-Process -FilePath $setup.FullName -ArgumentList @('--install', '--silent', '--json', '--log', $upgradeLog) -Wait -PassThru -NoNewWindow -RedirectStandardOutput $upgradeOut
    if ($proc.ExitCode -ne 0) {
        if (Test-Path -LiteralPath $upgradeOut) { Get-Content -LiteralPath $upgradeOut | Write-Host }
        if (Test-Path -LiteralPath $upgradeLog) { Get-Content -LiteralPath $upgradeLog | Write-Host }
        throw "The install over the running copy exited $($proc.ExitCode)."
    }

    if (-not $app.WaitForExit(30000)) {
        Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue
        throw 'The running copy did not end during the upgrade install.'
    }
    if ($app.ExitCode -ne 0) { throw "The running copy ended with code $($app.ExitCode); the installer closed it by force, not by its clean shutdown." }
    $app.Dispose()

    if ((Get-Switch) -ne 1) { throw "The closed copy did not hand the switch back (the switch is $(Get-Switch), not 1)." }
    if (-not (Test-Path -LiteralPath $installedExe)) { throw 'The upgrade install removed Snipit.exe from the install folder.' }

    $logText = Get-Content -LiteralPath $upgradeLog -Raw
    if ($logText -notmatch 'closing \d+ running process') {
        Write-Host $logText
        throw 'The upgrade session log holds no closing line; the installer never closed the copy.'
    }
    if ($logText -notmatch 'reinstalling|upgrading') {
        Write-Host $logText
        throw 'The upgrade session log holds no reinstall or upgrade line.'
    }

    $line = 'Upgrade: real Setup over a running copy — the installer closed the copy clean (exit 0, switch restored) and the reinstall succeeded'
    Write-Host $line
    Write-Output "::notice title=Upgrade close::$line"
    if ($env:GITHUB_STEP_SUMMARY) { "### $line" >> $env:GITHUB_STEP_SUMMARY }
} finally {
    $uninstaller = Join-Path $installDir 'Uninstall.exe'
    if (Test-Path -LiteralPath $uninstaller) {
        Start-Process -FilePath $uninstaller -ArgumentList @('--uninstall', '--silent') -Wait -PassThru -NoNewWindow -ErrorAction SilentlyContinue | Out-Null
    }
    Remove-ItemProperty -Path $keyPath -Name $valueName -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
}
