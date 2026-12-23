# Opt-in interactive Windows lab. Launches and closes the isolated portable app,
# briefly owns Print Screen, and takes ordinary no-clipboard screenshots of the lab.
# Do not run on a machine with another Snipit process or private screen content.
param([Parameter(Mandatory=$true)][string]$Executable)
$ErrorActionPreference = 'Stop'
if (Get-Process -Name Snipit,SnipitPortable -ErrorAction SilentlyContinue) {
    throw 'Use an isolated lab with no other Snipit process.'
}
$source = Split-Path (Resolve-Path -LiteralPath $Executable).Path -Parent
$scratch = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ('snipit-output-relocation-' + [guid]::NewGuid().ToString('N')))).FullName

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class RelocationWindowCloser {
    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    public static void Close(int pid) {
        EnumWindows((h,l) => {
            uint owner; GetWindowThreadProcessId(h,out owner);
            if(owner==(uint)pid) PostMessage(h,0x10,IntPtr.Zero,IntPtr.Zero);
            return true;
        },IntPtr.Zero);
    }
}
"@

function Invoke-CaptureCli([string]$exe, [string[]]$cli) {
    $info = [Diagnostics.ProcessStartInfo]::new($exe)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.Arguments = ($cli | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $child = [Diagnostics.Process]::Start($info)
    try {
        $out = $child.StandardOutput.ReadToEndAsync()
        $err = $child.StandardError.ReadToEndAsync()
        if (!$child.WaitForExit(60000)) { $child.Kill(); throw 'CLI timed out.' }
        if ($child.ExitCode -ne 0) { throw "CLI failed: $($out.Result) $($err.Result)" }
        return $out.Result.Trim()
    } finally { $child.Dispose() }
}
function Assert-Image([string]$file) {
    Add-Type -AssemblyName System.Drawing
    $image = [Drawing.Image]::FromFile($file)
    try {
        if ($image.Width -lt 1 -or $image.Height -lt 1) { throw 'Invalid capture.' }
    } finally { $image.Dispose() }
}
function Run-Startup([string]$exe, [string]$prefsPath) {
    $first = Start-Process -FilePath $exe -PassThru -WindowStyle Hidden
    try {
        $until = [DateTime]::UtcNow.AddSeconds(45)
        do {
            if ($first.HasExited) { throw 'Snipit unexpectedly exited.' }
            Start-Sleep -Milliseconds 350
            $settings = Get-Content -LiteralPath $prefsPath -Raw | ConvertFrom-Json
        } until ($settings.PortableOutput -or [DateTime]::UtcNow -gt $until)
        if (!$settings.PortableOutput) { throw 'The normal launch did not record portable output metadata.' }
        [RelocationWindowCloser]::Close($first.Id)
        if (!$first.WaitForExit(15000)) { throw 'Snipit did not close cleanly.' }
        if ($first.ExitCode -ne 0) { throw "Snipit exited $($first.ExitCode)." }
    } finally {
        if (!$first.HasExited) {
            $first.Kill()
            $first.WaitForExit()
            $null = Invoke-CaptureCli $exe @('--restore-printscreen')
        }
        $first.Dispose()
    }
}
try {
    foreach ($layout in @('Plain','PortableApps')) {
        $old = Join-Path $scratch "$layout old"
        $moved = Join-Path $scratch "$layout moved"
        $payload = if ($layout -eq 'PortableApps') { Join-Path $old 'App\Snipit' } else { $old }
        $data = Join-Path $old 'Data'
        $output = Join-Path $data 'Custom captures'
        $prefs = Join-Path $data 'settings.json'
        $null = New-Item -ItemType Directory -Path $payload,$output -Force
        Copy-Item -Path (Join-Path $source '*') -Destination $payload -Recurse
        $exe = Join-Path $payload 'Snipit.exe'
        @{SchemaVersion=1; OutputFolder=$output; ShowToasts=$false} | ConvertTo-Json | Set-Content -LiteralPath $prefs -Encoding UTF8
        Run-Startup $exe $prefs
        $saved = Get-Content -LiteralPath $prefs -Raw | ConvertFrom-Json
        if ($saved.PortableOutput.Source -ne $output -or $saved.PortableOutput.Relative -ne 'Custom captures') {
            throw 'Normal startup stored incorrect output metadata.'
        }
        $beforeFile = Invoke-CaptureCli $exe @('--fullscreen','--no-clipboard')
        if ((Split-Path $beforeFile -Parent) -ne $output) { throw 'Original capture was not saved to the configured folder.' }
        Assert-Image $beforeFile
        $beforeHash = (Get-FileHash -LiteralPath $beforeFile).Hash

        Copy-Item -LiteralPath $old -Destination $moved -Recurse
        $relocatedExe = if ($layout -eq 'PortableApps') { Join-Path $moved 'App\Snipit\Snipit.exe' } else { Join-Path $moved 'Snipit.exe' }
        $relocatedData = Join-Path $moved 'Data'
        $relocatedOutput = Join-Path $relocatedData 'Custom captures'
        $relocatedPrefs = Join-Path $relocatedData 'settings.json'
        $prefsHash = (Get-FileHash -LiteralPath $relocatedPrefs).Hash
        $recent = Invoke-CaptureCli $relocatedExe @('--list-captures') | ConvertFrom-Json
        if (@($recent.captures | Where-Object { (Split-Path $_.path -Parent) -eq $relocatedOutput }).Count -ne 1) {
            throw 'Read-only library lookup did not use the moved output.'
        }
        if ((Get-FileHash -LiteralPath $relocatedPrefs).Hash -ne $prefsHash) { throw 'Read-only CLI rewrote settings.' }
        Start-Sleep -Milliseconds 1100
        $afterFile = Invoke-CaptureCli $relocatedExe @('--fullscreen','--no-clipboard')
        if ((Split-Path $afterFile -Parent) -ne $relocatedOutput) { throw 'Moved capture used the old location.' }
        Assert-Image $afterFile
        if (@(Get-ChildItem -LiteralPath $output -File).Count -ne 1 -or (Get-FileHash -LiteralPath $beforeFile).Hash -ne $beforeHash) {
            throw 'The moved copy wrote to or changed the original output.'
        }
        # Explicit external paths must stay absolute even with stale metadata in a hand-edited file.
        $external = Join-Path $scratch "$layout external"
        $changed = Get-Content -LiteralPath $relocatedPrefs -Raw | ConvertFrom-Json
        $changed.OutputFolder = $external
        $changed | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath $relocatedPrefs -Encoding UTF8
        $externalFile = Invoke-CaptureCli $relocatedExe @('--fullscreen','--no-clipboard')
        if ((Split-Path $externalFile -Parent) -ne $external) { throw 'Explicit external output was incorrectly rebased.' }
        Assert-Image $externalFile
        Write-Host "${layout}: GUI startup migrated legacy local output; real CLI captures followed relocation; read-only library and old files remained intact; external stayed external."
    }
} finally {
    $resolved = (Resolve-Path -LiteralPath $scratch).Path
    if ($resolved -ne $scratch -or (Split-Path $resolved -Leaf) -notlike 'snipit-output-relocation-*') {
        throw 'Refusing to clean an unexpected folder.'
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}

