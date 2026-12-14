param(
    [Parameter(Mandatory)][ValidatePattern('^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$')][string]$Version,
    [Parameter(Mandatory)][ValidatePattern('^[0-9]+$')][string]$StageRun,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{40}$')][string]$Commit,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{64}$')][string]$ArchiveSha,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{64}$')][string]$SetupSha,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{64}$')][string]$PortableSha,
    [string]$CachedArchive,
    [switch]$Publish
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-StrictMode -Version Latest
$repo = 'SeanShaffer88/Snipit'
if ($Publish -and ($env:GITHUB_ACTIONS -cne 'true' -or $env:GITHUB_EVENT_NAME -cne 'workflow_dispatch' -or
    $env:GITHUB_REPOSITORY -cne $repo -or $env:GITHUB_REF -cne 'refs/heads/main' -or
    $env:SNIPIT_NATIVE_VERIFIED -cne 'true')) {
    throw 'Publication requires the manual main workflow and explicit native confirmation.'
}
function Require([bool]$Condition, [string]$Problem) { if (!$Condition) { throw $Problem } }
function Sha([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Api([string]$Route) { & gh api $Route | ConvertFrom-Json }
$stage = Api "repos/$repo/actions/runs/$StageRun"
Require ($stage.path -ceq '.github/workflows/release.yml' -and $stage.event -ceq 'workflow_dispatch' -and
    $stage.repository.full_name -ceq $repo -and $stage.head_repository.full_name -ceq $repo -and
    $stage.head_sha -ceq $Commit -and $stage.status -ceq 'completed' -and $stage.conclusion -ceq 'success') 'Stage run provenance differs.'
$jobs = (Api "repos/$repo/actions/runs/$StageRun/jobs?filter=latest").jobs
Require (@($jobs | Where-Object { $_.name -ceq 'package' -and $_.conclusion -ceq 'success' }).Count -eq 1 -and
    @($jobs | Where-Object { $_.name -ceq 'publish' -and $_.conclusion -ceq 'skipped' }).Count -eq 1) 'Stage did not complete without publication.'
$files = (Api "repos/$repo/actions/runs/$StageRun/artifacts").artifacts
Require (@($files).Count -eq 1 -and $files[0].name -ceq 'checked-windows-release' -and !$files[0].expired -and
    $files[0].digest -ceq "sha256:$ArchiveSha" -and $files[0].workflow_run.id -eq [long]$StageRun -and
    $files[0].workflow_run.head_sha -ceq $Commit -and $files[0].size_in_bytes -gt 0 -and
    $files[0].size_in_bytes -lt 1GB) 'Stage artifact differs from the verified archive.'
$root = [IO.Directory]::CreateTempSubdirectory('snipit-promote-').FullName
if ($CachedArchive) { $zipPath = (Resolve-Path -LiteralPath $CachedArchive).Path }
else {
    $zipPath = Join-Path $root 'stage.zip'
    & gh api "repos/$repo/actions/artifacts/$($files[0].id)/zip" > $zipPath
}
Require ((Get-Item -LiteralPath $zipPath).Length -eq $files[0].size_in_bytes -and (Sha $zipPath) -ceq $ArchiveSha) 'Downloaded archive differs.'
$pafName = "SnipitPortable_$Version.paf.exe"
$zip = [IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $entries = @($zip.Entries | Where-Object { $_.FullName -cne 'dist-installer/' -or $_.Length -ne 0 })
    $standardNames = @("dist-installer/Snipit-v$Version-x64-Setup.exe", "dist-installer/Snipit-v$Version-x64-Setup.msi")
    $standard = @($entries | Where-Object { $standardNames -ccontains $_.FullName })
    Require ($standard.Count -eq 1) 'The stage must contain exactly one supported standard installer.'
    $setupName = [IO.Path]::GetFileName($standard[0].FullName)
    $stagePaths = @($standard[0].FullName, "dist-installer/$pafName", 'dist-installer/SHA256SUMS.txt', 'release-notes.md')
    $allow = @($stagePaths + 'stage-receipt.json')
    Require ($entries.Count -eq $allow.Count) 'Unexpected files in the stage archive.'
    foreach ($name in $allow) {
        $entry = @($entries | Where-Object FullName -CEQ $name)
        Require ($entry.Count -eq 1 -and $entry[0].Length -gt 0 -and $entry[0].Length -lt 512MB) "Unexpected archive entry: $name."
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry[0], (Join-Path $root ([IO.Path]::GetFileName($name))))
    }
} finally { $zip.Dispose() }
$receipt = Get-Content -LiteralPath (Join-Path $root 'stage-receipt.json') -Raw | ConvertFrom-Json
Require ($receipt.schema -eq 1 -and $receipt.repository -ceq $repo -and $receipt.commit -ceq $Commit -and
    $receipt.version -ceq $Version -and $receipt.ref -ceq "refs/heads/$($stage.head_branch)" -and
    $receipt.event -ceq 'workflow_dispatch' -and $receipt.run -ceq $StageRun -and
    [int]$receipt.attempt -eq $stage.run_attempt -and @($receipt.files).Count -eq 4) 'Stage receipt provenance differs.'
$artifacts = [ordered]@{}
foreach ($name in $stagePaths) {
    $leaf = [IO.Path]::GetFileName($name)
    $path = Join-Path $root $leaf
    $info = Get-Item -LiteralPath $path
    $hash = Sha $path
    $entry = @($receipt.files | Where-Object path -CEQ $name)
    Require ($entry.Count -eq 1 -and $entry[0].size -eq $info.Length -and $entry[0].sha256 -ceq $hash) "Receipt differs for $leaf."
    if ($leaf -cne 'release-notes.md') { $artifacts[$leaf] = @{ path = $path; size = $info.Length; sha = $hash } }
}
Require ($artifacts[$setupName].sha -ceq $SetupSha -and $artifacts[$pafName].sha -ceq $PortableSha) 'The installers are not the exact Windows-tested files.'
$expectedChecksums = @("$SetupSha  $setupName", "$PortableSha  $pafName")
$checksums = @(Get-Content -LiteralPath $artifacts['SHA256SUMS.txt'].path)
Require ($checksums.Count -eq 2 -and !(Compare-Object $checksums $expectedChecksums -CaseSensitive)) 'The checksum file differs.'
Write-Host "Verified both staged installers, source $Commit and run $StageRun. No files rebuilt."
if (!$Publish) { return }

# The built-in, job-scoped GitHub Actions token does not trigger a new tag workflow.
# Upload and verify a draft before creating the tag or making the release public.
$main = (Api "repos/$repo/git/ref/heads/main").object.sha
$relationship = Api "repos/$repo/compare/$Commit...$main"
Require ($relationship.merge_base_commit.sha -ceq $Commit -and $relationship.status -cin @('ahead', 'identical')) 'The verified source is not on main.'
$tag = "v$Version"
$notesPath = Join-Path $root 'release-notes.md'
$notes = Get-Content -LiteralPath $notesPath -Raw
function Find-Release {
    $pages = & gh api --paginate --slurp "repos/$repo/releases?per_page=100" | ConvertFrom-Json -NoEnumerate
    foreach ($page in $pages) { foreach ($row in $page) { if ($row.tag_name -ceq $tag) { $row } } }
}
function Check-Tag {
    $tags = @(Api "repos/$repo/git/matching-refs/tags/$tag" | Where-Object ref -CEQ "refs/tags/$tag")
    Require ($tags.Count -le 1) 'Duplicate tag references.'
    if ($tags.Count -eq 0) { return $false }
    Require ($tags[0].object.type -ceq 'commit' -and $tags[0].object.sha -ceq $Commit) 'Existing tag targets different bytes; never retag.'
    return $true
}
$release = @(Find-Release)
Require ($release.Count -le 1) 'Duplicate releases for this version.'
if (!$release.Count) {
    Require ($env:GITHUB_RUN_ATTEMPT -eq '1') 'No existing draft: a workflow retry must not create another.'
    Require (!(Check-Tag)) 'Unexpected existing version tag.'
    $createArgs = @('api','--method','POST',"repos/$repo/releases",'-f',"tag_name=$tag",'-f',"name=Snipit $Version",
        '-f',"target_commitish=$Commit",'-F','draft=true','-F','prerelease=false','-F',"body=@$notesPath")
    $created = & gh @createArgs | ConvertFrom-Json
    Require ($created.tag_name -ceq $tag -and $created.draft -and $created.target_commitish -ceq $Commit) 'New draft identity differs.'
    foreach ($delay in @(0, 1, 2, 4, 8)) {
        if ($delay) { Start-Sleep -Seconds $delay }
        $release = @(Find-Release)
        if ($release.Count) { break }
    }
    Require ($release.Count -eq 1 -and $release[0].id -eq $created.id -and $release[0].draft) 'The new draft was not visible with the same identity. Do not create another.'
}
$r = $release[0]
Require ($r.id -gt 0 -and $r.name -ceq "Snipit $Version" -and !$r.prerelease -and
    $r.target_commitish -ceq $Commit -and $r.body.Trim() -ceq $notes.Trim()) 'Remote release differs; no overwrite.'
if (!$r.draft) { Require (Check-Tag) 'Public release has no matching tag.' }
$inventory = @(Api "repos/$repo/releases/$($r.id)/assets?per_page=100")
Require ($inventory.Count -le $artifacts.Count -and
    @($inventory | Where-Object { $artifacts.Keys -cnotcontains $_.name }).Count -eq 0) 'Unexpected assets in the existing release.'
$checkDir = [IO.Directory]::CreateDirectory((Join-Path $root 'remote-readback')).FullName
function Check-RemoteAsset($Asset, [string]$Name) {
    Require ($Asset.size -eq $artifacts[$Name].size -and $Asset.state -ceq 'uploaded') "Wrong size or state: $Name."
    $download = Join-Path $checkDir $Name
    & gh api -H 'Accept: application/octet-stream' "repos/$repo/releases/assets/$($Asset.id)" > $download
    Require ((Sha $download) -ceq $artifacts[$Name].sha) "Remote bytes do not match for $Name."
}
$seen = @{}
foreach ($asset in $inventory) {
    Require (!$seen.ContainsKey($asset.name)) "Duplicate remote asset: $($asset.name)."
    Check-RemoteAsset $asset $asset.name
    $seen[$asset.name] = $asset.id
}
foreach ($name in $artifacts.Keys) {
    if (!$seen.ContainsKey($name)) {
        Require ($r.draft) 'Public release is incomplete; no changes are allowed.'
        $null = & gh release upload $tag $artifacts[$name].path --repo $repo
    }
}
foreach ($delay in @(0, 1, 2, 4, 8)) {
    if ($delay) { Start-Sleep -Seconds $delay }
    $inventory = @(Api "repos/$repo/releases/$($r.id)/assets?per_page=100")
    Require ($inventory.Count -le $artifacts.Count -and
        @($inventory | Where-Object { $artifacts.Keys -cnotcontains $_.name }).Count -eq 0) 'Unexpected files in the remote release.'
    if ($inventory.Count -eq $artifacts.Count -and !@($inventory | Where-Object state -CNE 'uploaded').Count) { break }
}
Require ($inventory.Count -eq $artifacts.Count -and !@($inventory | Where-Object state -CNE 'uploaded').Count) 'The remote inventory is incomplete.'
foreach ($name in $artifacts.Keys) {
    $item = @($inventory | Where-Object name -CEQ $name)
    Require ($item.Count -eq 1) "Wrong remote asset name: $name."
    if (!$seen.ContainsKey($name) -or $seen[$name] -ne $item[0].id) { Check-RemoteAsset $item[0] $name }
}
if ($r.draft) {
    if (!(Check-Tag)) {
        $null = & gh api --method POST "repos/$repo/git/refs" -f "ref=refs/tags/$tag" -f "sha=$Commit"
    }
    Require (Check-Tag) 'The new tag does not match the tested commit.'
    $null = & gh api --method PATCH "repos/$repo/releases/$($r.id)" -F 'draft=false' -f 'make_latest=true'
}
$last = Api "repos/$repo/releases/tags/$tag"
Require (!$last.draft -and $last.id -eq $r.id -and (Check-Tag)) 'GitHub did not confirm the expected public release and tag.'
Write-Output $last.html_url
