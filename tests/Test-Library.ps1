param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe'),
    [switch]$VerifyWindow
)

$ErrorActionPreference = 'Stop'
$source = Split-Path (Resolve-Path -LiteralPath $Executable).Path -Parent
$scratch = [IO.Directory]::CreateTempSubdirectory('snipit-library-proof-').FullName
$app = Join-Path $scratch 'app'
$data = Join-Path $app 'data'
$output = Join-Path $scratch 'output'
$named = Join-Path $output '2026\11\Shot-2.png'
$legacy = Join-Path $output '20261112-090807-006.png'
$irrelevant = Join-Path $output 'not-a-capture.png'
$project = Join-Path $output 'Editable board.snipit'

function Invoke-Fixture([string[]]$arguments) {
    $info = [Diagnostics.ProcessStartInfo]::new((Join-Path $app 'Snipit.exe'))
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    foreach ($arg in $arguments) { $info.ArgumentList.Add($arg) }
    $p = [Diagnostics.Process]::Start($info)
    try {
        $o = $p.StandardOutput.ReadToEndAsync()
        $e = $p.StandardError.ReadToEndAsync()
        if (-not $p.WaitForExit(10000)) { $p.Kill($true); throw 'Capture Library CLI did not exit.' }
        return [pscustomobject]@{ Code = $p.ExitCode; Out = $o.Result; Err = $e.Result }
    }
    finally { $p.Dispose() }
}

function Find-Element($scope, [string]$name, [int]$seconds=12) {
    $end = [DateTime]::UtcNow.AddSeconds($seconds)
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $name)
    do {
        $found = $scope.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($null -ne $found) { return $found }
        Start-Sleep -Milliseconds 120
    } while ([DateTime]::UtcNow -lt $end)
    throw "The capture library does not show '$name'."
}

function Test-CaptureLibraryWindow {
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing.Common
    $bitmap = [System.Drawing.Bitmap]::new(750, 180)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $font = [System.Drawing.Font]::new('Segoe UI', 36)
    try {
        $graphics.Clear([System.Drawing.Color]::White)
        $graphics.DrawString('GALLERY ZEBRA', $font, [System.Drawing.Brushes]::Black, [single]18, [single]47)
        $bitmap.Save($named, [System.Drawing.Imaging.ImageFormat]::Png)
    } finally { $font.Dispose(); $graphics.Dispose(); $bitmap.Dispose() }

    $gui = Start-Process -FilePath (Join-Path $app 'Snipit.exe') -ArgumentList '--library-test' -PassThru
    try {
        $desktop = [System.Windows.Automation.AutomationElement]::RootElement
        $windowName = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::NameProperty, 'Capture Library')
        $processId = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $gui.Id)
        $criteria = [System.Windows.Automation.AndCondition]::new($windowName, $processId)
        $until = [DateTime]::UtcNow.AddSeconds(20)
        do {
            $window = $desktop.FindFirst([System.Windows.Automation.TreeScope]::Children, $criteria)
            if ($null -ne $window) { break }
            Start-Sleep -Milliseconds 250
        } while ([DateTime]::UtcNow -lt $until)
        if ($null -eq $window) { throw 'The real Capture Library window did not open.' }
        $search = Find-Element $window 'Search captures'
        $value = $search.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        $results = Find-Element $window 'Capture results'
        $null = Find-Element $results 'Shot-2.png'
        $null = Find-Element $results '20261112-090807-006.png'
        $editable = Find-Element $results 'Editable board.snipit'
        # WPF may expose the file name as a text child of the selectable row.
        $row = $editable
        $selection = $null
        for ($depth = 0; $null -ne $row -and $depth -lt 6; $depth++) {
            if ($row.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$selection)) { break }
            $row = [System.Windows.Automation.TreeWalker]::RawViewWalker.GetParent($row)
        }
        if ($null -eq $selection) { throw 'The editable project has no selectable Library row.' }
        $selection.Select()
        $open = Find-Element $window 'Open'
        $deadline = [DateTime]::UtcNow.AddSeconds(5)
        while (!$open.Current.IsEnabled -and [DateTime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 100 }
        if (!$open.Current.IsEnabled) { throw 'A listed editable project must enable Open.' }
        $value.SetValue('Example tag')
        $null = Find-Element $results 'Shot-2.png'
        $legacyCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::NameProperty, '20261112-090807-006.png')
        if ($null -ne $results.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $legacyCondition)) {
            throw 'The tag filter kept a capture without the matching tag.'
        }
        $value.SetValue('ZEBRA')
        $ocr = Find-Element $window 'Search image text'
        $ocr.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        $null = Find-Element $results 'Shot-2.png' 25
        if (-not $gui.CloseMainWindow() -or -not $gui.WaitForExit(10000) -or $gui.ExitCode -ne 0) {
            throw 'The Capture Library window did not close cleanly.'
        }
        Write-Host 'The real Capture Library found a synthetic image by its tag and by text inside it.'
    } finally {
        if (-not $gui.HasExited) { $gui.Kill(); $gui.WaitForExit() }
        $gui.Dispose()
    }
}

try {
    New-Item -ItemType Directory -Path $data, (Split-Path $named -Parent) -Force | Out-Null
    Copy-Item -Path (Join-Path $source '*') -Destination $app -Recurse -Force
    foreach ($file in @($named, $legacy, $irrelevant)) {
        [IO.File]::WriteAllText($file, 'Synthetic file; listing must not open or decode the image.')
    }
    $prefs = Join-Path $data 'settings.json'
    $catalog = Join-Path $data 'capture-library.json'
    [IO.File]::WriteAllText($prefs, (@{ SchemaVersion = 1; OutputFolder = $output } | ConvertTo-Json -Compress))
    $row = @{ Path = $named; Kind = 0; SavedAt = '2026-11-12T00:00:00Z'; Tags = @('Example tag') }
    $board = Invoke-Fixture @('--new-whiteboard', $project, '--size', '64x64')
    if ($board.Code -ne 0 -or $board.Err -or !(Test-Path -LiteralPath $project -PathType Leaf)) {
        throw "Could not create the editable project fixture: $($board.Err)"
    }
    $projectRow = @{ Path = $project; Kind = 4; SavedAt = '2026-11-12T00:00:01Z'; Tags = @('Guide') }
    [IO.File]::WriteAllText($catalog, (ConvertTo-Json -InputObject @($row, $projectRow) -Compress))
    $before = @(Get-FileHash -LiteralPath $prefs, $catalog, $named, $legacy, $irrelevant, $project)
    $list = Invoke-Fixture @('--list-captures')
    if ($list.Code -ne 0 -or $list.Err) { throw "Library CLI failed: $($list.Err)" }
    $rows = @(($list.Out | ConvertFrom-Json).captures)
    if ($rows.Count -ne 3 -or $rows.path -notcontains $named -or $rows.path -notcontains $legacy) {
        throw 'Library must keep custom dated captures, legacy captures, and tracked projects, but ignore unrelated files.'
    }
    $projectEntry = $rows | Where-Object path -eq $project
    if ($projectEntry.type -ne 'project' -or $projectEntry.tags -notcontains 'Guide') {
        throw 'An editable project must have its own type and keep its tags.'
    }
    $namedEntry = $rows | Where-Object path -eq $named
    if ($namedEntry.type -ne 'image' -or $namedEntry.tags -notcontains 'Example tag') { throw 'Capture type or tags did not survive.' }
    $after = @(Get-FileHash -LiteralPath $prefs, $catalog, $named, $legacy, $irrelevant, $project)
    if (Compare-Object $before $after -Property Path, Hash) { throw 'The read-only CLI changed a file.' }
    if ($VerifyWindow) { Test-CaptureLibraryWindow }
    $bad = Invoke-Fixture @('--list-captures', '--fullscreen')
    if ($bad.Code -ne 2 -or $bad.Err -notmatch 'by itself') { throw 'Library listing must not start another command.' }
    $validCatalog = [IO.File]::ReadAllBytes($catalog)
    $projectRow.Kind = 999
    [IO.File]::WriteAllText($catalog, (ConvertTo-Json -InputObject @($row, $projectRow) -Compress))
    $invalidHash = (Get-FileHash -LiteralPath $catalog).Hash
    $badCatalog = Invoke-Fixture @('--list-captures')
    if ($badCatalog.Code -ne 1 -or $badCatalog.Out -or $badCatalog.Err -notmatch 'Could not read the capture library' -or
        (Get-FileHash -LiteralPath $catalog).Hash -ne $invalidHash) {
        throw 'A catalog with an unknown entry type must report an error without changing it.'
    }
    [IO.File]::WriteAllBytes($catalog, $validCatalog)
    [IO.File]::WriteAllText($prefs, 'not valid JSON')
    $invalid = Invoke-Fixture @('--list-captures')
    if ($invalid.Code -ne 1 -or [IO.File]::ReadAllText($prefs) -ne 'not valid JSON') {
        throw 'A failed read must not move or rewrite settings.'
    }
    Write-Host 'Capture Library CLI found named, legacy, and project entries, preserved tags, and left valid and invalid inputs unchanged.'
}
finally {
    $resolved = (Resolve-Path -LiteralPath $scratch).Path
    if ($resolved -ne $scratch -or (Split-Path $resolved -Leaf) -notlike 'snipit-library-proof-*') {
        throw 'Refusing to clean an unexpected test folder.'
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
