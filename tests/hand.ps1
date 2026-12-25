# Start -> search handover, several times, without typing a single character.
$src=Get-Content "$PSScriptRoot\live2.ps1" -Raw; $live=(Get-Content "$PSScriptRoot\live.ps1" -Raw) -replace '\$p=\(Get-Process GlassDesktop\)\.Id;',''; $live=$live.Substring(0,$live.IndexOf('$r=New-Object'))
$p=(Get-CimInstance Win32_Process -Filter "Name='GlassDesktop.exe'" | ? { $_.CommandLine -notmatch '--watch' }).ProcessId; Invoke-Expression $live
$a0=$src.IndexOf("Add-Type"); $a1=$src.IndexOf('$bin='); Invoke-Expression $src.Substring($a0,$a1-$a0)
1..4 | % { [K]::Tap(0x5B); Start-Sleep -Milliseconds 500; $o=Who
 $line="open: $o"; if($o -match 'Start'){ $w=$A::FromHandle([L]::GetForegroundWindow()); $b=$w.FindAll('Descendants',[System.Windows.Automation.Condition]::TrueCondition) | ? { $_.Current.Name -like 'Search*' -and $_.Current.IsControlElement } | select -First 1
  $x=$null; if($b.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern,[ref]$x)){ $x.Invoke() } else { $line+=' (no invoke)' }
  foreach($ms in 40,100,200,400){ Start-Sleep -Milliseconds $ms; $line+=" | $(Who)" } }
 $line; if((Who) -match 'GlassDesktop'){ [K]::Tap(0x1B); Start-Sleep -Milliseconds 400 }; "   closed: $(Who)" }
