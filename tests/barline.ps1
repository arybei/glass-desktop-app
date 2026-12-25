# Does the song text in the bar change with the song? Prints lengths and widths only.
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type 'using System;using System.Runtime.InteropServices;public class F{[DllImport("user32",CharSet=CharSet.Unicode)]public static extern IntPtr FindWindowEx(IntPtr p,IntPtr a,IntPtr c,string n);public static IntPtr Bar(){return FindWindowEx(IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,"Top bar");}}'
$A = [Windows.Automation.AutomationElement]; $b = $A::FromHandle([F]::Bar())
$k = $b.FindAll('Descendants', (New-Object Windows.Automation.PropertyCondition($A::ControlTypeProperty, [Windows.Automation.ControlType]::Button))) | ? { $_.Current.Name -like 'Now playing*' } | select -First 1
if (!$k) { 'no song in the bar'; exit }; $last = ''; $changes = 0; $tx = New-Object Windows.Automation.PropertyCondition($A::ControlTypeProperty, [Windows.Automation.ControlType]::Text)
1..40 | % { $e = $k.FindFirst('Descendants', $tx); $t = $e.Current.Name; if ($t -ne $last) { $changes++; "change $changes, length $($t.Length), is title $($k.Current.Name.Contains($t)), width $([int]$k.Current.BoundingRectangle.Width)"; $last = $t }; Start-Sleep -Milliseconds 500 }
