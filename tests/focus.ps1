. { $src=Get-Content "$PSScriptRoot\live.ps1" -Raw; Invoke-Expression ($src.Substring(0,$src.IndexOf('$r=New-Object'))) }
function Who { $q=0; $h=[L]::GetForegroundWindow(); [void][L]::GetWindowThreadProcessId($h,[ref]$q); "$((Get-Process -Id $q).Name) $h" }
$s=Button 'search'; $n=Button 'volume|network|status|quick'; $inv=[System.Windows.Automation.InvokePattern]::Pattern
"start: $(Who)"
foreach($b in $n,$s){ $b.GetCurrentPattern($inv).Invoke(); Start-Sleep -Milliseconds 800; "open: $(Who)"; $b.GetCurrentPattern($inv).Invoke(); Start-Sleep -Milliseconds 800; "closed: $(Who)" }
