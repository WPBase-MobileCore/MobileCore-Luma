param(
  [Parameter(Mandatory = $true)][ValidateSet('WP81', 'UWP')][string]$Runtime,
  [Parameter(Mandatory = $true)][ValidateSet('ARM', 'x86')][string]$Architecture,
  [Parameter(Mandatory = $true)][string]$OutputDirectory,
  [Parameter(Mandatory = $true)][ValidateSet('success', 'failure', 'cancelled')][string]$Outcome
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Package-Contract.ps1')
$RepositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$Contract = Get-LumaContract -Runtime $Runtime -RepositoryRoot $RepositoryRoot
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$verificationPath = Join-Path $OutputDirectory 'verification.json'
$verification = $null
if (Test-Path -LiteralPath $verificationPath -PathType Leaf) {
  try { $verification = Get-Content -LiteralPath $verificationPath -Raw | ConvertFrom-Json } catch { $verification = $null }
}
$status = if ($Outcome -eq 'success' -and $verification -and $verification.status -eq 'passed') { 'passed' } else { $Outcome }
$report = [ordered]@{
  schemaVersion = 1
  status = $status
  runtime = $Runtime
  architecture = $Architecture
  configuration = 'Release'
  generatedAtUtc = [DateTime]::UtcNow.ToString('o')
  sourceCommit = $env:GITHUB_SHA
  workflowRun = $env:GITHUB_SERVER_URL + '/' + $env:GITHUB_REPOSITORY + '/actions/runs/' + $env:GITHUB_RUN_ID
  identity = $Contract.Identity
  publisher = $Contract.Publisher
  sourceVersion = $Contract.Version
  minimumSystem = $Contract.ExpectedMinimum
  targetSdk = $Contract.TargetVersion
  runnerLabels = @($env:RUNNER_LABELS -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
  deviceValidation = 'not-run'
  message = if ($status -eq 'passed') {
    'APPX architecture, identity, minimum system, executable PE, dependencies and unsigned status verified.'
  } else {
    'Build or verification did not pass. Inspect the failed step logs; no success is inferred from this report.'
  }
  verification = $verification
}
$jsonPath = Join-Path $OutputDirectory 'build-report.json'
[IO.File]::WriteAllText($jsonPath, ($report | ConvertTo-Json -Depth 12), [Text.UTF8Encoding]::new($false))
$markdown = @"
# Luma $Runtime $Architecture build report

- Status: **$status**
- Generated (UTC): $($report.generatedAtUtc)
- Source: $($report.sourceCommit)
- Workflow: $($report.workflowRun)
- Package identity: $($Contract.Identity)
- Publisher: $($Contract.Publisher)
- Source version: $($Contract.Version)
- Minimum system: $($Contract.ExpectedMinimum)
- Target SDK: $($Contract.TargetVersion)
- Runner labels: $($report.runnerLabels -join ', ')
- Device validation: **not-run**

$($report.message)

## Produced APPX checksums

"@
$packagesRoot = Join-Path $OutputDirectory 'packages'
$packages = if (Test-Path -LiteralPath $packagesRoot) {
  @(Get-ChildItem -LiteralPath $packagesRoot -Recurse -File -Filter '*.appx' | Sort-Object Name)
} else { @() }
if (@($packages).Count -eq 0) {
  $markdown += "`nNo APPX was produced.`n"
} else {
  $markdown += "`n| APPX | SHA-256 |`n| --- | --- |`n"
  foreach ($package in $packages) {
    $markdown += "| $($package.Name) | ``$((Get-FileHash -LiteralPath $package.FullName -Algorithm SHA256).Hash.ToLowerInvariant())`` |`n"
  }
}
$markdownPath = Join-Path $OutputDirectory 'build-report.md'
[IO.File]::WriteAllText($markdownPath, $markdown, [Text.UTF8Encoding]::new($false))
Write-Host "Build report: $jsonPath ($status)"
