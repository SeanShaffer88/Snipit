# Isolated CI only: this proof takes one real screenshot from the user's actual command.
param([string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe'))
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Run this screenshot proof only on an isolated Windows GitHub runner.' }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -TypeDefinition @'
using System.Runtime.InteropServices;
public static class StillClipboard
{
    [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
}
'@

$source = Split-Path (Resolve-Path -LiteralPath $Executable).Path -Parent
$scratch = [IO.Directory]::CreateTempSubdirectory('snipit-still-proof-')
$work = Join-Path $scratch.FullName 'app'
$data = Join-Path $work 'data'
$captures = Join-Path $scratch.FullName 'captures'
$key = 'HKCU:\Control Panel\Keyboard'
$switchName = 'PrintScreenKeyForSnippingEnabled'
$beforeKey = (Get-ItemProperty -LiteralPath $key -Name $switchName -ErrorAction SilentlyContinue).$switchName

function Name-Is([string]$name) {
    [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, $name)
}
function Wait-Until([scriptblock]$probe, [string]$what) {
    $deadline = [DateTime]::UtcNow.AddSeconds(20)
    do {
        try { $value = & $probe }
        catch [System.Windows.Automation.ElementNotAvailableException] { $value = $null }
        if ($value) { return $value }
        Start-Sleep -Milliseconds 125
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Scheduled capture: did not see $what. Last status: $script:lastStatus"
}
function Window-Of($process) {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $id = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
    $name = Name-Is 'Snipit - Schedule still capture'
    $root.FindFirst([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.AndCondition]::new($name, $id))
}
function Find-Name($root, [string]$name) {
    $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (Name-Is $name))
}
function Start-Window {
    Start-Process -FilePath (Join-Path $work 'Snipit.exe') -ArgumentList '--schedule-still' -PassThru
}
function Stop-Window($process) {
    if ($null -eq $process) { return }
    try {
        if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }
    } finally { $process.Dispose() }
}
function Wait-Status($process, [string]$text) {
    $id = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'ScheduledCaptureStatus')
    Wait-Until {
        $window = Window-Of $process
        if ($window) {
            $field = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $id)
            if ($field) {
                $script:lastStatus = ($field.Current.Name -split '\r?\n')[0]
                if ($script:lastStatus -like $text) { $script:lastStatus }
            }
        }
    } $text
}
function Set-Delay($window, [string]$seconds) {
    (Find-Name $window 'Delay in seconds').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($seconds)
}
function Press-Button($window, [string]$name) {
    (Find-Name $window $name).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

$app = $null
try {
    New-Item -ItemType Directory -Path $work, $data, $captures -Force | Out-Null
    Copy-Item -Path (Join-Path $source '*') -Destination $work -Recurse -Force
    $prefs = Join-Path $data 'settings.json'
    @{ SchemaVersion = 1; OutputFolder = $captures; CaptureNamePattern = 'Scheduled-{n}'; ImageFormat = 'png' } |
        ConvertTo-Json | Set-Content -LiteralPath $prefs
    $prefsHash = (Get-FileHash -LiteralPath $prefs).Hash
    $clipboard = [StillClipboard]::GetClipboardSequenceNumber()
    $app = Start-Window
    $window = Wait-Until { Window-Of $app } 'the real schedule window'
    $null = Wait-Status $app 'No capture scheduled.'
    if ((Find-Name $window 'Cancel capture').Current.IsEnabled) { throw 'Opening the window must not arm a capture.' }

    Set-Delay $window '4'
    Press-Button $window 'Schedule capture'
    $null = Wait-Status $app 'Enter a delay from 5 to 3600 seconds.'
    Set-Delay $window '5'
    Press-Button $window 'Schedule capture'
    $null = Wait-Status $app 'Scheduled for * on monitor *'
    if ((Find-Name $window 'Schedule capture').Current.IsEnabled) { throw 'Arming must disable another schedule.' }
    Press-Button $window 'Cancel capture'
    $null = Wait-Status $app 'Capture cancelled.'
    Start-Sleep -Seconds 6
    if (@(Get-ChildItem -LiteralPath $captures -File).Count) { throw 'A cancelled still wrote a file.' }

    Press-Button $window 'Schedule capture'
    $saved = Wait-Status $app 'Saved to *Scheduled-1.png'
    $files = @(Get-ChildItem -LiteralPath $captures -File)
    if ($files.Count -ne 1 -or $files[0].Name -ne 'Scheduled-1.png' -or $files[0].Length -le 8) {
        throw "Expected one nonempty uniquely named image. Status: $saved"
    }
    $png = [IO.File]::ReadAllBytes($files[0].FullName)
    if ([Convert]::ToHexString($png, 0, 8) -ne '89504E470D0A1A0A') { throw 'The capture must use the chosen PNG format.' }
    if ((Get-FileHash -LiteralPath $prefs).Hash -ne $prefsHash) { throw 'A scheduled still changed the saved settings.' }
    if ([StillClipboard]::GetClipboardSequenceNumber() -ne $clipboard) { throw 'A scheduled still changed the clipboard.' }

    Press-Button (Window-Of $app) 'Schedule capture'
    $null = Wait-Status $app 'Scheduled for * on monitor *'
    if (!$app.CloseMainWindow() -or !$app.WaitForExit(6000) -or $app.ExitCode -ne 0) {
        throw 'The armed schedule did not exit when its window closed.'
    }
    Stop-Window $app
    $app = Start-Window
    $null = Wait-Status $app 'No capture scheduled.'
    Start-Sleep -Seconds 6
    if (@(Get-ChildItem -LiteralPath $captures -File).Count -ne 1) { throw 'A closed scheduled capture survived restart.' }
    if ((Get-ItemProperty -LiteralPath $key -Name $switchName -ErrorAction SilentlyContinue).$switchName -ne $beforeKey) {
        throw 'The standalone window changed Print Screen.'
    }
    Write-Host 'Real one-shot capture passed: idle launch, invalid delay, cancel, one PNG and close/restart without clipboard or settings writes.'
}
finally {
    Stop-Window $app
    $resolved = (Resolve-Path -LiteralPath $scratch.FullName).Path
    if ($resolved -ne $scratch.FullName -or (Split-Path $resolved -Leaf) -notlike 'snipit-still-proof-*') {
        throw 'Refusing to clean an unexpected test folder.'
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
