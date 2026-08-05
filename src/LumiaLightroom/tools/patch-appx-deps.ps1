param(
    [Parameter(Mandatory = $true)][string]$RootManifest,
    [Parameter(Mandatory = $true)][string]$CoreManifest
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path $RootManifest) -or -not (Test-Path $CoreManifest)) {
    Write-Host "Skip patch: missing manifest"
    exit 0
}

[xml]$root = Get-Content -LiteralPath $RootManifest
[xml]$core = Get-Content -LiteralPath $CoreManifest

$nsUri = 'http://schemas.microsoft.com/appx/manifest/foundation/windows10'
$rootNs = New-Object System.Xml.XmlNamespaceManager($root.NameTable)
$rootNs.AddNamespace('m', $nsUri)
$coreNs = New-Object System.Xml.XmlNamespaceManager($core.NameTable)
$coreNs.AddNamespace('m', $nsUri)

$rootDeps = $root.SelectSingleNode('//m:Dependencies', $rootNs)
$coreDeps = $core.SelectSingleNode('//m:Dependencies', $coreNs)
if ($null -eq $rootDeps -or $null -eq $coreDeps) {
    Write-Host "Skip patch: Dependencies node missing"
    exit 0
}

$existing = @{}
foreach ($n in @($rootDeps.ChildNodes)) {
    if ($n.NodeType -ne [System.Xml.XmlNodeType]::Element) { continue }
    if ($n.LocalName -eq 'PackageDependency') {
        $existing[$n.GetAttribute('Name')] = $true
    }
}

$added = 0
foreach ($n in @($coreDeps.ChildNodes)) {
    if ($n.NodeType -ne [System.Xml.XmlNodeType]::Element) { continue }
    if ($n.LocalName -ne 'PackageDependency') { continue }
    $name = $n.GetAttribute('Name')
    if ([string]::IsNullOrEmpty($name) -or $existing.ContainsKey($name)) { continue }
    $imported = $root.ImportNode($n, $true)
    [void]$rootDeps.AppendChild($imported)
    $existing[$name] = $true
    $added++
    Write-Host "Appx deps: added $name"
}

if ($added -gt 0) {
    $root.Save((Resolve-Path -LiteralPath $RootManifest).Path)
    Write-Host "Appx deps: saved $added package dependencies into root AppxManifest"
} else {
    Write-Host "Appx deps: already complete"
}
