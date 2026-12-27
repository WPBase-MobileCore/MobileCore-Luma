param(
  [Parameter(Mandatory = $true)][string]$RequiredLabel
)

$ErrorActionPreference = 'Stop'
if (-not $env:OS -or $env:OS -ne 'Windows_NT') {
  throw 'This workflow requires a Windows self-hosted runner; refusing a non-Windows runner.'
}
$labels = @($env:RUNNER_LABELS -split ',' | ForEach-Object { $_.Trim() } |
  Where-Object { $_ })
$matched = @($labels | Where-Object { $_ -ieq $RequiredLabel }).Count -gt 0
if (-not $matched) {
  throw "Required runner label '$RequiredLabel' is missing. Provision an approved self-hosted Windows runner with that exact label; hosted-runner fallback is intentionally disabled."
}

[pscustomobject]@{
  requiredLabel = $RequiredLabel
  runnerName = $env:RUNNER_NAME
  labels = $labels
  osVersion = [Environment]::OSVersion.VersionString
  processorCount = [Environment]::ProcessorCount
  checkedAtUtc = [DateTime]::UtcNow.ToString('o')
} | ConvertTo-Json -Depth 4 | Write-Host
