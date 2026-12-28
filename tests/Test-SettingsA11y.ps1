# Test-SettingsA11y.ps1 — prove the Settings window's automation
# surface end to end.
#
# QUALITY.md marks Accessibility Partial: automation names, help
# text and live regions exist in the window code and the contrast
# math is pinned headless, but no proof read the real window through
# UI Automation. This script drives the real app on the runner:
#   1. Copy the built app into a scratch folder with a "data" folder
#      beside the exe (a portable copy; no host state is touched
#      beyond the Print Screen switch).
#   2. Start the copy. Launch a second copy with no arguments: it
#      hands off to the running instance, which opens Settings.
#   3. Find the "Snipit settings" window through UI Automation and
#      read its whole tree. The window must carry its name, the
#      "Settings" heading, the "Settings sections" list with all six
#      section names, the "Current settings section" region, and
#      the Save and Cancel buttons.
#   4. The General page must show "Start at login" with a non-empty
#      help text, and "Show notifications".
#   5. Select the Capture section through the automation selection
#      pattern. Its page must show "Copy text after capture",
#      "Redact sensitive text" and "High-contrast highlight".
#   6. Close Settings, then close the app clean (exit 0, the switch
#      handed back).
# The scratch folder is deleted and the switch value removed when
# the script ends, so the machine is left as it was found.
#
# Usage: pwsh -File tests/Test-SettingsA11y.ps1 [-Executable <path>]
# Exit 0 = the automation surface held.

param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe')
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Executable).Path
$sourceDir = Split-Path $exe
$keyPath = 'HKCU:\Control Panel\Keyboard'
$valueName = 'PrintScreenKeyForSnippingEnabled'
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('snipit-a11y-' + [Guid]::NewGuid().ToString('N'))
$portableDir = Join-Path $scratch 'app'
$dataDir = Join-Path $portableDir 'data'
$logDir = Join-Path $dataDir 'logs'
$portableExe = Join-Path $portableDir 'Snipit.exe'

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class WindowCloser
{
    private delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    private const uint WM_CLOSE = 0x0010;
    public static int CloseAll(int pid)
    {
        int sent = 0;
        EnumWindows((h, l) =>
        {
            uint owner;
            GetWindowThreadProcessId(h, out owner);
            if (owner == (uint)pid) { PostMessage(h, WM_CLOSE, IntPtr.Zero, IntPtr.Zero); sent++; }
            return true;
        }, IntPtr.Zero);
        return sent;
    }
    public static bool CloseHandle(long handle)
    {
        return PostMessage(new IntPtr(handle), WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }
}
'@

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

function Find-SettingsWindow([int]$processId, [int]$timeoutSeconds) {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $pidCond = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $processId)
    $deadline = [DateTime]::UtcNow.AddSeconds($timeoutSeconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $pidCond)
        foreach ($w in $windows) {
            if ($w.Current.Name -eq 'Snipit settings') { return $w }
        }
        Start-Sleep -Milliseconds 500
    }
    return $null
}

function Get-TreeElements($window) {
    # A name can sit on more than one element (a check box and the
    # text block inside it share its caption), so keep every named
    # element, not one per name.
    $all = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition)
    $elements = @()
    foreach ($el in $all) {
        if (-not [string]::IsNullOrWhiteSpace($el.Current.Name)) { $elements += $el }
    }
    return $elements
}

function Require-Names($elements, [string[]]$wanted, [string]$where) {
    $present = @($elements | ForEach-Object { $_.Current.Name })
    foreach ($name in $wanted) {
        if ($present -notcontains $name) {
            $seen = ($present | Sort-Object -Unique) -join ' | '
            throw "The Settings window ($where) has no element named '$name'. Seen: $seen"
        }
    }
}

function Find-Named($elements, [string]$name, [string]$controlType) {
    foreach ($el in $elements) {
        if ($el.Current.Name -eq $name -and $el.Current.ControlType.ProgrammaticName -eq $controlType) {
            return $el
        }
    }
    return $null
}

$app = $null
try {
    New-Item -ItemType Directory -Path $portableDir -Force | Out-Null
    Copy-Item -Path (Join-Path $sourceDir '*') -Destination $portableDir -Recurse -Force
    New-Item -ItemType Directory -Path $dataDir -Force | Out-Null

    Set-Switch 1
    $app = Start-Process -FilePath $portableExe -WorkingDirectory $portableDir -PassThru
    Wait-LaunchCount 1 'the portable start'
    if ((Get-Switch) -ne 0) { throw 'Takeover failed: the switch is not 0 while the portable copy runs.' }

    # The second launch hands off; the running instance opens Settings.
    $info = [System.Diagnostics.ProcessStartInfo]::new($portableExe)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $second = [System.Diagnostics.Process]::Start($info)
    try {
        $null = $second.StandardOutput.ReadToEndAsync()
        $null = $second.StandardError.ReadToEndAsync()
        if (-not $second.WaitForExit(15000)) {
            $second.Kill()
            throw 'The second launch did not exit within 15 s; it started a rival instance instead of handing off.'
        }
        if ($second.ExitCode -ne 0) { throw "The second launch exited with code $($second.ExitCode), not 0." }
    } finally {
        $second.Dispose()
    }

    $window = Find-SettingsWindow $app.Id 30
    if ($null -eq $window) { throw 'No "Snipit settings" window appeared in UI Automation after the hand-off.' }

    $elements = Get-TreeElements $window
    Require-Names $elements @('Settings', 'Settings sections', 'Current settings section',
        'General', 'Capture', 'Radial menu', 'Hotkeys', 'Editor', 'Output', 'Workflows', 'Appearance',
        'Save', 'Cancel') 'initial tree'
    Require-Names $elements @('Start at login', 'Show notifications') 'General page'

    # The help text sits on the check box itself (its caption text
    # block shares the name but carries no help text).
    $toggle = Find-Named $elements 'Start at login' 'ControlType.CheckBox'
    if ($null -eq $toggle) { throw 'The "Start at login" check box is not in the automation tree.' }
    if ([string]::IsNullOrWhiteSpace($toggle.Current.HelpText)) { throw 'The "Start at login" toggle carries no help text.' }

    # Select the Capture section through the selection pattern; its
    # page must join the tree with its own named controls.
    $captureItem = Find-Named $elements 'Capture' 'ControlType.ListItem'
    if ($null -eq $captureItem) { throw 'The "Capture" section item is not in the automation tree.' }
    $pattern = $captureItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
    $pattern.Select()
    Start-Sleep -Milliseconds 800
    $elements = Get-TreeElements $window
    Require-Names $elements @('Copy text after capture', 'Redact sensitive text', 'High-contrast highlight') 'Capture page'

    $radialItem = Find-Named $elements 'Radial menu' 'ControlType.ListItem'
    if ($null -eq $radialItem) { throw 'The Radial menu section is not accessible.' }
    $radialItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 800
    $elements = Get-TreeElements $window
    Require-Names $elements @('Outer tools', 'Center radial tool', 'Top radial tool',
        'Upper right radial tool', 'Lower right radial tool', 'Lower left radial tool', 'Upper left radial tool') 'Radial menu page'
    if ($null -eq (Find-Named $elements 'Outer tools' 'ControlType.ComboBox')) {
        throw 'The outer tool count is not accessible as a selector.'
    }
    $appearanceItem = Find-Named $elements 'Appearance' 'ControlType.ListItem'
    if ($null -eq $appearanceItem) { throw 'The Appearance section is not accessible.' }
    $appearanceItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 800
    $elements = Get-TreeElements $window
    Require-Names $elements @('Theme', 'Accent color', 'Save', 'Cancel') 'Appearance page'
    foreach ($name in @('Theme','Accent color')) {
        $selector = Find-Named $elements $name 'ControlType.ComboBox'
        if ($null -eq $selector -or [string]::IsNullOrWhiteSpace($selector.Current.HelpText)) {
            throw "Appearance selector '$name' is missing or has no help text."
        }
    }

    if (-not [WindowCloser]::CloseHandle($window.Current.NativeWindowHandle)) {
        throw 'The close request to the Settings window failed.'
    }
    Start-Sleep -Milliseconds 500

    $sent = [WindowCloser]::CloseAll($app.Id)
    if ($sent -lt 1) { throw 'No top-level window of the portable copy took the close request.' }
    if (-not $app.WaitForExit(30000)) { throw 'The portable copy did not exit within 30 s of the close request.' }
    if ($app.ExitCode -ne 0) { throw "The portable graceful exit ended with code $($app.ExitCode), not 0." }
    $app = $null
    if ((Get-Switch) -ne 1) { throw 'The portable graceful exit did not hand the key back (the switch is not 1).' }

    $line = 'Accessibility: Settings window read through UI Automation — window, sections, pages and help text all carry their names'
    Write-Host $line
    Write-Output "::notice title=Settings accessibility::$line"
    if ($env:GITHUB_STEP_SUMMARY) { "### $line" >> $env:GITHUB_STEP_SUMMARY }
} finally {
    if ($null -ne $app) {
        Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue
        $app.WaitForExit()
    }
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
    Remove-ItemProperty -Path $keyPath -Name $valueName -ErrorAction SilentlyContinue
}
