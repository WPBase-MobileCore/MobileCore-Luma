param(
  [Parameter(Mandatory = $true)][string]$Tag,
  [Parameter(Mandatory = $true)][string]$AssetDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($env:GH_TOKEN)) { throw 'GH_TOKEN is required for release publication' }
$AssetDirectory = [IO.Path]::GetFullPath($AssetDirectory)
$assets = @(Get-ChildItem -LiteralPath $AssetDirectory -File)
if ($assets.Count -eq 0) { throw 'No signed release assets were produced' }
$start = '<!-- luma-release-evidence:start -->'
$end = '<!-- luma-release-evidence:end -->'
$prerelease = $env:RELEASE_PRERELEASE -eq 'true'
$evidence = @"
$start
## Lumia $env:RUNTIME signed release evidence

- Tag: $Tag
- Package version: $env:PACKAGE_VERSION
- Source: $env:GITHUB_SERVER_URL/$env:GITHUB_REPOSITORY/commit/$env:GITHUB_SHA
- Workflow run: $env:GITHUB_SERVER_URL/$env:GITHUB_REPOSITORY/actions/runs/$env:GITHUB_RUN_ID
- Architectures: ARM, x86 (separate APPX packages)
- Identity/Publisher/minimum-system checks: passed
- Signing: certificate subject, validity, code-signing EKU, Authenticode signature and timestamp verified
- Integrity: SHA256SUMS.txt covers every published APPX
- Device installation and upgrade validation: **not-run**; CI package metadata is not device acceptance.

Store submission and user-data migration are separate maintainer-approved operations.
$end
"@
$existing = ''
& gh release view $Tag --json body --jq .body 2>$null
if ($LASTEXITCODE -eq 0) {
  $existing = (& gh release view $Tag --json body --jq .body 2>$null) -join "`n"
  $startIndex = $existing.IndexOf($start, [StringComparison]::Ordinal)
  $endIndex = $existing.IndexOf($end, [StringComparison]::Ordinal)
  if ($startIndex -ge 0 -and $endIndex -gt $startIndex) {
    $endIndex += $end.Length
    $existing = $existing.Remove($startIndex, $endIndex - $startIndex)
  }
}
$projectNotes = $existing.Trim()
$notes = if ($projectNotes) { "$projectNotes`n`n$evidence.Trim()" } else { $evidence.Trim() }
$notesFile = Join-Path $env:RUNNER_TEMP 'luma-release-notes.md'
[IO.File]::WriteAllText($notesFile, $notes, [Text.UTF8Encoding]::new($false))
& gh release view $Tag --json tagName 2>$null
if ($LASTEXITCODE -ne 0) {
  $arguments = @('release', 'create', $Tag, '--verify-tag', '--title', $Tag, '--notes-file', $notesFile)
  if ($prerelease) { $arguments += '--prerelease' }
  & gh @arguments
  if ($LASTEXITCODE -ne 0) { throw 'Release creation failed' }
} else {
  & gh release edit $Tag --notes-file $notesFile "--prerelease=$prerelease"
  if ($LASTEXITCODE -ne 0) { throw 'Release notes update failed' }
}
$assetPaths = @($assets | ForEach-Object { $_.FullName })
& gh release upload $Tag @assetPaths --clobber
if ($LASTEXITCODE -ne 0) { throw 'Release asset upload failed' }
Write-Host "Published $($assets.Count) signed assets to release $Tag"
