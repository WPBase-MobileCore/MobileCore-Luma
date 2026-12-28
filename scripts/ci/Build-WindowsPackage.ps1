[CmdletBinding()]
param(
  [Parameter(Mandatory = $true)][ValidateSet('WP81', 'UWP')][string]$Runtime,
  [Parameter(Mandatory = $true)][ValidateSet('ARM', 'x86')][string]$Architecture,
  [Parameter(Mandatory = $true)][ValidateSet('Release')][string]$Configuration = 'Release',
  [Parameter(Mandatory = $true)][string]$OutputDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$env:MSBUILDDISABLENODEREUSE = '1'
. (Join-Path $PSScriptRoot 'Package-Contract.ps1')
$RepositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$Contract = Get-LumaContract -Runtime $Runtime -RepositoryRoot $RepositoryRoot
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null

function Find-NuGet {
  $command = Get-Command nuget -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
  if ($command) { return $command.Source }
  $candidates = @(
    (Join-Path $env:ProgramFiles 'NuGet\nuget.exe'),
    (Join-Path ${env:ProgramFiles(x86)} 'NuGet\nuget.exe')
  )
  foreach ($candidate in $candidates) {
    if (Test-Path -LiteralPath $candidate -PathType Leaf) { return $candidate }
  }
  throw 'nuget.exe was not found. Install NuGet 5.8+ or use actions/setup-nuget.'
}

function Find-MSBuild {
  param([string]$RequiredVersion)
  $candidates = [Collections.Generic.List[string]]::new()
  if ($env:MSBUILD_PATH) {
    if (-not (Test-Path -LiteralPath $env:MSBUILD_PATH -PathType Leaf)) { throw "MSBUILD_PATH does not exist: $env:MSBUILD_PATH" }
    if ([IO.Path]::GetFileName($env:MSBUILD_PATH) -ine 'MSBuild.exe') { throw 'MSBUILD_PATH must point to MSBuild.exe' }
    $candidates.Add($env:MSBUILD_PATH)
  }
  $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
  if (Test-Path -LiteralPath $vswhere -PathType Leaf) {
    $arguments = @('-latest', '-products', '*', '-requires', 'Microsoft.Component.MSBuild', '-find', 'MSBuild\**\Bin\MSBuild.exe')
    if ($RequiredVersion) { $arguments += @('-version', $RequiredVersion) }
    $found = & $vswhere @arguments
    if ($LASTEXITCODE -ne 0) { throw "vswhere failed for MSBuild $RequiredVersion" }
    foreach ($path in $found) {
      # Only Bin\MSBuild.exe is the 32-bit toolchain required by these legacy targets.
      if ($path -match '\\Bin\\MSBuild\.exe$') { $candidates.Add($path) }
    }
  }
  if (-not $RequiredVersion -or $RequiredVersion -eq '14.0') {
    $candidates.Add((Join-Path ${env:ProgramFiles(x86)} 'MSBuild\14.0\Bin\MSBuild.exe'))
  }
  foreach ($candidate in ($candidates | Sort-Object -Unique)) {
    if (Test-Path -LiteralPath $candidate -PathType Leaf) { return $candidate }
  }
  if ($RequiredVersion -eq '14.0') {
    # VS2017 x86 MSBuild can evaluate the v14.0 Phone targets when VisualStudioVersion=14.0.
    $fallback = Find-MSBuild -RequiredVersion '15.0'
    if ($fallback) { return $fallback }
  }
  throw "No x86 MSBuild$(if ($RequiredVersion) { " $RequiredVersion" }) found. Install the Visual Studio workload required by $Runtime on the hosted runner."
}

function Assert-NativeExitCode {
  param([string]$Operation)
  if ($LASTEXITCODE -ne 0) { throw "$Operation failed with exit code $LASTEXITCODE" }
}

$buildMsbuild = if ($Runtime -eq 'WP81') { Find-MSBuild -RequiredVersion '14.0' } else { Find-MSBuild }
$restoreMsbuild = $buildMsbuild
if ($Runtime -eq 'WP81') {
  # NuGet 8 generates PackageReference restore targets that MSBuild 14 cannot
  # evaluate. Use the latest MSBuild for restore while pointing WindowsXaml at
  # the installed VS2015/Phone 8.1 targets.
  $restoreMsbuild = $null
  foreach ($version in @('17.0', '16.0', '15.0')) {
    try { $restoreMsbuild = Find-MSBuild -RequiredVersion $version; break } catch {}
  }
  if (-not $restoreMsbuild) { throw 'WP81 PackageReference restore requires Visual Studio 2017 or newer MSBuild.' }
}
# A machine-wide Version variable can override the NuGet package version.
Remove-Item Env:Version -ErrorAction SilentlyContinue
$nuget = if ($Runtime -eq 'WP81') { Find-NuGet } else { 'MSBuild /restore' }

if ($Runtime -eq 'WP81') {
  $msbuildExtensions = if ($env:MSBuildExtensionsPath) { $env:MSBuildExtensionsPath } else { Join-Path ${env:ProgramFiles(x86)} 'MSBuild' }
  $phoneTargets = Join-Path $msbuildExtensions 'Microsoft\WindowsXaml\v14.0\8.1\Microsoft.Windows.UI.Xaml.CSharp.targets'
  if (-not (Test-Path -LiteralPath $phoneTargets -PathType Leaf)) {
    throw "Windows Phone 8.1 targets not found: $phoneTargets"
  }
  $previousVisualStudioVersion = $env:VisualStudioVersion
  $previousMsbuildExtensionsPath = $env:MSBuildExtensionsPath
  try {
    $env:VisualStudioVersion = '14.0'
    $env:MSBuildExtensionsPath = Join-Path ${env:ProgramFiles(x86)} 'MSBuild'
    Write-Host "Restoring WP81 project with $restoreMsbuild and VS2015 WindowsXaml targets"
    & $nuget restore $Contract.Project -NonInteractive -MSBuildPath $restoreMsbuild -Verbosity detailed
    Assert-NativeExitCode 'NuGet restore (WP81)'
  } finally {
    $env:VisualStudioVersion = $previousVisualStudioVersion
    $env:MSBuildExtensionsPath = $previousMsbuildExtensionsPath
  }
} else {
  $uapRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\Platforms\UAP'
  $sdkPath = Join-Path $uapRoot $Contract.TargetVersion
  if (-not (Test-Path -LiteralPath (Join-Path $sdkPath 'Platform.xml') -PathType Leaf)) {
    throw "Required UAP SDK $($Contract.TargetVersion) is not installed at $sdkPath. Do not substitute a different SDK silently."
  }
  & $buildMsbuild $Contract.Project /restore /nologo /v:minimal /m:1 `
    /p:Configuration=$Configuration /p:Platform=$Architecture `
    /p:TargetPlatformVersion=$($Contract.TargetVersion) `
    /p:TargetPlatformMinVersion=$($Contract.ExpectedMinimum) `
    /p:UwpPackageVersion=5.4.4 `
    /p:AppxPackageSigningEnabled=false
  Assert-NativeExitCode 'MSBuild restore (UWP)'
}

$packageDirectory = Join-Path $OutputDirectory 'packages'
New-Item -ItemType Directory -Path $packageDirectory -Force | Out-Null
$buildArguments = @(
  $Contract.Project, '/t:Rebuild', '/nologo', '/v:minimal', '/m:1',
  "/p:Configuration=$Configuration", "/p:Platform=$Architecture",
  '/p:AppxPackageSigningEnabled=false', '/p:GenerateAppxPackageOnBuild=true',
  '/p:AppxBundle=Never', '/p:UapAppxPackageBuildMode=CI',
  "/p:AppxPackageDir=$packageDirectory"
)
if ($Runtime -eq 'WP81') {
  $buildArguments += '/p:VisualStudioVersion=14.0'
} else {
  $buildArguments += "/p:TargetPlatformVersion=$($Contract.TargetVersion)"
  $buildArguments += "/p:TargetPlatformMinVersion=$($Contract.ExpectedMinimum)"
  $buildArguments += "/p:UwpPackageVersion=5.4.4"
  $sdkProject = Join-Path $RepositoryRoot 'submodules/MobileCore-SDK/src/Clients/MegaApp.Sdk.Uwp/MegaApp.Sdk.Uwp.csproj'
  & $buildMsbuild $sdkProject /t:Rebuild /nologo /v:minimal /m:1 `
    "/p:Configuration=$Configuration" "/p:Platform=$Architecture" `
    "/p:TargetPlatformVersion=$($Contract.TargetVersion)" `
    "/p:TargetPlatformMinVersion=$($Contract.ExpectedMinimum)" `
    '/p:UwpPackageVersion=5.4.4' '/p:AppxPackageSigningEnabled=false'
  Assert-NativeExitCode "Build UWP SDK $Architecture"
  # Packaging properties must not flow into the referenced SDK library.
  $buildArguments += '/p:BuildProjectReferences=false'
}
& $buildMsbuild @buildArguments
Assert-NativeExitCode "Build $Runtime $Architecture"

if ($Runtime -eq 'UWP' -and @(Get-ChildItem -LiteralPath $packageDirectory -Recurse -File | Where-Object { $_.Extension -ieq '.appx' }).Count -eq 0) {
  # CI package mode writes .appxupload to AppxPackageDir; the installable APPX
  # and dependency APPX files remain under the project's AppPackages directory.
  $candidateRoots = @(
    (Join-Path $Contract.ProjectDirectory 'AppPackages'),
    (Join-Path $Contract.ProjectDirectory "bin\$Architecture\$Configuration\Upload")
  )
  foreach ($root in $candidateRoots) {
    if (-not (Test-Path -LiteralPath $root -PathType Container)) { continue }
    Get-ChildItem -LiteralPath $root -Recurse -File |
      Where-Object { $_.Extension -ieq '.appx' } |
      ForEach-Object {
        $destination = Join-Path $packageDirectory $_.Name
        if (-not (Test-Path -LiteralPath $destination)) {
          Copy-Item -LiteralPath $_.FullName -Destination $destination -Force
        }
      }
  }
}
$packages = @(Get-ChildItem -LiteralPath $packageDirectory -Recurse -File |
  Where-Object { $_.Extension -ieq '.appx' } | Sort-Object Name)
if ($packages.Count -eq 0) { throw 'Build completed without producing any APPX packages' }
$main = @($packages | Where-Object {
  try {
    $manifest = Get-AppxManifestXml -Path $_.FullName
    $identities = @($manifest.GetElementsByTagName('Identity'))
    return $identities.Count -eq 1 -and
      ([string]$identities[0].GetAttribute('Name')) -ieq $Contract.Identity
  } catch {
    return $false
  }
})
if ($main.Count -ne 1) { throw "Expected one main APPX for $($Contract.Identity) $Architecture, found $($main.Count)" }
$records = @()
$mainRecord = Assert-AppxPackage -Contract $Contract -Path $main[0].FullName -Architecture $Architecture -IsMain -RequireUnsigned
$records += $mainRecord
foreach ($package in $packages) {
  if ($package.FullName -ne $main[0].FullName) {
    $records += Assert-AppxPackage -Contract $Contract -Path $package.FullName -Architecture $Architecture -RequireUnsigned
  }
}
$dependencyResult = Assert-AssetsDependencies -Contract $Contract -Architecture $Architecture -Packages @(
  $packages | ForEach-Object {
    [pscustomobject]@{ path = $_.FullName; name = $_.Name; main = ($_.FullName -eq $main[0].FullName) }
  }
)
$dependencyRecords = @($dependencyResult.records)
$requiredDependencyPatterns = @($dependencyResult.requiredPatterns)
$satisfiedDependencies = @($dependencyResult.satisfiedDependencies)
$platformFrameworkDependencies = @($dependencyResult.platformFrameworkDependencies)

$unsafe = @(Get-ChildItem -LiteralPath $OutputDirectory -Recurse -File |
  Where-Object { $_.Extension -in @('.pfx', '.pvk', '.cer', '.pem') })
if ($unsafe.Count -gt 0) { throw "Signing material must not be uploaded by CI: $($unsafe.Name -join ', ')" }
$verification = [ordered]@{
  schemaVersion = 1
  status = 'passed'
  runtime = $Runtime
  architecture = $Architecture
  configuration = $Configuration
  generatedAtUtc = [DateTime]::UtcNow.ToString('o')
  sourceCommit = $env:GITHUB_SHA
  runner = [ordered]@{
    name = $env:RUNNER_NAME
    labels = @($env:RUNNER_LABELS -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    hosted = (@($env:RUNNER_LABELS -split ',' | Where-Object { $_.Trim() -ieq 'GitHub Actions' }).Count -gt 0)
  }
  project = $Contract.ProjectRelative
  identity = $Contract.Identity
  publisher = $Contract.Publisher
  version = $Contract.Version
  minimumSystem = $Contract.ExpectedMinimum
  targetSdk = $Contract.TargetVersion
  msbuild = $buildMsbuild
  restoreMsbuild = $restoreMsbuild
  nuget = $nuget
  dependencyPatternsVerified = @($requiredDependencyPatterns | Sort-Object -Unique)
  satisfiedDependencies = $satisfiedDependencies
  platformFrameworkDependencies = $platformFrameworkDependencies
  packages = $records
  dependencies = $dependencyRecords
  unsigned = $true
  deviceValidation = 'not-run'
}
$verificationPath = Join-Path $OutputDirectory 'verification.json'
[IO.File]::WriteAllText($verificationPath, ($verification | ConvertTo-Json -Depth 10), [Text.UTF8Encoding]::new($false))
$checksumLines = @($packages | Sort-Object Name | ForEach-Object {
  "$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)"
})
[IO.File]::WriteAllLines((Join-Path $packageDirectory 'SHA256SUMS.txt'), $checksumLines, [Text.UTF8Encoding]::new($false))
$dependencyMessage = if ($Runtime -eq 'UWP') { 'platform frameworks declared' } else { 'dependencies present' }
Write-Host "Verified $Runtime $Architecture $($Contract.Identity) $($Contract.Version): $($packages.Count) APPX, unsigned, $dependencyMessage."
$packages | ForEach-Object { Write-Host "APPX: $($_.Name) $((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash)" }
