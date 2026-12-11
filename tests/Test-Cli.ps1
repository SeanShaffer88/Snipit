param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\src\Snipit.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Snipit.exe')
)

$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Executable).Path

function Invoke-Snipit([string[]]$CliArgs) {
    $info = [System.Diagnostics.ProcessStartInfo]::new($exe)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    foreach ($item in $CliArgs) { $info.ArgumentList.Add($item) }
    $child = [System.Diagnostics.Process]::Start($info)
    try {
        $stdout = $child.StandardOutput.ReadToEndAsync()
        $stderr = $child.StandardError.ReadToEndAsync()
        if (!$child.WaitForExit(5000)) {
            $child.Kill()
            throw ('Snipit did not exit: ' + ($CliArgs -join ' '))
        }
        return @{
            ExitCode = $child.ExitCode
            Stdout = $stdout.GetAwaiter().GetResult()
            Stderr = $stderr.GetAwaiter().GetResult()
        }
    } finally {
        $child.Dispose()
    }
}

$result = Invoke-Snipit @('--list-monitors')
if ($result.ExitCode -ne 0 -or $result.Stderr -ne '') { throw 'Monitor discovery failed.' }
$list = ConvertFrom-Json -InputObject $result.Stdout -AsHashtable
if ($list.monitors -isnot [array]) { throw 'Expected a JSON monitors array.' }
for ($i = 0; $i -lt $list.monitors.Count; $i++) {
    $monitor = $list.monitors[$i]
    if ($monitor.index -ne ($i + 1) -or $monitor.width -le 0 -or $monitor.height -le 0 -or $monitor.dpi -le 0) {
        throw 'Expected numbered monitors with positive dimensions and DPI.'
    }
}
$result = Invoke-Snipit @('--list-monitors', '--version')
if ($result.ExitCode -ne 2 -or $result.Stdout -ne '' -or $result.Stderr -notmatch 'by itself') {
    throw 'Monitor discovery must reject other commands without running them.'
}
$result = Invoke-Snipit @('--fullscreen', '--monitor', '--no-clipboard')
if ($result.ExitCode -ne 2 -or $result.Stdout -ne '' -or $result.Stderr -notmatch 'positive monitor number') {
    throw 'An omitted monitor number must not trigger a capture.'
}
$result = Invoke-Snipit @('--fullscreen', '--monitor', '2147483647', '--no-clipboard')
if ($result.ExitCode -ne 2 -or $result.Stdout -ne '' -or $result.Stderr -notmatch 'nothing was captured') {
    throw 'A missing monitor must not trigger a capture on a different screen.'
}
$result = Invoke-Snipit @('--not-a-command')
if ($result.ExitCode -ne 2 -or $result.Stdout -ne '' -or $result.Stderr -notmatch 'Unknown command') {
    throw 'An unknown command must not start the tray app.'
}
$result = Invoke-Snipit @('--editor-test')
if ($result.ExitCode -ne 2 -or $result.Stdout -ne '' -or $result.Stderr -notmatch 'editor-test FILE') {
    throw 'The editor proof hook must refuse to start without a file.'
}
$result = Invoke-Snipit @('--schedule-still', '--fullscreen')
if ($result.ExitCode -ne 2 -or $result.Stdout -ne '' -or $result.Stderr -notmatch 'by itself') {
    throw 'The still schedule must reject other commands without opening a capture.'
}
$result = Invoke-Snipit @('--measure', '--fullscreen')
if ($result.ExitCode -ne 2 -or $result.Stdout -ne '' -or $result.Stderr -notmatch 'by itself') {
    throw 'The ruler must reject other commands without opening a capture.'
}
$scratch = [IO.Directory]::CreateTempSubdirectory('snipit-whiteboard-proof-')
try {
    $file = Join-Path $scratch.FullName 'note board.snipit'
    $proof = Invoke-Snipit @('--new-whiteboard', $file, '--size', '320x200')
    if ($proof.ExitCode -ne 0 -or $proof.Stdout.Trim() -ne $file -or $proof.Stderr) {
        throw "Whiteboard creation failed: $($proof.Stderr)"
    }
    Add-Type -AssemblyName PresentationCore, WindowsBase
    $zip = [IO.Compression.ZipFile]::OpenRead($file)
    try {
        $meaning = [IO.StreamReader]::new($zip.GetEntry('annotations.json').Open())
        try { $annotation = $meaning.ReadToEnd() | ConvertFrom-Json } finally { $meaning.Dispose() }
        if ($zip.Entries.Count -ne 2 -or $annotation.Shapes.Count -ne 0 -or $annotation.NextStep -ne 1) {
            throw 'A whiteboard must start blank and preserve the editable project format.'
        }
        $stream = [IO.MemoryStream]::new()
        $png = $zip.GetEntry('image.png').Open()
        try { $png.CopyTo($stream) } finally { $png.Dispose() }
        try {
            $stream.Position = 0
            $source = [System.Windows.Media.Imaging.PngBitmapDecoder]::new($stream,
                [System.Windows.Media.Imaging.BitmapCreateOptions]::None,
                [System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad).Frames[0]
            $bitmap = [System.Windows.Media.Imaging.FormatConvertedBitmap]::new(
                $source, [System.Windows.Media.PixelFormats]::Bgra32, $null, 0)
            $pixel = [byte[]]::new(4)
            $bitmap.CopyPixels([System.Windows.Int32Rect]::new(159, 99, 1, 1), $pixel, 4, 0)
            if ($bitmap.PixelWidth -ne 320 -or $bitmap.PixelHeight -ne 200 -or $pixel -contains 0) {
                throw 'The saved PNG must contain the requested white canvas.'
            }
        } finally { $stream.Dispose() }
    } finally { $zip.Dispose() }

    $before = (Get-FileHash -LiteralPath $file).Hash
    $exists = Invoke-Snipit @('--new-whiteboard', $file)
    if ($exists.ExitCode -eq 0 -or $exists.Stderr -notmatch 'already exists' -or
        (Get-FileHash -LiteralPath $file).Hash -ne $before) { throw 'A whiteboard command must not replace a saved project.' }
    $invalid = Invoke-Snipit @('--new-whiteboard', (Join-Path $scratch.FullName 'invalid.snipit'), '--size', '1x300000')
    if ($invalid.ExitCode -ne 2 -or $invalid.Stderr -notmatch '16 to 4096' -or $scratch.GetFiles().Count -ne 1) {
        throw 'Invalid whiteboard dimensions must create no files.'
    }
} finally {
    foreach ($item in $scratch.EnumerateFiles()) { $item.Delete() }
    $scratch.Delete()
}
Write-Host 'Snipit command-line smoke checks passed without taking a screenshot.'
