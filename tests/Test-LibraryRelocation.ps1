param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe')
)
$ErrorActionPreference = 'Stop'
$source = Split-Path (Resolve-Path -LiteralPath $Executable).Path -Parent
$scratch = [IO.Directory]::CreateTempSubdirectory('snipit-library-relocation-').FullName

function Invoke-Fixture([string]$exe, [string[]]$cli) {
    $start = [Diagnostics.ProcessStartInfo]::new($exe)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($arg in $cli) { $start.ArgumentList.Add($arg) }
    $proc = [Diagnostics.Process]::Start($start)
    try {
        $out = $proc.StandardOutput.ReadToEndAsync()
        $err = $proc.StandardError.ReadToEndAsync()
        if (!$proc.WaitForExit(10000)) { $proc.Kill(); throw 'Snipit did not exit.' }
        if ($proc.ExitCode -ne 0 -or $err.Result) { throw "Snipit failed: $($err.Result)" }
        return $out.Result
    } finally { $proc.Dispose() }
}

try {
    foreach ($layout in @('PortableApps','Plain')) {
        $old = Join-Path $scratch "$layout-original"
        $copy = Join-Path $scratch "$layout-relocated"
        $payload = if ($layout -eq 'PortableApps') { Join-Path $old 'App\Snipit' } else { $old }
        $data = Join-Path $old 'Data'
        $captureFolder = Join-Path $data 'Captures'
        $originalCapture = Join-Path $captureFolder 'Tagged image.png'
        $project = Join-Path $captureFolder 'Editable board.snipit'
        $externalFolder = Join-Path $scratch "$layout-external"
        $external = Join-Path $externalFolder 'External.png'
        $null = New-Item -ItemType Directory -Path $payload,$captureFolder,$externalFolder -Force
        Copy-Item -Path (Join-Path $source '*') -Destination $payload -Recurse
        [IO.File]::WriteAllText($originalCapture, 'Listing-only synthetic capture')
        [IO.File]::WriteAllText($external, 'Synthetic external capture')
        $null = Invoke-Fixture (Join-Path $payload 'Snipit.exe') @('--new-whiteboard', $project, '--size', '64x64')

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
