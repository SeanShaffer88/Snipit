# Test-UninstallRestore.ps1 — prove the uninstall Print Screen path
# end to end.
#
# QUALITY.md marks host state Partial: the uninstall path was
# Unverified. The installer manifest (packaging/installer.toml) gives
# the uninstaller a pre_uninstall task: run the installed Snipit.exe
# once with --restore-printscreen before anything is removed. This
# script drives the whole chain on the runner:
#   1. Publish the app and pack the real Setup with
#      packaging/build-setup.ps1 (the pinned CrimsonInstall packager).
#   2. Install silently. Start the installed copy; the Print Screen
#      switch must read 0 (takeover, prior recorded).
#   3. Kill the app hard; the switch must still read 0 — the stranded
#      state the pre_uninstall task exists for.
#   4. Run the installed Uninstall.exe silently. The pre_uninstall
#      task must hand the switch back: it must read 1 afterwards.
#   5. The installed Snipit.exe must be gone.
# The script removes the switch value when it ends, so the machine is
# left as it was found (the value absent). A failed run still tries to
# uninstall, so the runner is not left with a copy installed.
#
# Usage: pwsh -File tests/Test-UninstallRestore.ps1
# Exit 0 = the uninstall path held.

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$keyPath = 'HKCU:\Control Panel\Keyboard'
$valueName = 'PrintScreenKeyForSnippingEnabled'
$logDir = Join-Path $env:APPDATA 'Snipit\logs'
$installDir = Join-Path $env:LOCALAPPDATA 'Programs\Snipit'
# build-setup.ps1 joins -PayloadDir and -OutDir onto the repo root, so
# the scratch tree lives inside the repo and goes to it in relative
# form. The CI workspace is disposable; the folder is removed at the end.
$scratchRel = '.uninstall-proof'
$scratch = Join-Path $repoRoot $scratchRel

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

    Invoke-Checked $setup.FullName @('--install', '--silent') 'The silent install'

    $installedExe = Join-Path $installDir 'Snipit.exe'
    if (-not (Test-Path -LiteralPath $installedExe)) { throw 'The install did not place Snipit.exe in the install folder.' }
    $uninstaller = Join-Path $installDir 'Uninstall.exe'
    if (-not (Test-Path -LiteralPath $uninstaller)) { throw 'The install did not place Uninstall.exe in the install folder.' }

    try {
        $app = Start-Process -FilePath $installedExe -WorkingDirectory $installDir -PassThru
        try {
            Wait-LaunchCount ($launches + 1) 'the installed app start'
            if ((Get-Switch) -ne 0) { throw 'Takeover failed: the switch is not 0 while the installed app runs.' }
        } finally {
            Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue
            $app.WaitForExit()
        }
        if ((Get-Switch) -ne 0) { throw 'A hard kill should leave the switch at 0 (the state the uninstall task exists for).' }

        # The record the pre-uninstall task will read: it must already
        # stand in the settings file (the app saves it at takeover).
        $settingsFile = Join-Path $env:APPDATA 'Snipit\settings.json'
        $settings = Get-Content -LiteralPath $settingsFile -Raw | ConvertFrom-Json
        Write-Host "Settings record: prior=$($settings.PrintScreenSnippingPrior) recorded=$($settings.PrintScreenPriorRecorded)"
        if (-not $settings.PrintScreenPriorRecorded) { throw 'The settings file holds no Print Screen record for the uninstall task to read.' }
    } finally {
        # Force the uninstaller's session log into the scratch folder
        # and take its JSON result, so a failure shows the task lines
        # the uninstaller itself wrote.
        $script:uninstallLog = Join-Path $scratch 'uninstall-session.log'
        $script:uninstallOut = Join-Path $scratch 'uninstall-stdout.txt'
        Remove-Item -LiteralPath (Join-Path $env:TEMP 'Snipit-install.log') -Force -ErrorAction SilentlyContinue
        $proc = Start-Process -FilePath $uninstaller -ArgumentList @('--uninstall', '--silent', '--json', '--log', $script:uninstallLog) -Wait -PassThru -NoNewWindow -RedirectStandardOutput $script:uninstallOut
        if ($proc.ExitCode -ne 0) { throw "The silent uninstall exited $($proc.ExitCode)." }
    }

    # The uninstaller hands its work to a copy of itself (it cannot
    # delete the file it runs from), so the restore can land after the
    # call returns. Poll for the switch instead of reading it once.
    $deadline = [DateTime]::UtcNow.AddSeconds(90)
    while ([DateTime]::UtcNow -lt $deadline -and (Get-Switch) -ne 1) {
        Start-Sleep -Seconds 2
    }
    if ((Get-Switch) -ne 1) {
        Write-Host "Switch after uninstall: $(Get-Switch)"
        Write-Host "Installed exe still present: $(Test-Path -LiteralPath $installedExe)"
        if ($script:uninstallOut -and (Test-Path -LiteralPath $script:uninstallOut)) {
            Write-Host '--- uninstaller stdout ---'
            Get-Content -LiteralPath $script:uninstallOut | Write-Host
        }
        if ($script:uninstallLog -and (Test-Path -LiteralPath $script:uninstallLog)) {
            Write-Host '--- uninstaller session log ---'
            Get-Content -LiteralPath $script:uninstallLog | Write-Host
        }
        throw 'The uninstall did not hand the key back (the switch is not 1).'
    }
    if (Test-Path -LiteralPath $installedExe) { throw 'The uninstall left Snipit.exe in the install folder.' }

    $line = 'Uninstall: real Setup, takeover, hard kill, silent uninstall — Print Screen switch restored by the pre-uninstall task'
    Write-Host $line
    Write-Output "::notice title=Uninstall restore::$line"
    if ($env:GITHUB_STEP_SUMMARY) { "### $line" >> $env:GITHUB_STEP_SUMMARY }
} finally {
    Remove-ItemProperty -Path $keyPath -Name $valueName -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
}
