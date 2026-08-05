$ErrorActionPreference='Continue'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$family=(Get-AppxPackage LumiaLightroom).PackageFamilyName
$crash=Join-Path $env:LOCALAPPDATA "Packages\$family\LocalState\crash.log"
if(Test-Path $crash){Remove-Item $crash -Force}

$shell=New-Object -ComObject Shell.Application
$item=$shell.NameSpace('shell:AppsFolder').Items()|Where-Object{$_.Path -eq "$family!App"}
if($item){$item.InvokeVerb()}
Start-Sleep 4

$root=$null
foreach($w in [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,[System.Windows.Automation.Condition]::TrueCondition)){
 if($w.Current.Name -like '*Lumia Lightroom*'){$root=$w;break}
}
if(-not $root){Write-Host 'window missing';exit 1}

$all=$root.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition)
Write-Host '--- named controls ---'
foreach($el in $all){
 $n=$el.Current.Name
 if($n -and ($n -match '图库|作品|相机|全部|时间|导入|LUMIA')){
   $r=$el.Current.BoundingRectangle
   Write-Host ("{0} '{1}' rect={2},{3},{4},{5}" -f $el.Current.ControlType.ProgrammaticName,$n,[int]$r.X,[int]$r.Y,[int]$r.Width,[int]$r.Height)
 }
}

# find button containing 全部 and invoke (locale mojibake can prevent; use button position / names dump)
$buttons=$root.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Button)))
$target=$null
foreach($b in $buttons){if($b.Current.Name -like '*全部*'){$target=$b;break}}
if($target){
 try{$target.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke();Write-Host 'invoked 全部图片'}catch{Write-Host $_.Exception.Message}
 Start-Sleep 3
}

$lists=$root.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::ListItem)))
Write-Host "List items after switch: $($lists.Count)"
Write-Host "crash exists: $(Test-Path $crash)"
if(Test-Path $crash){Get-Content $crash -Tail 30}
Get-Process LumiaLightroom -ErrorAction SilentlyContinue|Select Id,Responding,@{N='MB';E={[math]::Round($_.WorkingSet64/1MB,1)}}|Format-Table -AutoSize
