[CmdletBinding()]
param(
  [Parameter(Mandatory = $true)][ValidateSet('WP81', 'UWP')][string]$Runtime,
  [Parameter(Mandatory = $true)][string]$Tag,
  [Parameter(Mandatory = $true)][string]$InputDirectory,
  [Parameter(Mandatory = $true)][string]$OutputDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Package-Contract.ps1')
if ([string]::IsNullOrWhiteSpace($env:UWP_PFX_BASE64) -or [string]::IsNullOrEmpty($env:UWP_PFX_PASSWORD)) {
  throw 'Required release signing secrets UWP_PFX_BASE64/UWP_PFX_PASSWORD are not configured'
}
$RepositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$Contract = Get-LumaContract -Runtime $Runtime -RepositoryRoot $RepositoryRoot
$tagInfo = Get-TagVersion -Contract $Contract -Tag $Tag
$InputDirectory = [IO.Path]::GetFullPath($InputDirectory)
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$packages = @(Get-ChildItem -LiteralPath $InputDirectory -Recurse -File -Filter '*.appx' | Sort-Object Name)
if ($packages.Count -eq 0) { throw 'No APPX files were downloaded from the unsigned CI artifacts' }

$mainByArchitecture = @{}
foreach ($architecture in @('ARM', 'x86')) {
  $matches = @($packages | Where-Object {
    try {
      $manifest = Get-AppxManifestXml -Path $_.FullName
      $identities = @($manifest.GetElementsByTagName('Identity'))
      return $identities.Count -eq 1 -and
        ([string]$identities[0].GetAttribute('Name')) -ieq $Contract.Identity
    } catch { return $false }
  })
  $matches = @($matches | Where-Object {
    $manifest = Get-AppxManifestXml -Path $_.FullName
    ([string]$manifest.GetElementsByTagName('Identity')[0].GetAttribute('ProcessorArchitecture')) -eq $architecture
  })
  if ($matches.Count -ne 1) { throw "Expected one main $architecture APPX for $($Contract.Identity), found $($matches.Count)" }
  $mainByArchitecture[$architecture] = $matches[0]
}
$mainPaths = @($mainByArchitecture.Values | ForEach-Object { $_.FullName })
$verificationFiles = @(Get-ChildItem -LiteralPath $InputDirectory -Recurse -File -Filter 'verification.json')
$verificationByArchitecture = @{}
foreach ($architecture in @('ARM', 'x86')) {
  $verificationFile = @($verificationFiles | Where-Object {
    try {
      $data = Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json
      $data.runtime -eq $Runtime -and $data.architecture -eq $architecture
    } catch { $false }
  })
  if ($verificationFile.Count -ne 1) { throw "Missing or ambiguous CI verification report for $Runtime $architecture" }
  $verification = Get-Content -LiteralPath $verificationFile[0].FullName -Raw | ConvertFrom-Json
  $verificationByArchitecture[$architecture] = $verification
  if ($verification.status -ne 'passed' -or $verification.unsigned -ne $true -or $verification.sourceCommit -ne $env:GITHUB_SHA) {
    throw "CI verification provenance mismatch for $Runtime $architecture"
  }
  $mainPath = $mainByArchitecture[$architecture].FullName
  $mainHash = (Get-FileHash -LiteralPath $mainPath -Algorithm SHA256).Hash.ToLowerInvariant()
  $verifiedMain = @($verification.packages | Where-Object { $_.main -and $_.sha256 -eq $mainHash })
  if ($verifiedMain.Count -ne 1) { throw "Main APPX hash does not match its CI verification report: $($mainByArchitecture[$architecture].Name)" }
}
foreach ($package in $packages) {
  $packageArchitecture = [string](Get-AppxManifestXml -Path $package.FullName).GetElementsByTagName('Identity')[0].GetAttribute('ProcessorArchitecture')
  $packageHash = (Get-FileHash -LiteralPath $package.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
  $provenance = $verificationByArchitecture[$packageArchitecture]
  $verifiedPackage = @($provenance.packages | Where-Object { $_.sha256 -eq $packageHash })
  if ($verifiedPackage.Count -ne 1) { throw "APPX hash does not match CI verification for $packageArchitecture`: $($package.Name)" }
  $isMain = $package.FullName -in $mainPaths
  Assert-AppxPackage -Contract $Contract -Path $package.FullName -Architecture $packageArchitecture -IsMain:$isMain | Out-Null
}

$signtoolRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
$signtool = Get-ChildItem -LiteralPath $signtoolRoot -Recurse -File -Filter 'signtool.exe' -ErrorAction SilentlyContinue |
  Where-Object { $_.FullName -match '\\x64\\signtool\.exe$' } |
  Sort-Object { [version]$_.Directory.Parent.Name } |
  Select-Object -Last 1
if (-not $signtool) { throw 'signtool.exe was not found on the signing runner' }
$pfx = Join-Path $env:RUNNER_TEMP ('luma-' + [guid]::NewGuid().ToString('N') + '.pfx')
$certificate = $null
$releaseRecords = @()
try {
  [IO.File]::WriteAllBytes($pfx, [Convert]::FromBase64String($env:UWP_PFX_BASE64))
  $certificate = [Security.Cryptography.X509Certificates.X509Certificate2]::new(
    $pfx, $env:UWP_PFX_PASSWORD,
    [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet)
  $now = [DateTime]::UtcNow
  if ($certificate.NotBefore.ToUniversalTime() -gt $now -or $certificate.NotAfter.ToUniversalTime() -le $now) {
    throw 'Signing certificate is outside its validity period'
  }
  if ($certificate.Subject -cne $Contract.Publisher) {
    throw "Certificate subject '$($certificate.Subject)' does not match expected Publisher '$($Contract.Publisher)'"
  }
  if (-not $certificate.HasPrivateKey) { throw 'Signing certificate has no private key' }
  $codeSigningOid = [Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.3')
  $hasCodeSigning = $false
  foreach ($extension in $certificate.Extensions) {
    if ($extension.Oid.Value -eq '2.5.29.37') {
      $eku = [Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($extension, $false)
      $hasCodeSigning = @($eku.EnhancedKeyUsages | Where-Object { $_.Value -eq $codeSigningOid.Value }).Count -gt 0
    }
  }
  if (-not $hasCodeSigning) { throw 'Signing certificate does not have the code-signing EKU' }

  foreach ($package in $packages) {
    $destination = Join-Path $OutputDirectory $package.Name
    Copy-Item -LiteralPath $package.FullName -Destination $destination -Force
    $isMain = $package.FullName -in $mainPaths
    $signature = Get-AuthenticodeSignature -LiteralPath $destination
    if ($isMain) {
      if ($signature.Status -ne 'NotSigned') { throw "Main CI package must be unsigned before release signing: $($package.Name)" }
      & $signtool.FullName sign /fd SHA256 /f $pfx /p $env:UWP_PFX_PASSWORD `
        /tr http://timestamp.digicert.com /td SHA256 $destination
      if ($LASTEXITCODE -ne 0) { throw "Signing failed: $($package.Name)" }
      & $signtool.FullName verify /pa /v /tw $destination
      if ($LASTEXITCODE -ne 0) { throw "Signature verification failed: $($package.Name)" }
      $signature = Get-AuthenticodeSignature -LiteralPath $destination
      if ($signature.Status -ne 'Valid') { throw "APPX signature is not Valid: $($package.Name) ($($signature.Status))" }
      if (-not $signature.TimeStamperCertificate) { throw "APPX signature has no trusted timestamp: $($package.Name)" }
      if ($signature.SignerCertificate.Subject -cne $Contract.Publisher) {
        throw "APPX signer does not match Publisher: $($package.Name)"
      }
      Assert-AppxPackage -Contract $Contract -Path $destination -Architecture $(
        [string](Get-AppxManifestXml -Path $destination).GetElementsByTagName('Identity')[0].GetAttribute('ProcessorArchitecture')
      ) -IsMain | Out-Null
    } else {
      if ($signature.Status -ne 'Valid') { throw "Dependency must arrive with a valid existing signature: $($package.Name) ($($signature.Status))" }
      if (-not $signature.TimeStamperCertificate) { throw "Dependency has no trusted timestamp: $($package.Name)" }
      & $signtool.FullName verify /pa /v /tw $destination
      if ($LASTEXITCODE -ne 0) { throw "Dependency signature verification failed: $($package.Name)" }
    }
    $record = Assert-AppxPackage -Contract $Contract -Path $destination -Architecture $(
      [string](Get-AppxManifestXml -Path $destination).GetElementsByTagName('Identity')[0].GetAttribute('ProcessorArchitecture')
    ) -IsMain:$isMain
    $releaseRecords += [pscustomobject]@{
      file = $record.file
      sha256 = $record.sha256
      architecture = $record.architecture
      identity = $record.identity
      version = $record.version
      main = $record.main
      signatureStatus = $signature.Status.ToString()
      signer = $signature.SignerCertificate.Subject
      timestampSubject = $signature.TimeStamperCertificate.Subject
    }
  }

  $checksums = Join-Path $OutputDirectory 'SHA256SUMS.txt'
  [IO.File]::WriteAllLines($checksums, @($releaseRecords | Sort-Object file | ForEach-Object {
    "$($_.sha256)  $($_.file)"
  }), [Text.UTF8Encoding]::new($false))
  $report = [ordered]@{
    schemaVersion = 1
    status = 'passed'
    runtime = $Runtime
    tag = $Tag
    packageVersion = $Contract.Version
    prerelease = [bool]$tagInfo.Prerelease
    sourceCommit = $env:GITHUB_SHA
    generatedAtUtc = [DateTime]::UtcNow.ToString('o')
    identity = $Contract.Identity
    publisher = $Contract.Publisher
    minimumSystem = $Contract.ExpectedMinimum
    certificate = [ordered]@{
      subject = $certificate.Subject
      thumbprint = $certificate.Thumbprint
      notBeforeUtc = $certificate.NotBefore.ToUniversalTime().ToString('o')
      notAfterUtc = $certificate.NotAfter.ToUniversalTime().ToString('o')
    }
    packages = $releaseRecords
    deviceValidation = 'not-run'
  }
  [IO.File]::WriteAllText((Join-Path $OutputDirectory 'release-report.json'), ($report | ConvertTo-Json -Depth 10), [Text.UTF8Encoding]::new($false))
  $notes = @"
# Signed $Runtime release evidence

- Tag: $Tag
- Package version: $($Contract.Version)
- Identity: $($Contract.Identity)
- Publisher: $($Contract.Publisher)
- Minimum system: $($Contract.ExpectedMinimum)
- Certificate subject: $($certificate.Subject)
- Certificate validity: $($certificate.NotBefore.ToUniversalTime().ToString('o')) to $($certificate.NotAfter.ToUniversalTime().ToString('o'))
- SHA-256: covers every published APPX in SHA256SUMS.txt
- Device installation/upgrade validation: **not-run**

| APPX | Architecture | Signature | SHA-256 |
| --- | --- | --- | --- |
"@
  foreach ($record in $releaseRecords) { $notes += "`n| $($record.file) | $($record.architecture) | $($record.signatureStatus) | $($record.sha256) |" }
  [IO.File]::WriteAllText((Join-Path $OutputDirectory 'release-report.md'), $notes, [Text.UTF8Encoding]::new($false))
  "PACKAGE_VERSION=$($Contract.Version)" >> $env:GITHUB_ENV
  "RELEASE_PRERELEASE=$($tagInfo.Prerelease.ToString().ToLowerInvariant())" >> $env:GITHUB_ENV
  Write-Host "Signed and verified $Runtime packages for $Tag; SHA256SUMS.txt covers $($releaseRecords.Count) APPX files."
} finally {
  if (Test-Path -LiteralPath $pfx) { Remove-Item -LiteralPath $pfx -Force }
  if ($certificate) { $certificate.Dispose() }
}
