$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

function Get-Descendants($el) {
    $cond = [System.Windows.Automation.Condition]::TrueCondition
    return $el.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Find-ByName($root, $namePart) {
    foreach ($el in Get-Descendants $root) {
        try {
            $n = $el.Current.Name
            if ($n -and $n -like "*$namePart*") { return $el }
        } catch {}
    }
    return $null
}

# Ensure app running
$family = (Get-AppxPackage LumiaLightroom).PackageFamilyName
$aumid = "$family!App"
$shell = New-Object -ComObject Shell.Application
$folder = $shell.NameSpace('shell:AppsFolder')
$item = $folder.Items() | Where-Object { $_.Path -eq $aumid }
if ($item) { $item.InvokeVerb() } else { Start-Process explorer.exe -ArgumentList "shell:AppsFolder\$aumid" }
Start-Sleep -Seconds 4

$root = $null
foreach ($w in [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
    [System.Windows.Automation.TreeScope]::Children,
    [System.Windows.Automation.Condition]::TrueCondition)) {
    if ($w.Current.Name -like '*Lumia*') { $root = $w; break }
}
if (-not $root) {
    Write-Host 'Window not found'
    exit 1
}
Write-Host "Window: $($root.Current.Name)"

# Try click first grid item / import
$import = Find-ByName $root '导入'
if ($import) {
    Write-Host "Found: $($import.Current.Name) ControlType=$($import.Current.ControlType.ProgrammaticName)"
    try {
        $inv = $import.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
        $inv.Invoke()
        Write-Host 'Invoked import button (picker may open)'
    } catch {
        Write-Host "Invoke import failed: $($_.Exception.Message)"
    }
} else {
    Write-Host 'Import button not found by name'
}

# List some automation names for debugging
Write-Host '--- named elements (sample) ---'
$count = 0
foreach ($el in Get-Descendants $root) {
    $n = $el.Current.Name
    if ([string]::IsNullOrWhiteSpace($n)) { continue }
    Write-Host ("[{0}] {1}" -f $el.Current.ControlType.ProgrammaticName, $n)
    $count++
    if ($count -ge 40) { break }
}

Start-Sleep -Seconds 2
$crash = Join-Path $env:LOCALAPPDATA "Packages\$family\LocalState\crash.log"
if (Test-Path $crash) {
    Write-Host '--- crash tail ---'
    Get-Content $crash -Tail 20
} else {
    Write-Host 'No crash.log'
}

Get-Process LumiaLightroom -ErrorAction SilentlyContinue |
    Select-Object Id, Responding, @{N='MB';E={[math]::Round($_.WorkingSet64/1MB,1)}} |
    Format-Table -AutoSize
