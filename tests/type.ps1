# Types into Start only while our own window has the keyboard, and notes who has it after every letter.
$s=Get-Content "$PSScriptRoot\hand.ps1" -Raw; Invoke-Expression ($s.Substring(0,$s.IndexOf('1..4 |')).Replace('"$PSScriptRoot','"'+$PSScriptRoot))
1..3 | % { [K]::Tap(0x5B); Start-Sleep -Milliseconds 450; $line="open: $(Who)"
 foreach($c in 0x53,0x50,0x4F,0x54){ if(Fg){ [K]::Tap($c); Start-Sleep -Milliseconds 15; $line+=" | $(Who)" } else { $line+=' | STOP' } }
 Start-Sleep -Milliseconds 400; if((Who) -match 'Search'){ $e=$A::FocusedElement; $x=$null; if($e.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern,[ref]$x)){ $line+=" text '$($x.Current.Value)'" }; if(Fg){[K]::Tap(0x1B)}; Start-Sleep -Milliseconds 150; if(Fg){[K]::Tap(0x1B)} }; $line; Start-Sleep -Milliseconds 400 }
