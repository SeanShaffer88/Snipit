param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe'),
    [string]$PackagedRoot
)
$ErrorActionPreference = 'Stop'
if ($PackagedRoot) {
    $PackagedRoot = (Resolve-Path -LiteralPath $PackagedRoot).Path
    foreach ($member in @('SnipitPortable.exe','App\Snipit\Snipit.exe')) {
        if (!(Test-Path -LiteralPath (Join-Path $PackagedRoot $member) -PathType Leaf)) {
            throw "The package is missing $member."
        }
    }
    if (Get-Process -Name Snipit,SnipitPortable -ErrorAction SilentlyContinue) {
        throw 'Run the package proof in a lab with no other Snipit processes.'
    }
} else {
    $source = Split-Path (Resolve-Path -LiteralPath $Executable).Path -Parent
}
$scratch = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ('snipit-library-relocation-' + [guid]::NewGuid().ToString('N')))).FullName

function Invoke-Fixture([string]$exe, [string[]]$cli) {
    $start = [Diagnostics.ProcessStartInfo]::new($exe)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    # The fixed fixture arguments are switches or absolute file paths, with
    # no embedded quotes or final directory separators.
    $start.Arguments = ($cli | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $proc = [Diagnostics.Process]::Start($start)
    try {
        $out = $proc.StandardOutput.ReadToEndAsync()
        $err = $proc.StandardError.ReadToEndAsync()
        if (!$proc.WaitForExit(30000)) { $proc.Kill(); throw 'Snipit did not exit.' }
        if ($proc.ExitCode -ne 0 -or $err.Result) { throw "Snipit failed: $($err.Result)" }
        return $out.Result
    } finally { $proc.Dispose() }
}

try {
    $layouts = if ($PackagedRoot) { @('PortableApps') } else { @('PortableApps','Plain') }
    foreach ($layout in $layouts) {
        $old = Join-Path $scratch "$layout-original"
        $copy = Join-Path $scratch "$layout-relocated"
        $payload = if ($layout -eq 'PortableApps') { Join-Path $old 'App\Snipit' } else { $old }
        $data = Join-Path $old 'Data'
        $captureFolder = Join-Path $data 'Captures'
        $originalCapture = Join-Path $captureFolder 'Tagged image.png'
        $project = Join-Path $captureFolder 'Editable board.snipit'
        $externalFolder = Join-Path $scratch "$layout-external"
        $external = Join-Path $externalFolder 'External.png'
        if ($PackagedRoot) { Copy-Item -LiteralPath $PackagedRoot -Destination $old -Recurse }
        $null = New-Item -ItemType Directory -Path $payload,$captureFolder,$externalFolder -Force
        if (!$PackagedRoot) { Copy-Item -Path (Join-Path $source '*') -Destination $payload -Recurse }
        [IO.File]::WriteAllText($originalCapture, 'Listing-only synthetic capture')
        [IO.File]::WriteAllText($external, 'Synthetic external capture')
        $entryPoint = if ($PackagedRoot) { Join-Path $old 'SnipitPortable.exe' } else { Join-Path $payload 'Snipit.exe' }
        $null = Invoke-Fixture $entryPoint @('--new-whiteboard', $project, '--size', '64x64')
        if (!(Test-Path -LiteralPath $project -PathType Leaf)) { throw 'The first launch did not save the board.' }

        $rows = @(
            @{ Path=$originalCapture; PortablePath='Captures\Tagged image.png'; Kind=0; SavedAt='2026-12-16T00:00:00Z'; Tags=@('Capture tag') }
            @{ Path=$project; PortablePath='Captures\Editable board.snipit'; Kind=4; SavedAt='2026-12-16T00:00:01Z'; Tags=@('Project tag') }
            @{ Path=$external; Kind=0; SavedAt='2026-12-16T00:00:02Z'; Tags=@('External tag') }
        )
        [IO.File]::WriteAllText((Join-Path $data 'capture-library.json'), (ConvertTo-Json -InputObject $rows -Compress))
        [IO.File]::WriteAllText((Join-Path $data 'settings.json'), (@{ SchemaVersion=1; OutputFolder=$externalFolder } | ConvertTo-Json -Compress))
        Copy-Item -LiteralPath $old -Destination $copy -Recurse
        $relocatedPayload = if ($layout -eq 'PortableApps') { Join-Path $copy 'App\Snipit' } else { $copy }
        $relocatedData = Join-Path $copy 'Data'
        $fixedCapture = Join-Path $relocatedData 'Captures\Tagged image.png'
        $fixedProject = Join-Path $relocatedData 'Captures\Editable board.snipit'
        if ($PackagedRoot) {
            $boardAtNewLocation = Join-Path $relocatedData 'Launcher check.snipit'
            $null = Invoke-Fixture (Join-Path $copy 'SnipitPortable.exe') @('--new-whiteboard', $boardAtNewLocation, '--size', '64x64')
            if (!(Test-Path -LiteralPath $boardAtNewLocation -PathType Leaf) -or
                (Test-Path -LiteralPath (Join-Path $data 'Launcher check.snipit'))) {
                throw 'The relocated root launcher did not start the app at its new location.'
            }
            # The key is only a lab witness: it proves which Data folder the
            # launched payload resolved, not just that it accepted a file path.
            $movedKey = Join-Path $relocatedData 'trust.key'
            $oldKey = Join-Path $data 'trust.key'
            $oldKeyHash = if (Test-Path -LiteralPath $oldKey -PathType Leaf) {
                (Get-FileHash -LiteralPath $oldKey).Hash
            } else { $null }
            if (Test-Path -LiteralPath $movedKey -PathType Leaf) { Remove-Item -LiteralPath $movedKey }
            $null = Invoke-Fixture (Join-Path $copy 'SnipitPortable.exe') @('--trust-key-check')
            if (!(Test-Path -LiteralPath $movedKey -PathType Leaf) -or
                ($null -eq $oldKeyHash -and (Test-Path -LiteralPath $oldKey)) -or
                ($null -ne $oldKeyHash -and (Get-FileHash -LiteralPath $oldKey).Hash -ne $oldKeyHash)) {
                throw 'The relocated root launcher did not resolve its own Data folder.'
            }
            Write-Host 'The packaged root launcher opened the candidate at both paths and found the relocated Data folder.'
        }
        $index = Join-Path $relocatedData 'capture-library.json'
        $before = @(Get-FileHash -LiteralPath $index,$fixedCapture,$fixedProject,$external)
        $json = Invoke-Fixture (Join-Path $relocatedPayload 'Snipit.exe') @('--list-captures')
        $entries = @(($json | ConvertFrom-Json).captures)
        if ($entries.Count -ne 3 -or
            @($entries | Where-Object { $_.path -eq $fixedCapture -and $_.type -eq 'image' -and $_.tags -contains 'Capture tag' }).Count -ne 1 -or
            @($entries | Where-Object { $_.path -eq $fixedProject -and $_.type -eq 'project' -and $_.tags -contains 'Project tag' }).Count -ne 1 -or
            @($entries | Where-Object { $_.path -eq $external -and $_.tags -contains 'External tag' }).Count -ne 1) {
            throw "$layout listing did not resolve the relocated items and the unchanged external entry. Actual: $json"
        }
        $after = @(Get-FileHash -LiteralPath $index,$fixedCapture,$fixedProject,$external)
        if (Compare-Object $before $after -Property Path, Hash) { throw 'The read-only CLI changed a file.' }
        Write-Host "$layout Capture Library used the relocated data paths and retained the external path and tags."
    }
} finally {
    $resolved = (Resolve-Path -LiteralPath $scratch).Path
    if ($resolved -ne $scratch -or (Split-Path $resolved -Leaf) -notlike 'snipit-library-relocation-*') {
        throw 'Refusing to clean an unexpected folder.'
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
