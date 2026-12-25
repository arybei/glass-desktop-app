# Opens Spotify's lyrics view, says how its lines look to a screen reader (lengths and classes, never the words), and closes it again.
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type 'using System;using System.Runtime.InteropServices;public class F{[DllImport("user32")]public static extern IntPtr GetForegroundWindow();[DllImport("user32")]public static extern bool IsIconic(IntPtr h);}'
$A = [Windows.Automation.AutomationElement]; $TP = [Windows.Automation.TogglePattern]::Pattern
$p = Get-Process Spotify | ? { $_.MainWindowHandle -ne 0 } | select -First 1; $w = $A::FromHandle($p.MainWindowHandle); "minimized $([F]::IsIconic($p.MainWindowHandle))"
$b = $w.FindAll('Descendants', (New-Object Windows.Automation.PropertyCondition($A::NameProperty, 'Lyrics'))) | ? { $o = $null; $_.TryGetCurrentPattern($TP, [ref]$o) } | select -First 1
if (!$b) { 'no button'; exit }; $t = $b.GetCurrentPattern($TP); $was = $t.Current.ToggleState; $fg = [F]::GetForegroundWindow(); "was $was"
try {
  if ($was -eq 'Off') { $t.Toggle() }; Start-Sleep -Milliseconds 2500; "now $($t.Current.ToggleState), front changed $($fg -ne [F]::GetForegroundWindow())"
  function Look { $w.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | ? { $_.Current.ClassName -match 'yric' } }
  $s = [Diagnostics.Stopwatch]::StartNew(); $l = @(Look); "by class: $($l.Count) in $($s.ElapsedMilliseconds) ms"
  $l | group { "$($_.Current.ControlType.ProgrammaticName) $($_.Current.ClassName)" } | select -First 12 | % { "$($_.Count) x $($_.Name.Substring(0,[Math]::Min(230,$_.Name.Length))) len=$(($_.Group | select -First 5 | % { $_.Current.Name.Length }) -join ',')" }
  $doc = $w.FindAll('Descendants', (New-Object Windows.Automation.PropertyCondition($A::ControlTypeProperty, [Windows.Automation.ControlType]::Text))); "texts $($doc.Count)"
  $doc | group { $_.Current.ClassName } | sort Count -desc | select -First 6 | % { "text class [$($_.Name)] $($_.Count)" }
  foreach ($i in 1..4) { Start-Sleep -Milliseconds 1500; $n = @(Look | group { $_.Current.ClassName } | % { "$($_.Count):$($_.Name.Length)" }); "t$i $($n -join ' ')" }
} finally { if ($was -eq 'Off' -and $t.Current.ToggleState -eq 'On') { $t.Toggle(); Start-Sleep -Milliseconds 400 }; "left $($t.Current.ToggleState)" }
