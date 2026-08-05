$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$family = (Get-AppxPackage LumiaLightroom).PackageFamilyName
# clear crash log for clean signal
$crash = Join-Path $env:LOCALAPPDATA "Packages\$family\LocalState\crash.log"
if (Test-Path $crash) { Remove-Item $crash -Force }

# bring app up
$aumid = "$family!App"
$shell = New-Object -ComObject Shell.Application
$folder = $shell.NameSpace('shell:AppsFolder')
$item = $folder.Items() | Where-Object { $_.Path -eq $aumid }
if ($item) { $item.InvokeVerb() }
Start-Sleep -Seconds 3

$root = $null
foreach ($w in [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
    [System.Windows.Automation.TreeScope]::Children,
    [System.Windows.Automation.Condition]::TrueCondition)) {
    if ($w.Current.Name -eq 'Lumia Lightroom' -or $w.Current.Name -like '*Lumia Lightroom*') {
        $root = $w
        break
    }
}
if (-not $root) { Write-Host 'window missing'; exit 1 }

# Find first ListItem and invoke/select
$cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::ListItem)
$items = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
Write-Host "ListItems: $($items.Count)"
if ($items.Count -eq 0) { Write-Host 'no photos'; exit 2 }

$first = $items.Item(0)
Write-Host "Clicking: $($first.Current.Name)"

# Prefer InvokePattern; fallback to SelectionItem / click point
$invoked = $false
try {
    if ($first.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]([object]$null))) {
        $p = $first.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
        $p.Invoke()
        $invoked = $true
        Write-Host 'InvokePattern ok'
    }
} catch {
    Write-Host "Invoke failed: $($_.Exception.Message)"
}

if (-not $invoked) {
    try {
        $p = $first.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
        $p.Select()
        # also send Enter
        $first.SetFocus()
        Start-Sleep -Milliseconds 200
        Add-Type -AssemblyName System.Windows.Forms
        [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
        Write-Host 'SelectionItem+Enter'
        $invoked = $true
    } catch {
        Write-Host "Selection failed: $($_.Exception.Message)"
    }
}

if (-not $invoked) {
    $r = $first.Current.BoundingRectangle
    $x = [int]($r.X + $r.Width / 2)
    $y = [int]($r.Y + $r.Height / 2)
    Write-Host "Click coords $x,$y"
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class Mouse {
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int X, int Y);
  [DllImport("user32.dll")] public static extern void mouse_event(int dwFlags, int dx, int dy, int cButtons, int dwExtraInfo);
  public const int LEFTDOWN = 0x02;
  public const int LEFTUP = 0x04;
  public static void Click(int x, int y) {
    SetCursorPos(x,y);
    mouse_event(LEFTDOWN, x, y, 0, 0);
    mouse_event(LEFTUP, x, y, 0, 0);
  }
}
"@
    [Mouse]::Click($x, $y)
    Start-Sleep -Milliseconds 100
    [Mouse]::Click($x, $y) # double-click style
    Write-Host 'Mouse click sent'
}

Start-Sleep -Seconds 3

# Check for crash / editor texts
if (Test-Path $crash) {
    Write-Host '--- CRASH AFTER OPEN ---'
    Get-Content $crash -Tail 40
    exit 3
} else {
    Write-Host 'No crash.log after open attempt'
}

# Dump some UI names after click
Write-Host '--- UI after click ---'
$condAll = [System.Windows.Automation.Condition]::TrueCondition
$i = 0
foreach ($el in $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condAll)) {
    $n = $el.Current.Name
    if ([string]::IsNullOrWhiteSpace($n)) { continue }
    if ($n -match '系统|最小化|关闭|还原|最大化') { continue }
    Write-Host ("{0}: {1}" -f $el.Current.ControlType.ProgrammaticName, $n)
    $i++
    if ($i -ge 30) { break }
}

Get-Process LumiaLightroom -ErrorAction SilentlyContinue |
    Select-Object Id, Responding, @{N='MB';E={[math]::Round($_.WorkingSet64/1MB,1)}} |
    Format-Table -AutoSize
