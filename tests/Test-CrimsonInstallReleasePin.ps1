# Release-only check. The package scripts still hash the downloaded bytes.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PinFile
)

$ErrorActionPreference = 'Stop'
$ownerRepo = 'SeanShaffer88/CrimsonInstall'
$pin = (Get-Content -LiteralPath $PinFile -Raw | ConvertFrom-Json).crimsoninstall
if ($pin.tag -cnotmatch '^v\d+\.\d+\.\d+$' -or $pin.commit -cnotmatch '^[0-9a-f]{40}$' -or
    $pin.sha256 -cnotmatch '^[0-9a-f]{64}$' -or [long]$pin.size -le 0) {
    throw 'CrimsonInstall needs a release tag, full source commit, asset size, and SHA-256.'
}
$assetName = "CrimsonInstall-$($pin.tag)-x64-Setup.exe"
$expectedUrl = "https://github.com/$ownerRepo/releases/download/$($pin.tag)/$assetName"
if ($pin.version -cne $pin.tag.Substring(1) -or $pin.asset -cne $assetName -or $pin.url -cne $expectedUrl) {
    throw 'The pinned CrimsonInstall release identity is inconsistent.'
}

$tagRef = "refs/tags/$($pin.tag)"
$branchRef = 'refs/heads/main'
$refs = & git ls-remote --exit-code -- "https://github.com/$ownerRepo.git" $branchRef $tagRef "$tagRef^{}"
if ($LASTEXITCODE -ne 0) { throw 'Cannot verify CrimsonInstall main and its release tag.' }
$commits = @{}
foreach ($line in $refs) {
    if ($line -cmatch '^([0-9a-f]{40})\s+(\S+)$') { $commits[$Matches[2]] = $Matches[1] }
}
$tagCommit = if ($commits.ContainsKey("$tagRef^{}")) { $commits["$tagRef^{}"] } else { $commits[$tagRef] }
$mainCommit = $commits[$branchRef]
if (-not $mainCommit -or -not $tagCommit -or $tagCommit -cne $pin.commit) {
    throw 'The CrimsonInstall tag does not resolve to the pinned source commit.'
}
if ($pin.commit -cne $mainCommit) {
    throw "CrimsonInstall $($pin.tag) ($($pin.commit)) is not current main ($mainCommit). Qualify and pin a release for current main before publishing."
}

$headers = @{ Accept = 'application/vnd.github+json'; 'User-Agent' = 'windows-release-preflight' }
if ($env:GH_TOKEN) { $headers.Authorization = "Bearer $env:GH_TOKEN" }
$api = "https://api.github.com/repos/$ownerRepo"
# Do not catch or waive a failed lookup. A release needs positive evidence.
$release = Invoke-RestMethod -Uri "$api/releases/latest" -Headers $headers -TimeoutSec 30
$asset = @($release.assets | Where-Object name -CEQ $assetName)
if ($release.tag_name -cne $pin.tag -or $release.draft -ne $false -or $release.prerelease -ne $false -or
    $asset.Count -ne 1 -or $asset[0].browser_download_url -cne $expectedUrl -or
    [long]$asset[0].size -ne [long]$pin.size -or $asset[0].digest -cne "sha256:$($pin.sha256)") {
    throw 'The latest stable CrimsonInstall asset does not match the pinned tag, size and SHA-256.'
}
$runs = Invoke-RestMethod -Uri "$api/actions/workflows/ci.yml/runs?head_sha=$mainCommit&branch=main&event=push&per_page=1" -Headers $headers -TimeoutSec 30
$run = @($runs.workflow_runs | Where-Object {
    $_.head_sha -ceq $mainCommit -and $_.head_branch -ceq 'main' -and $_.event -ceq 'push' -and
    $_.status -ceq 'completed' -and $_.conclusion -ceq 'success'
})
if ($run.Count -ne 1) { throw "No successful CrimsonInstall CI on current main ($mainCommit)." }
Write-Host "Verified CrimsonInstall $($pin.tag), exact source $mainCommit, asset SHA-256 $($pin.sha256), CI $($run[0].id)."
