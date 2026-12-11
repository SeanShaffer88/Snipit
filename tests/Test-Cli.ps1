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
$result = Invoke-Snipit @('--measure', '--fullscreen')
if ($result.ExitCode -ne 2 -or $result.Stdout -ne '' -or $result.Stderr -notmatch 'by itself') {
    throw 'The ruler must reject other commands without opening a capture.'
}
Write-Host 'Snipit command-line smoke checks passed without taking a screenshot.'
