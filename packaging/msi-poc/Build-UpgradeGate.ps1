param([Parameter(Mandatory)][string]$OutputDir, [switch]$RunPolicyTests)
$ErrorActionPreference='Stop'
$vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if(!(Test-Path -LiteralPath $vswhere)){throw 'Visual Studio C++ build tools are required.'}
$vs=(& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath|Select-Object -First 1)
if([string]::IsNullOrWhiteSpace($vs)){throw 'No installed x64 C++ toolset.'}
$dev=Join-Path $vs 'VC\Auxiliary\Build\vcvars64.bat'
if(!(Test-Path -LiteralPath $dev)){throw 'No x64 C++ environment.'}
$out=[IO.Path]::GetFullPath($OutputDir)
if(Test-Path -LiteralPath $out){throw 'Choose a new output directory; preserve previous build evidence.'}
[void][IO.Directory]::CreateDirectory($out)
$source=Join-Path $PSScriptRoot 'UpgradeGate.cpp'
$dll=Join-Path $out 'SnipitUpgradeGate.dll'
$obj=Join-Path $out 'UpgradeGate.obj'
# The command line uses only reviewed source, fixed compiler options and resolved
# paths. No installer or user program is executed by this build.
foreach($path in @($dev,$source,$dll,$obj)){if($path -match '[%!"^&|<>\r\n]'){throw 'Unsupported build path.'}}
$kit=Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10'
$sdk=Get-ChildItem -LiteralPath (Join-Path $kit 'Include') -Directory |
    Where-Object { $_.Name -match '^10\.0\.\d+\.\d+$' -and
       (Test-Path -LiteralPath (Join-Path $_.FullName 'um\windows.h')) -and
       (Test-Path -LiteralPath (Join-Path $kit "Lib\$($_.Name)\um\x64\msi.lib")) } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if(!$sdk){throw 'No complete Windows SDK found.'}
$includes=@('um','shared','ucrt','winrt') | ForEach-Object { '/I"'+(Join-Path $sdk.FullName $_)+'"' }
$libroot=Join-Path $kit "Lib\$($sdk.Name)"
$libpaths=@('um\x64','ucrt\x64') | ForEach-Object { '/LIBPATH:"'+(Join-Path $libroot $_)+'"' }
$cmd='call "'+$dev+'" >nul && cl.exe /nologo /std:c++17 /EHsc /W4 /WX /O2 /MT /LD /DUNICODE /D_UNICODE '+($includes -join ' ')+' /Fo"'+$obj+'" /Fe"'+$dll+'" "'+$source+'" /link /DYNAMICBASE /NXCOMPAT /HIGHENTROPYVA '+($libpaths -join ' ')+' msi.lib shell32.lib ole32.lib advapi32.lib user32.lib bcrypt.lib uuid.lib'
Push-Location -LiteralPath $out
try{& $env:ComSpec /d /c $cmd; if($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $dll)){throw 'Native MSI gate build failed.'}}
finally{Pop-Location}
if($RunPolicyTests){
    $test=Join-Path $out 'UpgradeGatePolicyTest.exe'
    $testObj=Join-Path $out 'UpgradeGatePolicyTest.obj'
    $testCmd=$cmd.Replace('/LD ','/DSNIPIT_UPGRADE_GATE_TEST ').Replace($dll,$test).Replace($obj,$testObj)
    Push-Location -LiteralPath $out
    try{
        & $env:ComSpec /d /c $testCmd
        if($LASTEXITCODE -ne 0){throw 'Native policy test build failed.'}
        & $test
        if($LASTEXITCODE -ne 0){throw 'Native policy tests failed.'}
    } finally {Pop-Location}
}
Get-Item -LiteralPath $dll|Select FullName,Length
Get-FileHash -LiteralPath $dll -Algorithm SHA256
