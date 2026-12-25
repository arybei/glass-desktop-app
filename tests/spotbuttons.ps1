# Names of the small buttons in the lower strip of Spotify's window. Presses nothing.
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$p = Get-Process Spotify -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (!$p) { 'no window'; exit }
$w = [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle); $r = $w.Current.BoundingRectangle; "window $r"
$k = New-Object Windows.Automation.OrCondition((New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Button)), (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::CheckBox)))
$all = $w.FindAll('Descendants', $k); "buttons $($all.Count)"
$all | Select-Object -Last 22 | ForEach-Object { $c = $_.Current; $n = $c.Name; if ($n.Length -gt 40) { $n = '(long)' }; "$($c.ControlType.ProgrammaticName) [$n] id=[$($c.AutomationId)] class=[$($c.ClassName.Substring(0,[Math]::Min(60,$c.ClassName.Length)))] enabled=$($c.IsEnabled) off=$($c.IsOffscreen) patterns=$(($_.GetSupportedPatterns() | % ProgrammaticName) -join ',')" }
'--- player strip'
$all | Where-Object { $_.Current.BoundingRectangle.Y -gt $r.Bottom - 110 } | Sort-Object { $_.Current.BoundingRectangle.X } | ForEach-Object { $c = $_.Current; $n = $c.Name; if ($n.Length -gt 40) { $n = '(long)' }; $o = $null; $t = if ($_.TryGetCurrentPattern([Windows.Automation.TogglePattern]::Pattern, [ref]$o)) { $o.Current.ToggleState } else { '-' }; "x=$($c.BoundingRectangle.X - $r.X) [$n] class=[$($c.ClassName)] enabled=$($c.IsEnabled) toggle=$t patterns=$(($_.GetSupportedPatterns() | % ProgrammaticName) -join ',')" }
