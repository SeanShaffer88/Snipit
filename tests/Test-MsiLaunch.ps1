# Verify MSI success launch only on a disposable offline VirtualBox Windows 11 x64 guest.
# Put this script, native-input.json and both pinned MSI packages on read-only optical media
# with volume label SNIPLCH. Run from an ordinary user's actual interactive desktop.
# Native phases: Full, DefaultFull, Quiet, Basic, OptOut, Upgrade, RunningUpgrade,
# BusyEditor, BusyRecording, BusyAttempt, BusyCheck, QuietRunning, FailureStart, FailureCheck.
# Each successful phase removes the candidate, but retains the fixture's settings/logs.
# The failure phase leaves Windows Installer UI visible until dismissed by the operator.
param(
    [Parameter(Mandatory)][ValidateSet('Full','DefaultFull','Quiet','Basic','OptOut','Upgrade','RunningUpgrade','BusyEditor','BusyRecording','BusyAttempt','BusyCheck','QuietRunning','FailureStart','FailureCheck')][string]$Phase,
    [Parameter(Mandatory)][switch]$ConfirmSyntheticDesktop
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
function Must([bool]$ok,[string]$why){if(!$ok){throw $why}}
function Hash([string]$path){(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()}
function Say([string]$message){
    Write-Host $message
    $port=[IO.Ports.SerialPort]::new('COM1',115200)
    $port.Open(); try{$port.WriteLine('SNIPIT MSI LAUNCH '+$message)}finally{$port.Dispose()}
}
$volume=[IO.DriveInfo]::new($PSScriptRoot.Substring(0,2))
$user=[Security.Principal.WindowsIdentity]::GetCurrent()
$principal=[Security.Principal.WindowsPrincipal]::new($user)
Must ($ConfirmSyntheticDesktop -and $volume.DriveType -eq 'CDRom' -and $volume.VolumeLabel -ceq 'SNIPLCH' -and
    (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\SystemInformation').SystemProductName -ceq 'VirtualBox' -and
    [int](Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion').CurrentBuildNumber -ge 22000 -and
    [Environment]::Is64BitProcess -and [Environment]::UserInteractive -and !$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) -and
    !@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback'}).Count) 'Wrong isolated native test guest.'
$j=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'native-input.json') -Raw|ConvertFrom-Json
foreach($name in @('candidateFile','priorFile')){Must ([IO.Path]::GetFileName($j.$name) -ceq $j.$name -and $j.$name.EndsWith('.msi')) 'Unexpected input filename'}
foreach($name in @('candidateSha','priorSha','candidateExeSha','candidateDllSha','priorExeSha')){Must ($j.$name -cmatch '^[a-f0-9]{64}$') 'Bad input hash'}
foreach($name in @('candidateCode','priorCode')){Must ($j.$name -cmatch '^\{[0-9A-Fa-f-]{36}\}$' -and [Guid]::Parse($j.$name) -ne [Guid]::Empty) 'Bad product code'}
Must ($j.candidateCode -ine $j.priorCode) 'MSI product codes must differ'
$candidate=Join-Path $PSScriptRoot $j.candidateFile
$prior=Join-Path $PSScriptRoot $j.priorFile
Must ((Hash $candidate) -ceq $j.candidateSha -and (Hash $prior) -ceq $j.priorSha) 'Exact input hash mismatch'
$state=Join-Path $env:LOCALAPPDATA ('Snipit-MsiLaunch-QA-'+$j.candidateCode.Trim('{}'))
# Use local exact bytes to avoid optical read stalls; preserve prior run evidence.
$cache=Join-Path $state 'verified-msi-bytes'
$null=New-Item -ItemType Directory -Path $cache -Force
foreach($path in @($candidate,$prior)){
    $copy=Join-Path $cache ([IO.Path]::GetFileName($path))
    if(!(Test-Path -LiteralPath $copy)){Copy-Item -LiteralPath $path -Destination $copy}
    Must ((Hash $path) -ceq (Hash $copy)) 'Guest-local MSI cache differs'
}
$candidate=Join-Path $cache $j.candidateFile; $prior=Join-Path $cache $j.priorFile
$folder=Join-Path $env:LOCALAPPDATA 'Snipit-Installed'; $exe=Join-Path $folder 'Snipit.exe'
$prefs=Join-Path $env:APPDATA 'Snipit\settings.json'; $logs=Join-Path $env:APPDATA 'Snipit\logs'
$legacy='HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Snipit'
$legacyFolder=Join-Path $env:LOCALAPPDATA 'Programs\Snipit'
$null=New-Item -ItemType Directory -Path $state -Force
$msi=New-Object -ComObject WindowsInstaller.Installer
function State($code){[int]$msi.ProductState($code)}
function InstalledApps { @((Get-Process -Name Snipit,SharpSnip -ErrorAction SilentlyContinue)|Where-Object {!$_.HasExited}) }
function NoApp { Must (@(InstalledApps).Count -eq 0) 'Expected no Snipit process' }
function CountLaunches {
    if(!(Test-Path -LiteralPath $logs)){return 0}
    return @(Get-ChildItem -LiteralPath $logs -Filter 'run-*.log'|Select-String -Pattern '\[launch\]').Count
}
function Clean {
    NoApp
    Must ((State $j.candidateCode) -eq -1 -and (State $j.priorCode) -eq -1 -and !(Test-Path -LiteralPath $folder) -and
        !(Test-Path -LiteralPath $legacy) -and !(Test-Path -LiteralPath $legacyFolder)) 'Expected clean program/registration state'
}
Add-Type @"
using System;
using System.Diagnostics;
using System.Security.Principal;
using System.Runtime.InteropServices;
public static class SnipitLaunchProbe {
    [DllImport("advapi32.dll", SetLastError=true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError=true)] static extern bool GetTokenInformation(IntPtr token,int kind,out int elevation,int size,out int bytes);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr state);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr wParam,IntPtr lParam);
    delegate bool EnumProc(IntPtr hwnd,IntPtr lp);
    public static bool OrdinaryUser(int pid, string sid, int session) {
        using (var p=Process.GetProcessById(pid)) {
            if(p.SessionId!=session) return false;
            IntPtr token;
            if(!OpenProcessToken(p.Handle,8,out token)) return false;
            try { int elevation,bytes; if(!GetTokenInformation(token,20,out elevation,4,out bytes)||elevation!=0||bytes!=4)return false;
                using(var identity=new WindowsIdentity(token)) return !identity.IsSystem && identity.User.Value==sid;
            } finally {CloseHandle(token);}
        }
    }
    public static int CloseWindows(int pid) {
        int n=0;
        EnumWindows(delegate(IntPtr hwnd,IntPtr lp){uint owner;GetWindowThreadProcessId(hwnd,out owner);if(owner==(uint)pid && PostMessage(hwnd,0x0010,IntPtr.Zero,IntPtr.Zero))n++;return true;},IntPtr.Zero);
        return n;
    }
}
"@
function RunMsi([string]$argsLine,[string]$tag,[bool]$wait=$true){
    $log=Join-Path $state "$tag.log"
    Must (!(Test-Path -LiteralPath $log)) "Do not overwrite prior native evidence: $tag"
    $start=[Diagnostics.ProcessStartInfo]::new((Join-Path $env:SystemRoot 'System32\msiexec.exe'),$argsLine+' /norestart /L*v "'+$log+'"')
    $start.UseShellExecute=$false
    $proc=[Diagnostics.Process]::Start($start)
    try { $null=$proc.Handle
        if(!$wait){return $proc.Id}
        Must ($proc.WaitForExit(180000)) ('MSI timed out: '+$tag)
        return $proc.ExitCode
    } finally {$proc.Dispose()}
}
function VerifyAction([string]$tag,[bool]$expected){
    $log=Get-Content -LiteralPath (Join-Path $state "$tag.log") -Raw
    $invoked=$log -match 'Action start .*?: LaunchSnipitAfterInstall\.' -or $log -match 'Doing action: LaunchSnipitAfterInstall'
    Must ($invoked -eq $expected) "MSI log action mismatch: $tag expected=$expected"
}
function VerifyInstalled {
    Must ((State $j.candidateCode) -eq 5 -and (State $j.priorCode) -eq -1 -and
        [string]$msi.ProductInfo($j.candidateCode,'AssignmentType') -ceq '0' -and
        (Hash $exe) -ceq $j.candidateExeSha -and (Hash (Join-Path $folder 'Snipit.dll')) -ceq $j.candidateDllSha) 'Wrong installed product/payload'
}
function VerifyLaunched([int]$before){
    $until=[DateTime]::UtcNow.AddSeconds(45)
    do{ $apps=@(InstalledApps); if($apps.Count -eq 1 -and (CountLaunches) -eq $before+1){break}; Start-Sleep -Milliseconds 300 }while([DateTime]::UtcNow -lt $until)
    Must ($apps.Count -eq 1 -and $apps[0].Path -ieq $exe -and (CountLaunches) -eq $before+1) 'Expected one automatically launched exact installed app'
    $session=[Diagnostics.Process]::GetCurrentProcess().SessionId
    Must ([SnipitLaunchProbe]::OrdinaryUser($apps[0].Id,$user.User.Value,$session)) 'Launch was not in this ordinary user session'
    return $apps[0]
}
function Duplicate([Diagnostics.Process]$app,[int]$before){
    $s=[Diagnostics.ProcessStartInfo]::new($exe,'--post-install'); $s.UseShellExecute=$false; $s.CreateNoWindow=$true
    $p=[Diagnostics.Process]::Start($s)
    try{ $null=$p.Handle; Must ($p.WaitForExit(15000) -and $p.ExitCode -eq 0) 'Duplicate did not exit cleanly' }finally{$p.Dispose()}
    Start-Sleep -Seconds 2
    Must (@(InstalledApps).Count -eq 1 -and !( $app.HasExited ) -and (CountLaunches) -eq $before+1) 'Duplicate started another host'
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    $property=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ProcessIdProperty,[int]$app.Id)
    $wins=[Windows.Automation.AutomationElement]::RootElement.FindAll([Windows.Automation.TreeScope]::Children,$property)
    Must (!@($wins|Where-Object {$_.Current.Name -match 'Settings' -and !$_.Current.IsOffscreen}).Count) 'Duplicate displayed Settings instead of no-op'
}
function CloseApp([Diagnostics.Process]$app){
    Must ($app.Path -ieq $exe -and [SnipitLaunchProbe]::OrdinaryUser($app.Id,$user.User.Value,[Diagnostics.Process]::GetCurrentProcess().SessionId)) 'Not the exact synthetic app'
    # Keep the exact process handle alive while the app exits; reacquiring by PID
    # after the object has exited can lose the real exit code on Windows.
    $null=$app.Handle
    Must ([SnipitLaunchProbe]::CloseWindows($app.Id) -gt 0) 'No app windows took a graceful close request'
    Must ($app.WaitForExit(30000)) 'App did not exit gracefully; no forced termination'
    Must ($app.ExitCode -eq 0) 'App exited with a nonzero or unavailable exit code'
    $app.Dispose(); NoApp
}
function NoLaunch([int]$before){Start-Sleep -Seconds 3; NoApp; Must ((CountLaunches) -eq $before) 'Unexpected launch recorded'}
function RemoveCandidate([string]$tag,[string]$ui='/qn'){
    NoApp; $before=CountLaunches
    Must ((RunMsi ('/x '+$j.candidateCode+' '+$ui) "$tag-remove") -eq 0) 'MSI removal failed'
    Must ((State $j.candidateCode) -eq -1 -and !(Test-Path -LiteralPath $folder)) 'Removal left installed product/path'; NoLaunch $before; VerifyAction "$tag-remove" $false
}

# The old app is started only after seeding legitimate persistent settings and a
# real editable project with old executable plus a synthetic library entry that
# the old executable must successfully read back. The GUI is not
# touched by automation after startup until the default MSI begins.
function InstallPriorForRunning([string]$tag){
    & Clean; $before=CountLaunches
    Must ((RunMsi ('/i "'+$prior+'" /qn') "$tag-prior") -eq 0) 'Prior install failed'
    Must ((State $j.priorCode) -eq 5 -and (Hash $exe) -ceq $j.priorExeSha) 'Wrong prior version'
    NoLaunch $before
}
function SeedRunningProfile([string]$tag){
    $data=Split-Path -Parent $prefs
    $library=Join-Path $data 'capture-library.json'
    $owned=Join-Path $state "$tag-data"
    Must (!(Test-Path -LiteralPath $owned)) 'Do not overwrite synthetic prior-state evidence'
    New-Item -ItemType Directory -Path $owned|Out-Null
    if(Test-Path -LiteralPath $prefs){Copy-Item -LiteralPath $prefs -Destination (Join-Path $owned 'pre-fixture-settings.json')}
    if(Test-Path -LiteralPath $library){Copy-Item -LiteralPath $library -Destination (Join-Path $owned 'pre-fixture-library.json')}
    New-Item -ItemType Directory -Path $data -Force|Out-Null
    @{SchemaVersion=1;OutputFolder=$owned;ImageFormat='jpg';FixedWidth=927;ShowToasts=$false;ShowTrayIcon=$true;CaptureNamePattern='Running upgrade QA';PrintScreenPriorRecorded=$false;PrintScreenSnippingPrior=-1}|ConvertTo-Json|Set-Content -LiteralPath $prefs -Encoding UTF8
    $board=Join-Path $owned 'Persistent board.snipit'
    $s=[Diagnostics.ProcessStartInfo]::new($exe,('--new-whiteboard "'+$board+'" --size 220x180'))
    $s.UseShellExecute=$false; $s.CreateNoWindow=$true
    $p=[Diagnostics.Process]::Start($s)
    try{$null=$p.Handle; Must ($p.WaitForExit(20000) -and $p.ExitCode -eq 0) 'Prior app did not create board'}finally{$p.Dispose()}
    Must (Test-Path -LiteralPath $board -PathType Leaf) 'Prior app did not create board'
    # The old CLI creates a project file but does not add it to the catalog.
    # Seed a synthetic persisted entry in the real catalog schema and prove
    # the exact prior CLI reads it before testing the upgrade.
    $seed=ConvertTo-Json -InputObject @(@{Path=$board;SavedAt=[DateTimeOffset]::UtcNow.ToString('o');Kind=4;Tags=@('qa-running-upgrade')}) -Depth 4
    [IO.File]::WriteAllText($library,$seed,[Text.UTF8Encoding]::new($false))
    $listStart=[Diagnostics.ProcessStartInfo]::new($exe,'--list-captures')
    $listStart.UseShellExecute=$false;$listStart.CreateNoWindow=$true;$listStart.RedirectStandardOutput=$true
    $list=[Diagnostics.Process]::Start($listStart)
    try{
        $null=$list.Handle;$json=$list.StandardOutput.ReadToEndAsync()
        Must ($list.WaitForExit(20000) -and $list.ExitCode -eq 0) 'Prior library CLI failed'
        $entries=($json.Result|ConvertFrom-Json).captures
        Must (@($entries|Where-Object {$_.path -ieq $board -and $_.type -ceq 'project' -and $_.tags -contains 'qa-running-upgrade'}).Count -eq 1) 'Prior CLI did not read seeded library entry'
    }finally{$list.Dispose()}
    [ordered]@{board=$board;boardHash=(Hash $board);library=$library;libraryHash=(Hash $library)} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $owned 'hashes.json') -Encoding UTF8
    return $owned
}
function VerifyPersisted([string]$owned){
    $record=Get-Content -LiteralPath (Join-Path $owned 'hashes.json') -Raw|ConvertFrom-Json
    $settings=Get-Content -LiteralPath $prefs -Raw|ConvertFrom-Json
    Must ($settings.CaptureNamePattern -ceq 'Running upgrade QA' -and $settings.ImageFormat -ceq 'jpg' -and
        $settings.FixedWidth -eq 927 -and $settings.OutputFolder -ieq $owned) 'Prior preferences did not survive'
    Must ((Hash $record.board) -ceq $record.boardHash -and (Hash $record.library) -ceq $record.libraryHash) 'Prior project or library bytes changed'
}
function StartPrior([int]$before,[string]$arguments=''){
    $s=[Diagnostics.ProcessStartInfo]::new($exe,$arguments);$s.UseShellExecute=$false
    $p=[Diagnostics.Process]::Start($s);$null=$p.Handle
    $limit=[DateTime]::UtcNow.AddSeconds(40)
    do {if(@(InstalledApps).Count -eq 1 -and (CountLaunches) -eq $before+1){break};Start-Sleep -Milliseconds 250}while([DateTime]::UtcNow -lt $limit)
    Must (!$p.HasExited -and (CountLaunches) -eq $before+1 -and @(InstalledApps).Count -eq 1 -and $p.Path -ieq $exe) 'Prior app did not start exactly once'
    Must ([SnipitLaunchProbe]::OrdinaryUser($p.Id,$user.User.Value,[Diagnostics.Process]::GetCurrentProcess().SessionId)) 'Prior is not ordinary interactive user'
    return $p
}

try {
  switch($Phase){

    'RunningUpgrade' {
        InstallPriorForRunning 'running'
        $owned=SeedRunningProfile 'running'; $before=CountLaunches
        $old=StartPrior $before
        # Do not pass /qf: use the normal MSI default UI path of a double-click.
        # Preserve the real old process handle and prove its graceful exit code.
        Must ((RunMsi ('/i "'+$candidate+'"') 'running-upgrade') -eq 0) 'Default running upgrade failed'
        Must ($old.WaitForExit(20000) -and $old.ExitCode -eq 0) 'Prior process did not close gracefully'
        $old.Dispose()
        VerifyInstalled; VerifyAction 'running-upgrade' $true
        $log=Get-Content -LiteralPath (Join-Path $state 'running-upgrade.log') -Raw
        Must ($log -match 'Snipit upgrade gate: verified installed process closed gracefully' -and
            $log -match 'Snipit upgrade gate: no running process at the private install target' -and
            $log -match 'MainEngineThread is returning 0') 'Native close/execute gate evidence missing'
        $app=VerifyLaunched ($before+1)
        VerifyPersisted $owned
        Duplicate $app ($before+1)
        CloseApp $app
        VerifyPersisted $owned
        Say 'PASS default MSI over running exact old tray: graceful prior exit, verified upgrade, ordinary-user new launch once, settings/library preserved'
        # Leave the exact candidate available for subsequent native UI and PAF checks.
    }
    'QuietRunning' {
        InstallPriorForRunning 'quiet-running'
        $owned=SeedRunningProfile 'quiet-running'; $before=CountLaunches
        $old=StartPrior $before
        Must ((RunMsi ('/i "'+$candidate+'" /qn') 'quiet-running-upgrade') -eq 1603) 'Quiet upgrade should refuse running instance'
        Must (!$old.HasExited -and (State $j.priorCode) -eq 5 -and (State $j.candidateCode) -eq -1 -and
            (Hash $exe) -ceq $j.priorExeSha -and (CountLaunches) -eq $before+1) 'Quiet refusal altered old app'
        VerifyAction 'quiet-running-upgrade' $false; VerifyPersisted $owned
        CloseApp $old
        Must ((RunMsi ('/x '+$j.priorCode+' /qn') 'quiet-running-prior-remove') -eq 0) 'Prior removal failed'
        Say 'PASS quiet running-upgrade refusal preserves old app and data; no launch'
    }
    'BusyEditor' {
        InstallPriorForRunning 'busy-editor'
        $owned=SeedRunningProfile 'busy-editor'
        Add-Type -AssemblyName System.Drawing
        $image=Join-Path $owned 'Synthetic editor input.png'
        $bitmap=[Drawing.Bitmap]::new(320,180)
        try{$g=[Drawing.Graphics]::FromImage($bitmap);try{$g.Clear([Drawing.Color]::CornflowerBlue)}finally{$g.Dispose()};$bitmap.Save($image,[Drawing.Imaging.ImageFormat]::Png)}finally{$bitmap.Dispose()}
        $before=CountLaunches
        $old=StartPrior $before ('--editor-test "'+$image+'"')
        [ordered]@{kind='editor';pid=$old.Id;launches=$before+1;owned=$owned;image=$image;imageHash=(Hash $image)}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $state 'busy.json') -Encoding UTF8
        $old.Dispose()
        Say 'READY real prior editor opened. Make an unsaved annotation with actual controls, then run BusyAttempt without closing editor.'
    }
    'BusyRecording' {
        InstallPriorForRunning 'busy-recording'
        $owned=SeedRunningProfile 'busy-recording';$before=CountLaunches
        $old=StartPrior $before
        [ordered]@{kind='recording';pid=$old.Id;launches=$before+1;owned=$owned}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $state 'busy.json') -Encoding UTF8
        $old.Dispose()
        Say 'READY real prior tray. Open Recorder and start recording this synthetic desktop; leave recording active during BusyAttempt.'
    }
    'BusyAttempt' {
        $b=Get-Content -LiteralPath (Join-Path $state 'busy.json') -Raw|ConvertFrom-Json
        $old=Get-Process -Id $b.pid
        Must ($old.Path -ieq $exe -and (State $j.priorCode) -eq 5 -and (Hash $exe) -ceq $j.priorExeSha) 'Wrong prior busy process'
        [void](RunMsi ('/i "'+$candidate+'"') ('busy-'+$b.kind) $false)
        Say 'Dismiss actual upgrade refusal, then run BusyCheck while the editor/recording remains active.'
    }
    'BusyCheck' {
        $b=Get-Content -LiteralPath (Join-Path $state 'busy.json') -Raw|ConvertFrom-Json
        $old=Get-Process -Id $b.pid
        $log=Get-Content -LiteralPath (Join-Path $state ('busy-'+$b.kind+'.log')) -Raw
        Must ($log -match 'could not confirm a safe close' -and $log -match 'MainEngineThread is returning 1603' -and
            !$old.HasExited -and $old.Path -ieq $exe -and (State $j.priorCode) -eq 5 -and
            (State $j.candidateCode) -eq -1 -and (Hash $exe) -ceq $j.priorExeSha -and
            (CountLaunches) -eq $b.launches) 'Busy refusal failed or modified old process'
        VerifyAction ('busy-'+$b.kind) $false;VerifyPersisted $b.owned
        if($b.kind -eq 'editor'){Must ((Hash $b.image) -ceq $b.imageHash) 'Source image changed'}
        Say "PASS real $($b.kind) process survived refusal, no upgrade/launch; inspect unsaved annotation or active recording manually. Stop/save/close through app, not force."
    }

    'FailureStart' {
        Clean
        $null=New-Item -Path $legacy -ErrorAction Stop
        New-ItemProperty -Path $legacy -Name DisplayName -Value 'Snipit-MsiLaunch-QA synthetic legacy sentinel' -PropertyType String -ErrorAction Stop | Out-Null
        [IO.File]::WriteAllText((Join-Path $state 'failure-before.txt'),[string](CountLaunches))
        $pidValue=RunMsi ('/i "'+$candidate+'" /qf') 'guard-fail' $false
        Say "Failure guard MSI started, PID=$pidValue. Dismiss actual legacy warning and MSI failure UI, then run FailureCheck."
    }
    'FailureCheck' {
        $l=Get-Content -LiteralPath (Join-Path $state 'guard-fail.log') -Raw
        Must ($l -match 'Older Snipit EXE found' -and $l -match 'MainEngineThread is returning 1603') 'Native legacy guard did not fail with expected warning'
        NoLaunch ([int](Get-Content -LiteralPath (Join-Path $state 'failure-before.txt') -Raw)); VerifyAction 'guard-fail' $false
        Must ((State $j.candidateCode) -eq -1 -and !(Test-Path -LiteralPath $folder) -and
            (Get-ItemProperty -LiteralPath $legacy).DisplayName -ceq 'Snipit-MsiLaunch-QA synthetic legacy sentinel') 'Failure changed program or legacy marker'
        Must ((Get-Item -LiteralPath $legacy).SubKeyCount -eq 0 -and (Get-Item -LiteralPath $legacy).ValueCount -eq 1) 'Unexpected legacy marker contents'
        Remove-Item -LiteralPath $legacy
        Say 'PASS interactive legacy refusal, no startup or install changes; synthetic sentinel unchanged'
    }
    default {
        & Clean; $before=CountLaunches
        if($Phase -eq 'Upgrade'){
            Must ((RunMsi ('/i "'+$prior+'" /qn') 'upgrade-prior') -eq 0) 'Exact prior installation failed'
            Must ((State $j.priorCode) -eq 5 -and (Hash $exe) -ceq $j.priorExeSha) 'Wrong prior version'; NoLaunch $before
        }
        $options=switch($Phase){ 'Quiet' {'/qn'} 'Basic' {'/qb'} 'OptOut' {'/qf SNIPIT_LAUNCH_AFTER_INSTALL=0'} 'DefaultFull' {''} default {'/qf'} }
        Must ((RunMsi ('/i "'+$candidate+'" '+$options) $Phase) -eq 0) 'Candidate installation failed'
        VerifyInstalled; VerifyAction $Phase ($Phase -in @('Full','DefaultFull','Upgrade'))
        if($Phase -in @('Full','DefaultFull','Upgrade')){
            $app=VerifyLaunched $before
            Duplicate $app $before
            CloseApp $app
            Say "PASS $Phase GUI installation auto-launched ordinary user tray once; duplicate flag was a no-op; graceful exit"
            # Repair is an interactive maintenance action, not another install launch.
            $priorCount=CountLaunches
            Must ((RunMsi ('/fomus '+$j.candidateCode+' /qf') "$Phase-repair") -eq 0) 'Repair failed'
            VerifyInstalled; NoLaunch $priorCount; VerifyAction "$Phase-repair" $false
            Say "PASS $Phase GUI repair did not launch"
            RemoveCandidate $Phase '/qf'
        } else {NoLaunch $before; Say "PASS $Phase installation did not launch"; RemoveCandidate $Phase }
        Say "PASS $Phase MSI uninstall did not launch"
    }
  }
} catch { Say "FAIL $Phase $($_.Exception.Message)"; throw }
