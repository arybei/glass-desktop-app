$s=Get-Content "$PSScriptRoot\hand.ps1" -Raw; Invoke-Expression ($s.Substring(0,$s.IndexOf('1..4 |')).Replace('"$PSScriptRoot','"'+$PSScriptRoot))
$inv=[System.Windows.Automation.InvokePattern]::Pattern; [K]::Tap(0x5B); Start-Sleep -Milliseconds 500
$w=$A::FromHandle([L]::GetForegroundWindow()); ($w.FindAll('Descendants',[System.Windows.Automation.Condition]::TrueCondition) | ? { $_.Current.Name -match 'ettings' -and $_.Current.Name -notmatch 'Search' } | select -First 1).GetCurrentPattern($inv).Invoke(); Start-Sleep -Milliseconds 900; "front: $(Who)"
$w=$A::FromHandle([L]::GetForegroundWindow()); $r=$w.Current.BoundingRectangle; "$r"
if(Fg){ & "$PSScriptRoot\shot.ps1" -X $r.X -Y $r.Y -W $r.Width -H $r.Height -Out "$PSScriptRoot\..\bin\live-settings.png"; [K]::Tap(0x1B); Start-Sleep -Milliseconds 400; "after escape: $(Who)" }
