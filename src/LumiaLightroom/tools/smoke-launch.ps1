$ErrorActionPreference = 'Continue'

$app = Get-AppxPackage -Name LumiaLightroom
if (-not $app) {
    Write-Host 'Package not installed'
    exit 1
}

Write-Host "Name: $($app.Name)"
Write-Host "Full: $($app.PackageFullName)"
Write-Host "Family: $($app.PackageFamilyName)"
Write-Host "Install: $($app.InstallLocation)"

$family = $app.PackageFamilyName
$local = Join-Path $env:LOCALAPPDATA ("Packages\{0}\LocalState" -f $family)
Write-Host "LocalState: $local"
Write-Host "LocalState exists: $(Test-Path $local)"

$aumid = "$family!App"
Write-Host "Launching AUMID: $aumid"

# Preferred: IApplicationActivationManager via shell apps folder
try {
    $shell = New-Object -ComObject Shell.Application
    $folder = $shell.NameSpace('shell:AppsFolder')
    $item = $folder.Items() | Where-Object { $_.Path -eq $aumid }
    if ($item) {
        Write-Host "Found AppsFolder item: $($item.Name)"
        $item.InvokeVerb()
    } else {
        Write-Host 'AppsFolder item not found; trying explorer shell protocol'
        Start-Process explorer.exe -ArgumentList "shell:AppsFolder\$aumid"
    }
} catch {
    Write-Host "Launch COM failed: $($_.Exception.Message)"
    Start-Process explorer.exe -ArgumentList "shell:AppsFolder\$aumid"
}

Start-Sleep -Seconds 6

Write-Host '--- Processes ---'
Get-Process | Where-Object {
    $_.ProcessName -match 'Lumia|ApplicationFrameHost'
} | Select-Object Id, ProcessName, MainWindowTitle, Responding |
    Format-Table -AutoSize | Out-String | Write-Host

Write-Host '--- Package process candidates ---'
Get-CimInstance Win32_Process |
    Where-Object {
        $_.Name -match 'Lumia' -or
        ($_.CommandLine -and $_.CommandLine -match 'LumiaLightroom')
    } |
    Select-Object ProcessId, Name, CommandLine |
    Format-List | Out-String | Write-Host

if (Test-Path $local) {
    Write-Host '--- LocalState files ---'
    Get-ChildItem $local -Force | Format-Table Name, Length, LastWriteTime -AutoSize | Out-String | Write-Host
    $crash = Join-Path $local 'crash.log'
    if (Test-Path $crash) {
        Write-Host '--- crash.log tail ---'
        Get-Content $crash -Tail 50 | Out-String | Write-Host
    } else {
        Write-Host 'No crash.log'
    }
} else {
    Write-Host 'LocalState folder still missing after launch'
}

# Event log: recent AppX deployment / app errors
Write-Host '--- Recent AppX/AppModel errors (last 30m) ---'
try {
    Get-WinEvent -FilterHashtable @{
        LogName = 'Microsoft-Windows-AppModel-Runtime/Admin'
        StartTime = (Get-Date).AddMinutes(-30)
    } -ErrorAction SilentlyContinue |
        Where-Object { $_.Message -match 'Lumia|0x' } |
        Select-Object -First 8 TimeCreated, Id, LevelDisplayName, Message |
        Format-List | Out-String | Write-Host
} catch {
    Write-Host "Event query note: $($_.Exception.Message)"
}
