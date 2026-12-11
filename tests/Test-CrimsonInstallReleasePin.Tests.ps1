# Exercise the gate with deterministic GitHub results. No downloads or installers.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$check = Join-Path $PSScriptRoot 'Test-CrimsonInstallReleasePin.ps1'
$pinPath = Join-Path $root 'packaging/crimsoninstall.json'
$pin = (Get-Content -LiteralPath $pinPath -Raw | ConvertFrom-Json).crimsoninstall

function git {
    $global:LASTEXITCODE = 0
    "$($global:SnipitGateFixture.headSha) refs/heads/main"
    "$($global:SnipitGateFixture.tagSha) refs/tags/$($pin.tag)"
    if ($global:SnipitGateFixture.peeledSha) { "$($global:SnipitGateFixture.peeledSha) refs/tags/$($pin.tag)^{}" }
}

function Invoke-RestMethod {
    param($Uri, $Headers, $TimeoutSec)
    if ($global:SnipitGateFixture.offline) { throw 'GitHub unreachable in test.' }
    if ($Uri -like '*/releases/latest') {
        return [pscustomobject]@{
            tag_name = $pin.tag; draft = $false; prerelease = $false
            assets = @([pscustomobject]@{
                name = $pin.asset; digest = "sha256:$($global:SnipitGateFixture.digest)"; size = $pin.size; browser_download_url = $pin.url
            })
        }
    }
    if ($Uri -notlike '*/actions/workflows/ci.yml/runs?*') { throw "Unexpected URL: $Uri" }
    [pscustomobject]@{ workflow_runs = @([pscustomobject]@{
        id = 123; head_sha = $global:SnipitGateFixture.headSha; head_branch = 'main'; event = 'push'; status = 'completed'; conclusion = $global:SnipitGateFixture.ciResult
    }) }
}

function Expect-Refusal([string]$Message) {
    $err = $null
    try { & $check -PinFile $pinPath } catch { $err = $_.Exception.Message }
    if ($null -eq $err -or -not $err.Contains($Message)) { throw "Expected refusal '$Message'; got '$err'." }
}

$global:SnipitGateFixture = @{
    headSha = $pin.commit; tagSha = $pin.commit; peeledSha = $null
    ciResult = 'success'; digest = $pin.sha256; offline = $false
}
try {
    & $check -PinFile $pinPath   # lightweight tag
    $global:SnipitGateFixture.tagSha = 'f' * 40
    $global:SnipitGateFixture.peeledSha = $pin.commit
    & $check -PinFile $pinPath   # annotated tag
    $global:SnipitGateFixture.peeledSha = 'e' * 40
    Expect-Refusal 'does not resolve'
    $global:SnipitGateFixture.peeledSha = $pin.commit
    $global:SnipitGateFixture.headSha = 'e' * 40
    Expect-Refusal 'is not current main'
    $global:SnipitGateFixture.headSha = $pin.commit
    $global:SnipitGateFixture.digest = 'e' * 64
    Expect-Refusal 'does not match'
    $global:SnipitGateFixture.digest = $pin.sha256
    $global:SnipitGateFixture.ciResult = 'failure'
    Expect-Refusal 'No successful CrimsonInstall CI'
    $global:SnipitGateFixture.ciResult = 'success'
    $global:SnipitGateFixture.offline = $true
    Expect-Refusal 'GitHub unreachable'
    Write-Host 'Seven compiler pin checks passed.'
} finally {
    Remove-Variable SnipitGateFixture -Scope Global
}
