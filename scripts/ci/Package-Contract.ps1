Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Get-LumaContract {
  param(
    [Parameter(Mandatory = $true)][ValidateSet('WP81', 'UWP')][string]$Runtime,
    [Parameter(Mandatory = $true)][string]$RepositoryRoot
  )
  $projectRelative = if ($Runtime -eq 'WP81') {
    'src/LumiaLightroom/LumiaLightroom.csproj'
  } else {
    'src/LumiaLightroom.Win10M/LumiaLightroom.Win10M.csproj'
  }
  $project = [IO.Path]::GetFullPath((Join-Path $RepositoryRoot $projectRelative))
  if (-not (Test-Path -LiteralPath $project -PathType Leaf)) { throw "Project not found: $project" }
  $projectDirectory = Split-Path -Parent $project
  $manifestPath = Join-Path $projectDirectory 'Package.appxmanifest'
  [xml]$sourceProject = Get-Content -LiteralPath $project -Raw
  [xml]$sourceManifest = Get-Content -LiteralPath $manifestPath -Raw
  $identityNode = @($sourceManifest.GetElementsByTagName('Identity'))
  if ($identityNode.Count -ne 1) { throw "Expected exactly one source Identity in $manifestPath" }
  $identityName = [string]$identityNode[0].GetAttribute('Name')
  $publisher = [string]$identityNode[0].GetAttribute('Publisher')
  $version = [string]$identityNode[0].GetAttribute('Version')
  if ($identityName -notin @('MobileCore.Luma.WP81', 'MobileCore.Luma')) {
    throw "Unexpected package identity '$identityName'"
  }
  $expectedIdentity = if ($Runtime -eq 'WP81') { 'MobileCore.Luma.WP81' } else { 'MobileCore.Luma' }
  if ($identityName -ne $expectedIdentity) { throw "Identity '$identityName' does not match $Runtime contract '$expectedIdentity'" }
  if ($publisher -cne 'CN=MegaApp-UwpProbe-Test') { throw "Unexpected Publisher '$publisher'; expected the MobileCore release certificate subject" }
  if ($version -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw "Invalid package version '$version'" }

  $targetNode = @($sourceProject.GetElementsByTagName('TargetPlatformIdentifier'))
  if ($targetNode.Count -ne 1) { throw "Expected one TargetPlatformIdentifier in $project" }
  $targetIdentifier = ([string]$targetNode[0].InnerText).Trim()
  $targetVersionNode = @($sourceProject.GetElementsByTagName('TargetPlatformVersion'))
  if ($targetVersionNode.Count -ne 1) { throw "Expected one TargetPlatformVersion in $project" }
  $targetVersion = ([string]$targetVersionNode[0].InnerText).Trim()
  if ($Runtime -eq 'WP81') {
    if ($targetIdentifier -ne 'WindowsPhoneApp' -or $targetVersion -ne '8.1') {
      throw "WP81 project must target WindowsPhoneApp 8.1, found $targetIdentifier $targetVersion"
    }
    $phoneIdentity = @($sourceManifest.GetElementsByTagName('PhoneIdentity', 'http://schemas.microsoft.com/appx/2014/phone/manifest'))
    if ($phoneIdentity.Count -ne 1) { throw 'WP81 PhoneIdentity is missing or ambiguous' }
    $productId = [string]$phoneIdentity[0].GetAttribute('PhoneProductId')
    if ($productId -ine 'b7e2a1f3-4c5d-6e7f-8a9b-0c1d2e3f4a5b') {
      throw "Unexpected WP81 PhoneProductId '$productId'"
    }
    $prerequisites = @($sourceManifest.GetElementsByTagName('OSMinVersion'))
    if ($prerequisites.Count -ne 1 -or ([string]$prerequisites[0].InnerText).Trim() -ne '6.3.1') {
      throw 'WP81 OSMinVersion must remain 6.3.1'
    }
  } else {
    if ($targetIdentifier -ne 'UAP') { throw "UWP project must target UAP, found $targetIdentifier" }
    if ($targetVersion -ne '10.0.19041.0') { throw "UWP target SDK must remain 10.0.19041.0, found $targetVersion" }
    if ($sourceProject.Project.PropertyGroup[0].TargetPlatformMinVersion -ne '10.0.10240.0') {
      throw 'UWP project and manifest must both target a minimum of 10.0.10240.0'
    }
    $families = @($sourceManifest.GetElementsByTagName('TargetDeviceFamily'))
    $windowsFamily = @($families | Where-Object { ([string]$_.GetAttribute('Name')) -eq 'Windows.Universal' })
    if ($families.Count -ne 1 -or $windowsFamily.Count -ne 1) {
      throw 'UWP manifest must contain exactly one Windows.Universal TargetDeviceFamily'
    }
    if (([string]$windowsFamily[0].GetAttribute('MinVersion')) -ne '10.0.10240.0') {
      throw 'UWP MinVersion must remain 10.0.10240.0'
    }
  }

  $assemblyNodes = @($sourceProject.GetElementsByTagName('AssemblyName'))
  $assembly = if ($assemblyNodes.Count -gt 0) { ([string]$assemblyNodes[0].InnerText).Trim() } else { [IO.Path]::GetFileNameWithoutExtension($project) }
  $applicationNodes = @($sourceManifest.GetElementsByTagName('Application'))
  if ($applicationNodes.Count -ne 1) { throw 'Expected exactly one Application in source manifest' }
  [pscustomobject]@{
    Runtime = $Runtime
    RepositoryRoot = $RepositoryRoot
    Project = $project
    ProjectRelative = $projectRelative
    ProjectDirectory = $projectDirectory
    ManifestPath = $manifestPath
    SourceManifest = $sourceManifest
    SourceProject = $sourceProject
    Identity = $identityName
    Publisher = $publisher
    Version = $version
    Assembly = $assembly
    ApplicationId = [string]$applicationNodes[0].GetAttribute('Id')
    EntryPoint = [string]$applicationNodes[0].GetAttribute('EntryPoint')
    Executable = [string]$applicationNodes[0].GetAttribute('Executable')
    TargetIdentifier = $targetIdentifier
    TargetVersion = $targetVersion
    TagPrefix = if ($Runtime -eq 'WP81') { 'wp81-v' } else { 'uwp-v' }
    ExpectedMinimum = if ($Runtime -eq 'WP81') { '6.3.1' } else { '10.0.10240.0' }
  }
}

function Get-AppxManifestXml {
  param([Parameter(Mandatory = $true)][string]$Path)
  $zip = [IO.Compression.ZipFile]::OpenRead($Path)
  try {
    $entry = $zip.GetEntry('AppxManifest.xml')
    if (-not $entry) { throw "APPX has no AppxManifest.xml: $Path" }
    $reader = [IO.StreamReader]::new($entry.Open())
    try { return [xml]$reader.ReadToEnd() } finally { $reader.Dispose() }
  } finally { $zip.Dispose() }
}

function Get-ZipEntryPeMachine {
  param(
    [Parameter(Mandatory = $true)]$Zip,
    [Parameter(Mandatory = $true)][string]$EntryName,
    [Parameter(Mandatory = $true)][ValidateSet('ARM', 'x86')][string]$Architecture
  )
  $entry = $Zip.GetEntry($EntryName)
  if (-not $entry) { throw "Required native runtime entry missing from APPX: $EntryName" }
  $stream = $entry.Open()
  $memory = [IO.MemoryStream]::new()
  try {
    $stream.CopyTo($memory)
  } finally { $stream.Dispose() }
  try {
    $memory.Position = 0
    $header = New-Object byte[] 64
    $read = 0
    while ($read -lt $header.Length) {
      $count = $memory.Read($header, $read, $header.Length - $read)
      if ($count -eq 0) { throw "Truncated PE header: $EntryName" }
      $read += $count
    }
    $peOffset = [BitConverter]::ToInt32($header, 60)
    if ($peOffset -lt 0 -or $peOffset -gt $entry.Length - 6) { throw "Invalid PE header offset: $EntryName" }
    $memory.Position = $peOffset
    $peHeader = New-Object byte[] 6
    if ($memory.Read($peHeader, 0, $peHeader.Length) -ne 6) { throw "Truncated PE signature: $EntryName" }
  } finally { $memory.Dispose() }
  if ([Text.Encoding]::ASCII.GetString($peHeader, 0, 4) -ne "PE`0`0") { throw "Native runtime is not PE: $EntryName" }
  $machine = [BitConverter]::ToUInt16($peHeader, 4)
  $allowedMachines = if ($Architecture -eq 'x86') { @(0x014c) } else { @(0x01c0, 0x01c4) }
  if ($machine -notin $allowedMachines) {
    throw "Native runtime $EntryName has PE machine 0x$($machine.ToString('X4')), incompatible with $Architecture"
  }
  return $machine
}

function Assert-AppxPackage {
  param(
    [Parameter(Mandatory = $true)]$Contract,
    [Parameter(Mandatory = $true)][string]$Path,
    [Parameter(Mandatory = $true)][ValidateSet('ARM', 'x86')][string]$Architecture,
    [switch]$IsMain,
    [switch]$RequireUnsigned
  )
  if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "APPX not found: $Path" }
  if ([IO.Path]::GetExtension($Path) -ine '.appx') { throw "Not an APPX: $Path" }
  $zip = [IO.Compression.ZipFile]::OpenRead($Path)
  try {
    $manifestEntry = $zip.GetEntry('AppxManifest.xml')
    if (-not $manifestEntry) { throw "APPX has no AppxManifest.xml: $Path" }
    $reader = [IO.StreamReader]::new($manifestEntry.Open())
    try { [xml]$manifest = $reader.ReadToEnd() } finally { $reader.Dispose() }
    $identityNodes = @($manifest.GetElementsByTagName('Identity'))
    if ($identityNodes.Count -ne 1) { throw "Packaged Identity count is not one: $Path" }
    $identity = $identityNodes[0]
    $packageArchitecture = [string]$identity.GetAttribute('ProcessorArchitecture')
    if ($packageArchitecture -ne $Architecture) {
      throw "Package architecture '$packageArchitecture' does not match expected '$Architecture': $Path"
    }
    if ($IsMain -and $RequireUnsigned -and $zip.GetEntry('AppxSignature.p7x')) {
      throw "CI produced a signed APPX; unsigned builds are required: $Path"
    }
    if ($IsMain) {
      if (([string]$identity.GetAttribute('Name')) -ne $Contract.Identity) {
        throw "Package identity mismatch: $Path"
      }
      if (([string]$identity.GetAttribute('Publisher')) -cne $Contract.Publisher) {
        throw "Package Publisher mismatch: $Path"
      }
      if (([string]$identity.GetAttribute('Version')) -ne $Contract.Version) {
        throw "Package version does not match source manifest: $Path"
      }
      $applications = @($manifest.GetElementsByTagName('Application'))
      if ($applications.Count -ne 1) {
        throw "Expected one packaged Application: $Path"
      }
      if (([string]$applications[0].GetAttribute('Id')) -ne $Contract.ApplicationId -or
          ([string]$applications[0].GetAttribute('EntryPoint')) -ne $Contract.EntryPoint) {
        throw "Packaged Application Id or EntryPoint changed: $Path"
      }
      if ($Contract.Runtime -eq 'WP81') {
        $phoneIdentity = @($manifest.GetElementsByTagName('PhoneIdentity', 'http://schemas.microsoft.com/appx/2014/phone/manifest'))
        $minimums = @($manifest.GetElementsByTagName('OSMinVersion'))
        if ($phoneIdentity.Count -ne 1 -or $minimums.Count -ne 1 -or
            ([string]$minimums[0].InnerText).Trim() -ne '6.3.1') {
          throw "WP81 PhoneIdentity or OSMinVersion missing/changed: $Path"
        }
        $phoneProductId = [string]$phoneIdentity[0].GetAttribute('PhoneProductId')
        if ($phoneProductId -ine 'b7e2a1f3-4c5d-6e7f-8a9b-0c1d2e3f4a5b') {
          throw "Packaged PhoneProductId changed: $Path"
        }
      } else {
        $families = @($manifest.GetElementsByTagName('TargetDeviceFamily') |
          Where-Object { ([string]$_.GetAttribute('Name')) -eq 'Windows.Universal' })
        if ($families.Count -ne 1 -or ([string]$families[0].GetAttribute('MinVersion')) -ne '10.0.10240.0') {
          throw "Packaged UWP minimum system must remain 10.0.10240.0: $Path"
        }
      }
      $nativeEntries = @('Microsoft.Graphics.Canvas.dll')
      if ($Contract.Runtime -eq 'WP81') {
        $nativeEntries += @('msvcp120_app.dll', 'msvcr120_app.dll', 'vccorlib120_app.dll', 'vcomp120_app.dll')
      }
      foreach ($nativeEntry in $nativeEntries) {
        [void](Get-ZipEntryPeMachine -Zip $zip -EntryName $nativeEntry -Architecture $Architecture)
      }
      if ($Contract.Runtime -eq 'UWP') {
        [void](Get-ZipEntryPeMachine -Zip $zip -EntryName "$($Contract.Assembly).dll" -Architecture $Architecture)
        if (-not $zip.GetEntry('resources.pri')) { throw "Missing application resources: $Path" }
        $packageDependencies = @($manifest.GetElementsByTagName('PackageDependency') |
          ForEach-Object { ([string]$_.GetAttribute('Name')) })
        foreach ($requiredNativeRuntime in @('Microsoft.NET.Native.Framework.1.7', 'Microsoft.NET.Native.Runtime.1.7', 'Microsoft.VCLibs.140.00')) {
          if ($packageDependencies -inotcontains $requiredNativeRuntime) {
            throw "UWP Release APPX is missing .NET Native dependency '$requiredNativeRuntime': $Path"
          }
        }
      }
      $expectedExecutable = $Contract.Executable.Replace('$targetnametoken$', $Contract.Assembly)
      if (-not $zip.GetEntry($expectedExecutable)) { throw "Packaged executable missing: $expectedExecutable" }
      [void](Get-ZipEntryPeMachine -Zip $zip -EntryName $expectedExecutable -Architecture $Architecture)
    }
  } finally { $zip.Dispose() }
  $hash = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
  [pscustomobject]@{
    file = [IO.Path]::GetFileName($Path)
    sha256 = $hash
    architecture = $packageArchitecture
    identity = [string]$identity.GetAttribute('Name')
    publisher = [string]$identity.GetAttribute('Publisher')
    version = [string]$identity.GetAttribute('Version')
    main = [bool]$IsMain
  }
}

function Assert-AssetsDependencies {
  param(
    [Parameter(Mandatory = $true)]$Contract,
    [Parameter(Mandatory = $true)][ValidateSet('ARM', 'x86')][string]$Architecture,
    [Parameter(Mandatory = $true)]$Packages
  )
  $assetsPath = Join-Path $Contract.ProjectDirectory "obj/$Architecture/Release/project.assets.json"
  if (-not (Test-Path -LiteralPath $assetsPath -PathType Leaf)) {
    $assetsPath = Join-Path $Contract.ProjectDirectory 'obj/project.assets.json'
  }
  if (-not (Test-Path -LiteralPath $assetsPath -PathType Leaf)) { throw "NuGet assets file not found: $assetsPath" }
  $assets = Get-Content -LiteralPath $assetsPath -Raw | ConvertFrom-Json
  $libraries = @($assets.libraries.PSObject.Properties | ForEach-Object { $_.Name })
  $expectedLibrary = if ($Contract.Runtime -eq 'WP81') { 'Win2D.win81/1.21.0' } else { 'Win2D.uwp/1.20.0' }
  if ($libraries -inotcontains $expectedLibrary) { throw "Restored assets do not contain $expectedLibrary" }
  if ($Contract.Runtime -eq 'UWP') {
    if ($assets.targets.PSObject.Properties.Name -notcontains 'UAP,Version=v10.0.10240' -or
        $libraries -inotcontains 'Microsoft.Net.Native.Compiler/1.7.1') {
      throw 'UWP restore must use the 10240 target and .NET Native Compiler 1.7.1'
    }
    if ($libraries -inotcontains 'Microsoft.NETCore.UniversalWindowsPlatform/5.4.4') {
      throw 'Restored assets do not contain Microsoft.NETCore.UniversalWindowsPlatform/5.4.4'
    }
  }
  $targets = @($assets.targets.PSObject.Properties | ForEach-Object { $_.Name })
  if ($targets.Count -eq 0) { throw 'NuGet assets contain no target frameworks' }
  $requiredDependencyPatterns = [Collections.Generic.List[string]]::new()
  $runtimeLibraries = @($libraries | Where-Object { $_ -match '^Microsoft\.VCLibs(?:\.Resources)?/' })
  foreach ($library in $runtimeLibraries) {
    if ($library -notmatch '^Microsoft\.VCLibs(?:\.Resources)?/([0-9][0-9A-Za-z.\-]*)$') {
      throw "Unexpected VCLibs library key '$library'"
    }
    if ($Contract.Runtime -ne 'UWP') { $requiredDependencyPatterns.Add("Microsoft.VCLibs*_$Architecture.appx") }
  }
  $dependencyRecords = @()
  foreach ($package in $Packages) {
    if ($package.main) { continue }
    $record = Assert-AppxPackage -Contract $Contract -Path $package.path -Architecture $Architecture
    $dependencyVersion = [version]::new(0, 0)
    if (-not [version]::TryParse([string]$record.version, [ref]$dependencyVersion)) {
      throw "Dependency APPX has invalid Identity.Version '$($record.version)': $($record.file)"
    }
    $record | Add-Member -NotePropertyName versionValue -NotePropertyValue $dependencyVersion
    $dependencyRecords += $record
  }
  foreach ($pattern in ($requiredDependencyPatterns | Sort-Object -Unique)) {
    $matches = @($Packages | Where-Object { -not $_.main -and $_.name -like $pattern })
    if ($matches.Count -lt 1) { throw "Required dependency APPX pattern '$pattern' did not match any package" }
  }

  # Every framework declared by the produced main manifest must be satisfied by an
  # actual sibling APPX. There is deliberately no implicit OS-framework allowlist.
  $mainPackage = @($Packages | Where-Object { $_.main })
  if ($mainPackage.Count -ne 1) { throw 'Expected exactly one main package for dependency validation' }
  $mainManifest = Get-AppxManifestXml -Path $mainPackage[0].path
  $satisfiedDependencies = @()
  $platformFrameworkDependencies = @()
  foreach ($dependency in @($mainManifest.GetElementsByTagName('PackageDependency'))) {
    $requiredName = [string]$dependency.GetAttribute('Name')
    $requiredPublisher = [string]$dependency.GetAttribute('Publisher')
    $requiredVersionText = [string]$dependency.GetAttribute('MinVersion')
    if ([string]::IsNullOrWhiteSpace($requiredName) -or [string]::IsNullOrWhiteSpace($requiredPublisher)) {
      throw 'Packaged PackageDependency is missing Name or Publisher'
    }
        $requiredVersion = [version]::new(0, 0)
    if (-not [version]::TryParse($requiredVersionText, [ref]$requiredVersion)) {
      throw "Invalid dependency MinVersion '$requiredVersionText' for '$requiredName'"
    }
    if ($requiredName -match '^Microsoft\.(NET\.Native\.(Framework|Runtime)|VCLibs)\.') {
      # .NET Native and VCLibs framework packages are platform components
      # delivered by Windows/Store, not sibling APPX files in this package.
      $platformFrameworkDependencies += [pscustomobject]@{
        name = $requiredName
        publisher = $requiredPublisher
        minimumVersion = $requiredVersionText
        providedBy = 'platform'
      }
      continue
    }
    $matches = @($dependencyRecords | Where-Object {
      $_.identity -ieq $requiredName -and $_.publisher -ieq $requiredPublisher -and $_.versionValue -ge $requiredVersion
    })
    if ($matches.Count -eq 0) {
      throw "PackageDependency '$requiredName' ($requiredPublisher, MinVersion $requiredVersionText) is not satisfied by a produced sibling APPX"
    }
    $satisfiedDependencies += [pscustomobject]@{
      name = $requiredName
      publisher = $requiredPublisher
      minimumVersion = $requiredVersionText
      satisfiedBy = @($matches | ForEach-Object { $_.file })
      versions = @($matches | ForEach-Object { $_.version })
    }
  }
  return [pscustomobject]@{
    records = $dependencyRecords
    requiredPatterns = @($requiredDependencyPatterns | Sort-Object -Unique)
    satisfiedDependencies = $satisfiedDependencies
    platformFrameworkDependencies = $platformFrameworkDependencies
  }
}

function Get-TagVersion {
  param(
    [Parameter(Mandatory = $true)]$Contract,
    [Parameter(Mandatory = $true)][string]$Tag
  )
  $prefix = [regex]::Escape($Contract.TagPrefix)
  if ($Tag -notmatch "^$prefix(\d+\.\d+\.\d+\.\d+)(?:-([0-9A-Za-z][0-9A-Za-z.-]*))?$") {
    throw "Tag '$Tag' must use $($Contract.TagPrefix)<package-version> with an optional prerelease suffix"
  }
  $version = $Matches[1]
  if ($version -ne $Contract.Version) {
    throw "Tag version '$version' does not match source manifest version '$($Contract.Version)'"
  }
  [pscustomobject]@{ Version = $version; Prerelease = -not [string]::IsNullOrEmpty($Matches[2]) }
}
