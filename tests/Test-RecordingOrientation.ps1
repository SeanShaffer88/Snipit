param(
    [string]$Executable,
    [string]$Ffmpeg,
    [string]$EvidenceDirectory,
    [switch]$ConfirmSyntheticDesktop,
    [string]$ShowCard
)
$ErrorActionPreference = 'Stop'
# Exercise only the explicitly isolated Windows guest; never capture the
# developer's normal desktop, connected audio endpoints or camera.
$system = Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\SystemInformation'
$network = @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() |
    Where-Object { $_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' })
if (!$ConfirmSyntheticDesktop -or $system.SystemProductName -cne 'VirtualBox' -or $network.Count) {
    throw 'Use an explicitly selected, offline VirtualBox Windows desktop.'
}
Add-Type -AssemblyName PresentationFramework, System.Windows.Forms
if ($ShowCard) {
    $win = New-Object Windows.Window
    $win.Title = 'Snipit orientation test card'
    $win.WindowStyle = 'None'; $win.ResizeMode = 'NoResize'; $win.Topmost = $true
    $win.WindowStartupLocation = 'Manual'; $win.Left = 120; $win.Top = 120; $win.Width = 640; $win.Height = 360
    $grid = New-Object Windows.Controls.Primitives.UniformGrid
    $grid.Rows = 2; $grid.Columns = 2
    foreach ($color in @('#204C92','#AE2830','#967200','#12653D')) {
        $panel = New-Object Windows.Controls.Border
        $panel.Background = [Windows.Media.BrushConverter]::new().ConvertFromInvariantString($color)
        [void]$grid.Children.Add($panel)
    }
    $win.Content = $grid
    $timer = [Windows.Threading.DispatcherTimer]::new()
    $timer.Interval = [TimeSpan]::FromSeconds(45)
    $timer.Add_Tick({$timer.Stop();$win.Close()})
    $win.Add_ContentRendered({
        [IO.File]::WriteAllText($ShowCard, 'rendered')
        $timer.Start()
    })
    [void]$win.ShowDialog()
    return
}
if ([string]::IsNullOrWhiteSpace($Executable) -or [string]::IsNullOrWhiteSpace($Ffmpeg) -or
    [string]::IsNullOrWhiteSpace($EvidenceDirectory)) { throw 'Specify the exact app, reviewed FFmpeg and new evidence folder.' }
$exe = (Resolve-Path -LiteralPath $Executable).Path
$ff = (Resolve-Path -LiteralPath $Ffmpeg).Path
$probe = (Resolve-Path -LiteralPath (Join-Path (Split-Path -Parent $ff) "ffprobe.exe")).Path
$dpi = [System.Windows.SystemParameters]::PrimaryScreenWidth
$screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
if ($screen.Width -ne [int]$dpi -or $screen.Width -lt 800 -or $screen.Height -lt 600) {
    throw 'This fixture needs a 100% scale desktop of at least 800x600.'
}
if (Test-Path -LiteralPath $EvidenceDirectory) { throw 'Choose a fresh evidence directory.' }
$dir = (New-Item -ItemType Directory -Path $EvidenceDirectory).FullName
$ready = Join-Path $dir 'card-ready.txt'
$card = Start-Process -FilePath 'powershell.exe' -WindowStyle Hidden -PassThru -ArgumentList (
    '-NoProfile -Sta -WindowStyle Hidden -ExecutionPolicy Bypass -File "' + $PSCommandPath +
    '" -ConfirmSyntheticDesktop -ShowCard "' + $ready + '"')
function RunChecked([string]$program,[string]$arguments,[int]$seconds=80) {
    $info = [Diagnostics.ProcessStartInfo]::new($program,$arguments)
    $info.UseShellExecute=$false; $info.CreateNoWindow=$true
    $info.RedirectStandardOutput=$true; $info.RedirectStandardError=$true
    $process = [Diagnostics.Process]::Start($info)
    try {
        $out=$process.StandardOutput.ReadToEndAsync(); $err=$process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit($seconds*1000)) { throw "Timed out: $program" }
        if ($process.ExitCode -ne 0) { throw "Exit $($process.ExitCode): $($err.Result) $($out.Result)" }
        return $out.Result
    } finally {$process.Dispose()}
}
try {
    $until=[DateTime]::UtcNow.AddSeconds(10)
    while (!(Test-Path -LiteralPath $ready) -and [DateTime]::UtcNow -lt $until -and !$card.HasExited) { Start-Sleep -Milliseconds 200 }
    if (!(Test-Path -LiteralPath $ready)) { throw 'The synthetic test card did not render.' }
    $expected = @(@(32,76,146), @(174,40,48), @(150,114,0), @(18,101,61))
    $points = @(@(16,16), @(624,16), @(16,344), @(624,344))
    foreach ($mode in @('region','monitor')) {
        if ($card.HasExited) { throw 'The card closed before both recording modes completed.' }
        $file=Join-Path $dir "$mode.mp4"
        $args='--record 3 --fps 15 --quality Low --no-audio --monitor 1'
        if ($mode -eq 'region') { $args += ' --region 120,120,640,360' }
        $null = RunChecked $exe ($args+' --out "'+$file+'"')
        $metadata = (RunChecked $probe ('-v error -show_entries format=duration -of json "'+$file+'"')) | ConvertFrom-Json
        $duration = [double]::Parse($metadata.format.duration,[Globalization.CultureInfo]::InvariantCulture)
        if ([Math]::Abs($duration - 3.0) -gt 0.35) { throw "$mode static recording did not keep the requested duration: $duration seconds." }
        Write-Output "PASS $mode static recording duration $duration seconds."
        if ($card.HasExited) { throw 'The synthetic card closed before recording finished.' }
        for ($i=0; $i -lt 4; $i++) {
            $x=$points[$i][0];$y=$points[$i][1]
            if($mode -eq 'monitor'){$x+=120;$y+=120}
            $raw=Join-Path $dir "$mode-$i.rgb"
            $null = RunChecked $ff ('-n -nostdin -v error -i "'+$file+'" -frames:v 1 -vf "crop=2:2:'+$x+':'+$y+',format=rgb24" -f rawvideo "'+$raw+'"')
            $bytes=[IO.File]::ReadAllBytes($raw)
            if ($bytes.Length -ne 12) { throw "$mode quadrant $i did not yield a frame." }
            $actual=@([int]$bytes[0],[int]$bytes[1],[int]$bytes[2])
            for ($c=0; $c -lt 3; $c++) {
                if ([Math]::Abs($actual[$c]-$expected[$i][$c]) -gt 38) {
                    throw "$mode quadrant $i is incorrectly oriented or colored: got $($actual -join ','), expected $($expected[$i] -join ',')."
                }
            }
            Write-Output "PASS $mode quadrant $i RGB $($actual -join ',')"
        }
        Write-Output "PASS $mode recording upright in independently decoded H.264. SHA256 $((Get-FileHash -LiteralPath $file).Hash)"
    }
} finally {
    # This is an explicitly created synthetic card, not the user's app.
    if (!$card.HasExited) { [void]$card.CloseMainWindow(); [void]$card.WaitForExit(3000) }
    $card.Dispose()
}
