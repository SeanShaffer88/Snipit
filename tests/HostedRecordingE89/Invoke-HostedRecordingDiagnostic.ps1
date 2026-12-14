Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'

function Require([bool]$Pass,[string]$Reason) { if (!$Pass) { throw $Reason } }
function Digest([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }

# Refuse before using any desktop API if this is not the exact hosted push workflow.
Require (
    $env:GITHUB_ACTIONS -ceq 'true' -and $env:RUNNER_ENVIRONMENT -ceq 'github-hosted' -and
    $env:RUNNER_OS -ceq 'Windows' -and $env:GITHUB_EVENT_NAME -ceq 'push' -and
    $env:GITHUB_REPOSITORY -ceq 'SeanShaffer88/Snipit' -and
    $env:GITHUB_REF -ceq 'refs/heads/diagnostic/hosted-recording-e89bc06' -and
    $env:SNIPIT_HOSTED_RECORDING_CONSENT -ceq 'EPHEMERAL_SYNTHETIC_MONITOR_ONLY' -and
    [Environment]::UserInteractive -and [Diagnostics.Process]::GetCurrentProcess().SessionId -gt 0
) 'Refused: only the allowlisted GitHub-hosted interactive Windows push can open capture fixtures.'

$os=Get-CimInstance -ClassName Win32_OperatingSystem
Require ($os.Caption -match 'Windows Server 2025' -and $env:PROCESSOR_ARCHITECTURE -eq 'AMD64') 'Unexpected hosted Windows image.'
Write-Host ('Hosted OS: Windows Server 2025 build {0}, x64. Not Windows 11 native proof.' -f $os.BuildNumber)

$fixture=@{
  Moving=@('Show-SnipitMovingCard.ps1','115e1cfafc140c6e46b2b3bd378254a0b2d543606229d664def26bc5283601b0')
  Full=@('Show-SnipitFullCard.ps1','7ecb1123b670cd8c22bee4b17b831936d53ff118ce15a9c050add08ff39a2235')
}
foreach($item in $fixture.Values){
    Require ((Digest (Join-Path $PSScriptRoot $item[0])) -ceq $item[1]) 'Approved synthetic card digest mismatch.'
}
Require (!@(Get-Process -Name Snipit, SnipitPortable -ErrorAction SilentlyContinue).Count) 'Retaining clean fixture state: another Snipit process is active.'

Add-Type -AssemblyName System.Windows.Forms
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class MonitorFixture {
    private delegate bool EnumWindow(IntPtr h, IntPtr arg);
    [DllImport("user32")] private static extern bool EnumWindows(EnumWindow cb, IntPtr arg);
    [DllImport("user32")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32", CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    public static IntPtr FindCard(uint process)
    {
        IntPtr result=IntPtr.Zero;
        EnumWindows((h, unused) => {
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            if (pid != process || !IsWindowVisible(h)) return true;
            var title=new StringBuilder(100);
            GetWindowText(h,title,title.Capacity);
            if (title.ToString() != "Synthetic moving capture QA") return true;
            result=h;
            return false;
        }, IntPtr.Zero);
        return result;
    }
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
    [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] public static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32")] public static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32")] public static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32")] public static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
}
"@
$monitors=@([Windows.Forms.Screen]::AllScreens)
Require ($monitors.Count -eq 1 -and $monitors[0].Primary) 'Need exactly one hosted primary display.'
$initial=$monitors[0].Bounds
Require ($initial.X -eq 0 -and $initial.Y -eq 0 -and $initial.Width -ge 880 -and $initial.Height -ge 590 -and
    $initial.Width -le 2560 -and $initial.Height -le 1440) 'Hosted display cannot hold the fixed fixture.'
Write-Host "Hosted display: one $($initial.Width)x$($initial.Height) monitor."

$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$payload=Join-Path $root 'src/Snipit.App/bin/Release/net10.0-windows10.0.19041.0/win-x64'
$exe=Join-Path $payload 'Snipit.exe'
$dll=Join-Path $payload 'Snipit.dll'
Require ((Test-Path -LiteralPath $exe -PathType Leaf) -and (Test-Path -LiteralPath $dll -PathType Leaf)) 'No exact hosted build.'
$exeSha=Digest $exe
$dllSha=Digest $dll
Write-Host "Hosted rebuilt exact source e89bc063a0f4f4372da8c0b60b4b41171b30e693; EXE $exeSha; DLL $dllSha."
$data=Join-Path $payload 'Data'
Require (!(Test-Path -LiteralPath $data)) 'Hosted payload must begin without settings.'
[IO.Directory]::CreateDirectory($data) | Out-Null
$scratch=[IO.Directory]::CreateTempSubdirectory('snipit-hosted-capture-')
$decoder=Join-Path $PSScriptRoot 'MediaProbe/bin/Release/net10.0-windows10.0.19041.0/MediaProbe.exe'
Require (Test-Path -LiteralPath $decoder -PathType Leaf) 'The in-box Windows media verification tool is absent.'

function Invoke-OwnedProcess([string]$File,[string[]]$Arguments,[int]$Milliseconds,[scriptblock]$During=$null) {
    $info=[Diagnostics.ProcessStartInfo]::new($File)
    $info.WorkingDirectory=$scratch.FullName
    $info.UseShellExecute=$false
    $info.CreateNoWindow=$true
    $info.RedirectStandardOutput=$true
    $info.RedirectStandardError=$true
    foreach($key in @($info.Environment.Keys)){
        if ($key -match '(?i)TOKEN|SECRET|PASSWORD|CREDENTIAL|AUTHORIZATION') { [void]$info.Environment.Remove($key) }
    }
    foreach($argument in $Arguments){[void]$info.ArgumentList.Add($argument)}
    $proc=[Diagnostics.Process]::Start($info)
    try{
        $stdout=$proc.StandardOutput.ReadToEndAsync()
        $stderr=$proc.StandardError.ReadToEndAsync()
        $wait=[Diagnostics.Stopwatch]::StartNew()
        while(!$proc.WaitForExit(150) -and $wait.ElapsedMilliseconds -lt $Milliseconds) {
            if($null -ne $During){ & $During }
        }
        $timedOut=!$proc.HasExited
        if($timedOut){$proc.Kill($true); [void]$proc.WaitForExit(3000)}
        $done=$proc.HasExited
        $code=if ($done) {$proc.ExitCode} else {$null}
        $detail=''
        if($done){
            try{$detail=$stdout.WaitAsync([TimeSpan]::FromSeconds(2)).GetAwaiter().GetResult()+"`n"+$stderr.WaitAsync([TimeSpan]::FromSeconds(2)).GetAwaiter().GetResult()}
            catch [TimeoutException] { }
        }
        [pscustomobject]@{Exit=$code;Timeout=$timedOut;Detail=$detail}
    }finally{
        if(!$proc.HasExited){$proc.Kill($true);[void]$proc.WaitForExit(3000)}
        $proc.Dispose()
    }
}

function Assert-Card([Diagnostics.Process]$Process,[bool]$Full,[IntPtr]$Handle) {
    $now=@([Windows.Forms.Screen]::AllScreens)
    Require (!$Process.HasExited -and $now.Count -eq 1 -and $now[0].Bounds -eq $initial) 'Fixture process or approved monitor changed.'
    Require ([MonitorFixture]::GetForegroundWindow() -eq $Handle -and [MonitorFixture]::GetDpiForWindow($Handle) -eq 96) 'Synthetic fixture is not the foreground X64 100% display card.'
    $rect=[MonitorFixture+Rect]::new()
    Require ([MonitorFixture]::GetWindowRect($Handle,[ref]$rect)) 'Cannot verify the dedicated fixture rectangle.'
    $left=if($Full){0}else{120}
    $top=if($Full){0}else{120}
    $right=if($Full){$initial.Width}else{760}
    $bottom=if($Full){$initial.Height}else{480}
    Require ($rect.Left -le $left -and $rect.Top -le $top -and $rect.Right -ge $right -and $rect.Bottom -ge $bottom) 'Synthetic card does not cover the entire recording area.'
    foreach($y in ($top+8),([int](($top+$bottom)/2)),($bottom-8)){
        foreach($x in ($left+8),([int](($left+$right)/2)),($right-8)){
            $point=[MonitorFixture+Point]::new();$point.X=$x;$point.Y=$y
            Require ([MonitorFixture]::WindowFromPoint($point) -eq $Handle) 'Another window is over the proposed capture area.'
        }
    }
}

function Run-Case([string]$Name,[bool]$Gif,[bool]$Full) {
    Require ((Digest $exe) -ceq $exeSha -and (Digest $dll) -ceq $dllSha) 'Candidate altered between cases.'
    $spec=if($Full){$fixture.Full}else{$fixture.Moving}
    $cardPath=Join-Path $PSScriptRoot $spec[0]
    Require ((Digest $cardPath) -ceq $spec[1]) 'Fixture altered.'
    $ps=Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe'
    $cardInfo=[Diagnostics.ProcessStartInfo]::new($ps)
    $cardInfo.UseShellExecute=$false
    $cardInfo.CreateNoWindow=$true  # Suppress only the console. The approved WPF window must be visible.
    foreach($key in @($cardInfo.Environment.Keys)){
        if ($key -match '(?i)TOKEN|SECRET|PASSWORD|CREDENTIAL|AUTHORIZATION') { [void]$cardInfo.Environment.Remove($key) }
    }
    foreach($arg in @('-NoLogo','-NoProfile','-NonInteractive','-STA','-ExecutionPolicy','RemoteSigned','-File',$cardPath)){
        [void]$cardInfo.ArgumentList.Add($arg)
    }
    $card=[Diagnostics.Process]::Start($cardInfo)
    try {
        $limit=[DateTime]::UtcNow.AddSeconds(5)
        $hwnd=[IntPtr]::Zero
        do {
            Require (!$card.HasExited) 'The synthetic card closed before it appeared.'
            $card.Refresh()
            $hwnd=[MonitorFixture]::FindCard([uint32]$card.Id)
            if($hwnd -ne [IntPtr]::Zero){break}
            Start-Sleep -Milliseconds 100
        } while([DateTime]::UtcNow -lt $limit)
        Require ($hwnd -ne [IntPtr]::Zero) 'No interactive hosted fixture window. Do not relax display guards.'
        if($Full){
            [void][MonitorFixture]::ShowWindow($hwnd,9)
            Require ([MonitorFixture]::SetWindowPos($hwnd,[IntPtr]::new(-1),0,0,$initial.Width,$initial.Height,0)) 'Cannot cover the full test monitor.'
        }
        Start-Sleep -Milliseconds 400
        Assert-Card $card $Full $hwnd
        $ext=if($Gif){'gif'}else{'mp4'}
        $output=Join-Path $scratch.FullName "$Name.$ext"
        $argsList=@('--record','3','--monitor','1','--fps','10','--quality','Low','--no-audio','--out',$output)
        if(!$Full){$argsList+=@('--region','120,120,640,360')}
        if($Gif){$argsList+=@('--gif')}
        $logDir=Join-Path $data 'logs'
        function Read-ProbeLog {
            if(Test-Path -LiteralPath $logDir){ (Get-ChildItem -LiteralPath $logDir -File | ForEach-Object {Get-Content -LiteralPath $_.FullName}) -join "`n" }
            else { '' }
        }
        $prior=Read-ProbeLog
        $record=Invoke-OwnedProcess $exe $argsList 12000 { Assert-Card $card $Full $hwnd }
        Assert-Card $card $Full $hwnd
        $whole=Read-ProbeLog
        $logs=if($whole.StartsWith($prior,[StringComparison]::Ordinal)){$whole.Substring($prior.Length)}else{$whole}
        $pattern=if($Gif){'GIF recording: WGC callbacks=\d+, WGC frames=\d+, frames composed=\d+, frames written=\d+\.'}else{'MP4 recording: WGC callbacks=\d+, WGC frames=\d+, samples formed=\d+, accepted=\d+, delivered to encoder=\d+\.'}
        $counters=@([regex]::Matches($logs,$pattern) | ForEach-Object Value | Select-Object -Last 1)
        $errors=@([regex]::Matches(($record.Detail+"`n"+$logs),'(?i)0x[0-9a-f]{8}') | ForEach-Object Value | Sort-Object -Unique)
        $bytes=0; $hash=$null; $decodeExit=$null; $motion=$null; $codec=$false; $dimensions=$false; $silent=$false
        if(Test-Path -LiteralPath $output -PathType Leaf){
            $bytes=(Get-Item -LiteralPath $output).Length
            if($bytes -gt 0){$hash=Digest $output}
            if($record.Exit -eq 0 -and !$record.Timeout -and $bytes -gt 0){
                $width=if($Full){$initial.Width}else{640}
                $height=if($Full){$initial.Height}else{360}
                $decoded=Invoke-OwnedProcess $decoder @($output,[string]$width,[string]$height) 12000
                $decodeExit=$decoded.Exit
                $summary=$null
                try{$summary=$decoded.Detail.Trim()|ConvertFrom-Json -AsHashtable}catch{}
                if($summary){
                    $codec=$summary['Codec'] -eq $true
                    $dimensions=$summary['Dimensions'] -eq $true
                    $silent=$summary['Silent'] -eq $true
                    $motion=$summary['Red'] -eq $true -and $summary['Blue'] -eq $true
                    if($summary['hresult'] -match '^0x[0-9A-Fa-f]{8}$'){$errors+=@($summary['hresult'])}
                }
            }
        }
        $casePass=!$record.Timeout -and $record.Exit -eq 0 -and $bytes -gt 0 -and $decodeExit -eq 0 -and $motion -and $codec -and $dimensions -and $silent
        $result=[ordered]@{case=$Name;exit=$record.Exit;timeout=$record.Timeout;bytes=$bytes;sha256=$hash;decoded=$decodeExit;syntheticRedAndBlue=$motion;codec=$codec;size=$dimensions;silent=$silent;stages=$counters;hresults=$errors;pass=$casePass}
        Write-Host ($result | ConvertTo-Json -Depth 5 -Compress)
        if(Test-Path -LiteralPath $output -PathType Leaf){Remove-Item -LiteralPath $output -Force}
        return [bool]$casePass
    } finally {
        if(!$card.HasExited){
            [void]$card.CloseMainWindow()
            if(!$card.WaitForExit(1500)){$card.Kill($true);[void]$card.WaitForExit(1500)}
        }
        $card.Dispose()
    }
}

$mp4=Run-Case 'region-mp4' $false $false
$gif=Run-Case 'region-gif' $true $false
$full=Run-Case 'full-monitor-mp4' $false $true
if (!$mp4 -or !$gif -or !$full) { throw 'One or more hosted synthetic cases failed media qualification. See scalar results above.' }
Write-Host 'All three synthetic hosted cases decoded. Native Windows 11 remains a separate gate.'
