# Test-EditorA11y.ps1 — prove the editor window's automation surface
# end to end.
#
# The Settings window's automation surface is proven in CI
# (tests/Test-SettingsA11y.ps1); the editor window was not. The editor
# opens only from deliberate user actions (capture history, Open
# image), so the app carries a proof hook: --editor-test FILE starts
# the normal GUI session and opens FILE in the editor along the same
# path the history takes. This script drives the real app on the
# runner:
#   1. Copy the built app into a scratch folder with a "data" folder
#      beside the exe (a portable copy; no host state is touched
#      beyond the Print Screen switch).
#   2. Take one real capture into the scratch folder with
#      --fullscreen --monitor 1 --no-clipboard --out <file>.png.
#   3. Start the copy with --editor-test <file>. Find the
#      "Snipit viewer" window through UI Automation and read its
#      whole tree. It must carry the toolbar actions (Copy, Undo,
#      Redo, Pin, Reveal, Save), the zoom controls (Zoom out, Fit,
#      100% (actual size), Zoom in), every annotation tool (Arrow,
#      Line, Box, Oval, Text, Step 1, Fill, Blur, Mosaic), Delete, the
#      "Stroke width" box, the named color choices and the "Capture metadata" panel.
#   4. Every button and combo box in the tree must carry a name, and
#      every toolbar action and tool a help text.
#   5. The metadata panel's value must name the mode and the
#      capture's exact pixel size.
#   6. Close the editor, then close the app clean (exit 0, the switch
#      handed back).
# The scratch folder is deleted and the switch value removed when the
# script ends, so the machine is left as it was found.
#
# Usage: pwsh -File tests/Test-EditorA11y.ps1 [-Executable <path>]
# Exit 0 = the editor's automation surface held.

param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe')
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Executable).Path
$sourceDir = Split-Path $exe
$keyPath = 'HKCU:\Control Panel\Keyboard'
$valueName = 'PrintScreenKeyForSnippingEnabled'
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('snipit-editor-' + [Guid]::NewGuid().ToString('N'))
$portableDir = Join-Path $scratch 'app'
$dataDir = Join-Path $portableDir 'data'
$logDir = Join-Path $dataDir 'logs'
$portableExe = Join-Path $portableDir 'Snipit.exe'
$capturePath = Join-Path $scratch 'editor-proof.png'
$outputDir = Join-Path $scratch 'output'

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
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    private const uint WM_CLOSE = 0x0010;
    public static IntPtr FindVisible(int pid, string title)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, l) =>
        {
            uint owner;
            GetWindowThreadProcessId(h, out owner);
            if (owner != (uint)pid || !IsWindowVisible(h)) return true;
            var text = new System.Text.StringBuilder(256);
            GetWindowText(h, text, text.Capacity);
            if (!string.Equals(text.ToString(), title, StringComparison.Ordinal)) return true;
            found = h;
            return false;
        }, IntPtr.Zero);
        return found;
    }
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

function Find-AppWindow([int]$processId, [string]$name, [int]$timeoutSeconds) {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $pidCond = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $processId)
    $deadline = [DateTime]::UtcNow.AddSeconds($timeoutSeconds)
    do {
        $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $pidCond)
        foreach ($w in $windows) {
            if ($w.Current.Name -eq $name) { return $w }
        }
        if ($timeoutSeconds -gt 0) { Start-Sleep -Milliseconds 500 }
    } while ([DateTime]::UtcNow -lt $deadline)
    return $null
}

function Get-AllElements($window) {
    $all = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition)
    $elements = @()
    foreach ($el in $all) { $elements += $el }
    return $elements
}

function Find-Named($elements, [string]$name, [string]$controlType) {
    foreach ($el in $elements) {
        if ($el.Current.Name -eq $name -and $el.Current.ControlType.ProgrammaticName -eq $controlType) {
            return $el
        }
    }
    return $null
}

function Require-Control($elements, [string]$name, [string]$controlType, [switch]$WithHelp) {
    $el = Find-Named $elements $name $controlType
    if ($null -eq $el) {
        $seen = ($elements | Where-Object { -not [string]::IsNullOrWhiteSpace($_.Current.Name) } |
            ForEach-Object { "$($_.Current.Name) [$($_.Current.ControlType.ProgrammaticName -replace '^ControlType\.', '')]" } |
            Sort-Object -Unique) -join ' | '
        throw "The editor window has no $controlType named '$name'. Seen: $seen"
    }
    if ($WithHelp -and [string]::IsNullOrWhiteSpace($el.Current.HelpText)) {
        throw "The editor's '$name' $controlType carries no help text."
    }
    return $el
}

function Open-AnnotationColor($button, [int]$processId) {
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    do {
        $handle = [WindowCloser]::FindVisible($processId, 'Custom annotation colour')
        if ($handle -ne [IntPtr]::Zero) {
            return [System.Windows.Automation.AutomationElement]::FromHandle($handle)
        }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'The editor did not open the custom annotation colour dialog.'
}

function Wait-AnnotationColorClosed([int]$processId) {
    $deadline = [DateTime]::UtcNow.AddSeconds(5)
    while ([WindowCloser]::FindVisible($processId, 'Custom annotation colour') -ne [IntPtr]::Zero) {
        if ([DateTime]::UtcNow -ge $deadline) { throw 'The custom annotation colour dialog did not close.' }
        Start-Sleep -Milliseconds 100
    }
}

function Open-SmallerCopy($editor, [int]$processId) {
    $adjust = Require-Control (Get-AllElements $editor) 'Adjust' 'ControlType.Button' -WithHelp
    $adjust.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $process = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $processId)
    $command = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'SaveSmallerCopy')
    $until = [DateTime]::UtcNow.AddSeconds(10)
    $item = $null
    do {
        foreach ($top in $root.FindAll([System.Windows.Automation.TreeScope]::Children, $process)) {
            $item = $top.FindFirst([System.Windows.Automation.TreeScope]::Subtree, $command)
            if ($null -ne $item) { break }
        }
        if ($null -eq $item) { Start-Sleep -Milliseconds 100 }
    } while ($null -eq $item -and [DateTime]::UtcNow -lt $until)
    if ($null -eq $item) { throw 'Adjust does not expose the smaller-copy command.' }
    $item.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    # An owned WPF modal with ShowInTaskbar=false is not always a desktop UIA child.
    # Find the visible HWND for this exact process, then enter its UIA tree.
    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    do {
        $handle = [WindowCloser]::FindVisible($processId, 'Save smaller copy')
        if ($handle -ne [IntPtr]::Zero) {
            return [System.Windows.Automation.AutomationElement]::FromHandle($handle)
        }
        Start-Sleep -Milliseconds 120
    } while ([DateTime]::UtcNow -lt $deadline)
    Get-ChildItem -LiteralPath $logDir -Filter 'run-*.log' |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1 |
        ForEach-Object { Get-Content -LiteralPath $_.FullName -Tail 20 | Write-Host }
    throw 'The process did not show a smaller-copy window.'
}

$app = $null
try {
    New-Item -ItemType Directory -Path $portableDir -Force | Out-Null
    Copy-Item -Path (Join-Path $sourceDir '*') -Destination $portableDir -Recurse -Force
    New-Item -ItemType Directory -Path $dataDir -Force | Out-Null

    [IO.File]::WriteAllText((Join-Path $dataDir 'settings.json'), (@{
        SchemaVersion = 1; OutputFolder = $outputDir; ImageFormat = 'jpg'; CaptureNamePattern = 'Shared test'
    } | ConvertTo-Json -Compress))

    # A real capture is the image the editor opens.
    $info = [System.Diagnostics.ProcessStartInfo]::new($portableExe)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.WorkingDirectory = $portableDir
    foreach ($item in @('--fullscreen', '--monitor', '1', '--no-clipboard', '--out', $capturePath)) { $info.ArgumentList.Add($item) }
    $shot = [System.Diagnostics.Process]::Start($info)
    try {
        $null = $shot.StandardOutput.ReadToEndAsync()
        $null = $shot.StandardError.ReadToEndAsync()
        if (-not $shot.WaitForExit(60000)) { $shot.Kill(); throw 'The capture did not exit within 60 s.' }
        if ($shot.ExitCode -ne 0) { throw "The capture exited with code $($shot.ExitCode)." }
    } finally {
        $shot.Dispose()
    }
    Add-Type -AssemblyName PresentationCore
    $frame = [System.Windows.Media.Imaging.BitmapDecoder]::Create([Uri]::new($capturePath),
        [System.Windows.Media.Imaging.BitmapCreateOptions]::None,
        [System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad).Frames[0]
    $width = $frame.PixelWidth
    $height = $frame.PixelHeight

    Set-ItemProperty -Path $keyPath -Name $valueName -Value 1 -Type DWord
    $app = Start-Process -FilePath $portableExe -ArgumentList @('--editor-test', "`"$capturePath`"") -WorkingDirectory $portableDir -PassThru
    Wait-LaunchCount 1 'the GUI session start'
    if ((Get-Switch) -ne 0) { throw 'Takeover failed: the switch is not 0 while the copy runs.' }

    $window = Find-AppWindow $app.Id 'Snipit viewer' 30
    if ($null -eq $window) { throw 'No "Snipit viewer" window appeared in UI Automation after --editor-test.' }
    Start-Sleep -Milliseconds 800   # let Loaded fit the stage and theme the chrome
    $elements = Get-AllElements $window

    foreach ($name in @('Copy', 'Undo', 'Redo', 'Pin', 'Reveal', 'Save')) {
        $null = Require-Control $elements $name 'ControlType.Button' -WithHelp
    }
    foreach ($name in @('Zoom out', 'Fit', '100% (actual size)', 'Zoom in')) {
        $null = Require-Control $elements $name 'ControlType.Button' -WithHelp
    }
    foreach ($name in @('Arrow', 'Line', 'Box', 'Oval', 'Text', 'Step 1', 'Pen', 'Highlight', 'Callout', 'Crop', 'Adjust', 'Fill', 'Blur', 'Mosaic', 'Redact', 'Delete')) {
        $null = Require-Control $elements $name 'ControlType.Button' -WithHelp
    }
    $colors = @{}
    foreach ($name in @('Red', 'Orange', 'Yellow', 'Green', 'Blue', 'White', 'Black')) {
        $swatch = Require-Control $elements "$name annotation colour" 'ControlType.RadioButton' -WithHelp
        if (-not $swatch.Current.IsKeyboardFocusable) { throw "The '$name' color does not accept keyboard focus." }
        $colors[$name] = $swatch.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
        if ($colors[$name].Current.IsSelected -ne ($name -eq 'Red')) {
            throw "The '$name' color has the wrong initial selection state."
        }
    }
    $colors['Blue'].Select()
    if (-not $colors['Blue'].Current.IsSelected -or $colors['Red'].Current.IsSelected) {
        throw 'Choosing a color did not select it and clear the previous color.'
    }
    $customColor = Require-Control $elements 'Custom annotation colour' 'ControlType.Button' -WithHelp
    if (-not $customColor.Current.IsKeyboardFocusable) { throw 'Custom must accept keyboard focus.' }
    $settingsPath = Join-Path $dataDir 'settings.json'
    $beforeColor = (Get-FileHash -LiteralPath $settingsPath).Hash
    $modal = Open-AnnotationColor $customColor $app.Id
    $controls = Get-AllElements $modal
    $hexInput = Require-Control $controls 'Hex colour' 'ControlType.Edit' -WithHelp
    $hexValue = $hexInput.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    if (-not $hexInput.Current.IsKeyboardFocusable -or $hexValue.Current.Value -ne '#2D9CFF') {
        throw 'The custom input must accept focus and start with the current palette colour.'
    }
    $applyColor = Require-Control $controls 'Apply colour' 'ControlType.Button'
    $hexValue.SetValue('not hex')
    if ($applyColor.Current.IsEnabled) { throw 'Invalid RGB input must disable Apply.' }
    $hexValue.SetValue('#fa0')
    if (-not $applyColor.Current.IsEnabled) { throw 'A short RGB input must enable Apply.' }
    (Require-Control $controls 'Cancel' 'ControlType.Button').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Wait-AnnotationColorClosed $app.Id
    if (-not $colors['Blue'].Current.IsSelected -or $customColor.Current.ItemStatus -ne 'Current colour: #2D9CFF') {
        throw 'Cancel must leave the active colour unchanged.'
    }
    if ((Get-FileHash -LiteralPath $settingsPath).Hash -ne $beforeColor) {
        throw 'Cancel must not write settings.'
    }

    $modal = Open-AnnotationColor $customColor $app.Id
    $controls = Get-AllElements $modal
    $hexValue = (Require-Control $controls 'Hex colour' 'ControlType.Edit').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $hexValue.SetValue('#fa0')
    (Require-Control $controls 'Apply colour' 'ControlType.Button').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Wait-AnnotationColorClosed $app.Id
    if ($colors['Blue'].Current.IsSelected -or $customColor.Current.ItemStatus -ne 'Current colour: #FFAA00') {
        throw 'Apply must normalize the colour, expose it, and clear the previous preset marker.'
    }
    $colors['Blue'].Select()
    if (-not $colors['Blue'].Current.IsSelected -or $customColor.Current.ItemStatus -ne 'Current colour: #2D9CFF') {
        throw 'The preset palette must remain usable after choosing a custom colour.'
    }
    $modal = Open-AnnotationColor $customColor $app.Id
    $controls = Get-AllElements $modal
    $hexValue = (Require-Control $controls 'Hex colour' 'ControlType.Edit').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    if ($hexValue.Current.Value -ne '#FFAA00' -or (Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json).LastCustomAnnotationColor -ne '#FFAA00') {
        throw 'The chooser must prefill the last applied colour and keep it in local settings.'
    }
    (Require-Control $controls 'Cancel' 'ControlType.Button').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Wait-AnnotationColorClosed $app.Id
    if (-not $colors['Blue'].Current.IsSelected -or $customColor.Current.ItemStatus -ne 'Current colour: #2D9CFF') {
        throw 'Reopening and canceling the chooser must not replace the active preset.'
    }
    Write-Host 'Custom annotation colour: focus, validation, saved Apply, remembered prefill, and Cancel without a settings write verified.'

    $null = Require-Control $elements 'Stroke width' 'ControlType.ComboBox' -WithHelp
    $null = Require-Control $elements 'Save editable project' 'ControlType.Button' -WithHelp
    $meta = Require-Control $elements 'Capture metadata' 'ControlType.Edit'

    # No interactive control may be nameless: a screen reader would
    # announce it as just "button".
    $unnamed = @($elements | Where-Object {
        $_.Current.ControlType.ProgrammaticName -in @('ControlType.Button', 'ControlType.ComboBox', 'ControlType.CheckBox', 'ControlType.RadioButton', 'ControlType.Edit') -and
        [string]::IsNullOrWhiteSpace($_.Current.Name)
    })
    if ($unnamed.Count -gt 0) {
        $what = ($unnamed | ForEach-Object { "$($_.Current.ControlType.ProgrammaticName) '$($_.Current.AutomationId)'" }) -join ', '
        throw "The editor has $($unnamed.Count) interactive control(s) with no automation name: $what"
    }

    $value = $meta.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
    if ($value -notmatch 'Mode: Editor test') { throw "The metadata panel does not name the mode. Value: $value" }
    if ($value -notmatch "Size: $width × $height px") { throw "The metadata panel does not carry the capture's ${width}x${height} size. Value: $value" }

    $sourceHash = (Get-FileHash -LiteralPath $capturePath).Hash
    $dialog = Open-SmallerCopy $window $app.Id
    $dialogControls = Get-AllElements $dialog
    $input = Require-Control $dialogControls 'Width in pixels' 'ControlType.Edit'
    $save = Require-Control $dialogControls 'Save PNG copy' 'ControlType.Button'
    if (-not $input.Current.IsKeyboardFocusable) { throw 'The width field must accept keyboard focus.' }
    $widthValue = $input.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $widthValue.SetValue('0')
    if ($save.Current.IsEnabled) { throw 'An invalid width must disable saving.' }
    $cancel = Require-Control $dialogControls 'Cancel' 'ControlType.Button'
    $cancel.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $deadline = [DateTime]::UtcNow.AddSeconds(5)
    while ([WindowCloser]::FindVisible($app.Id, 'Save smaller copy') -ne [IntPtr]::Zero) {
        if ([DateTime]::UtcNow -ge $deadline) { throw 'Cancel did not close the dialog.' }
        Start-Sleep -Milliseconds 100
    }
    if (Test-Path -LiteralPath $outputDir) { throw 'Cancel must not write an output file.' }

    # A fixed name pattern forces a collision. Neither save may replace the other.
    $copyWidth = 100
    $copyHeight = [Math]::Max(1, [Math]::Floor(($copyWidth * $height + [Math]::Floor($width / 2)) / $width))
    $target = Join-Path $outputDir 'Shared test.png'
    $second = Join-Path $outputDir 'Shared test (2).png'
    $firstHash = $null
    foreach ($expect in @($target, $second)) {
        $dialog = Open-SmallerCopy $window $app.Id
        $dialogControls = Get-AllElements $dialog
        $input = Require-Control $dialogControls 'Width in pixels' 'ControlType.Edit'
        $input.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue("$copyWidth")
        $save = Require-Control $dialogControls 'Save PNG copy' 'ControlType.Button'
        $save.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        $until = [DateTime]::UtcNow.AddSeconds(20)
        while (!(Test-Path -LiteralPath $expect -PathType Leaf) -and [DateTime]::UtcNow -lt $until) { Start-Sleep -Milliseconds 100 }
        if (!(Test-Path -LiteralPath $expect -PathType Leaf)) { throw "The editor did not write '$expect'." }
        $decoded = [System.Windows.Media.Imaging.PngBitmapDecoder]::new([Uri]::new($expect),
            [System.Windows.Media.Imaging.BitmapCreateOptions]::None,
            [System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad).Frames[0]
        if ($decoded.PixelWidth -ne $copyWidth -or $decoded.PixelHeight -ne $copyHeight) {
            throw "The PNG dimensions were $($decoded.PixelWidth)x$($decoded.PixelHeight), not $($copyWidth)x$($copyHeight)."
        }
        if ($null -eq $firstHash) { $firstHash = (Get-FileHash -LiteralPath $target).Hash }
    }
    if ((Get-FileHash -LiteralPath $target).Hash -ne $firstHash -or (Get-FileHash -LiteralPath $capturePath).Hash -ne $sourceHash) {
        throw 'A smaller copy must not change the first output or the source.'
    }
    Write-Host "Smaller copy: cancel leaves no file; both PNGs decode at $($copyWidth)x$($copyHeight); original and first copy are unchanged."

    if (-not [WindowCloser]::CloseHandle($window.Current.NativeWindowHandle)) {
        throw 'The close request to the editor window failed.'
    }
    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    while ([DateTime]::UtcNow -lt $deadline -and $null -ne (Find-AppWindow $app.Id 'Snipit viewer' 0)) { Start-Sleep -Milliseconds 250 }
    if ($null -ne (Find-AppWindow $app.Id 'Snipit viewer' 0)) { throw 'The editor window did not close within 10 s of the close request.' }
    if ($app.HasExited) { throw 'Closing the editor ended the app; the tray session must outlive its windows.' }

    $sent = [WindowCloser]::CloseAll($app.Id)
    if ($sent -lt 1) { throw 'No top-level window of the copy took the close request.' }
    if (-not $app.WaitForExit(30000)) { throw 'The copy did not exit within 30 s of the close request.' }
    if ($app.ExitCode -ne 0) { throw "The graceful exit ended with code $($app.ExitCode), not 0." }
    $app = $null
    if ((Get-Switch) -ne 1) { throw 'The graceful exit did not hand the key back (the switch is not 1).' }

    $line = "Accessibility: editor controls have names; all seven palette colors take focus and expose their selection (${width}x${height} capture)"
    Write-Host $line
    Write-Output "::notice title=Editor accessibility::$line"
    if ($env:GITHUB_STEP_SUMMARY) { "### $line" >> $env:GITHUB_STEP_SUMMARY }
} finally {
    if ($null -ne $app) {
        Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue
        $app.WaitForExit()
    }
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
    Remove-ItemProperty -Path $keyPath -Name $valueName -ErrorAction SilentlyContinue
}
