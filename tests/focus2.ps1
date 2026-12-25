# Opens panel/search through UI Automation, closes them with an Escape posted only to our own window.
$src=Get-Content "$PSScriptRoot\live.ps1" -Raw; Invoke-Expression ($src.Substring(0,$src.IndexOf('$r=New-Object')))
Add-Type 'using System;using System.Runtime.InteropServices;public class M{[DllImport("user32")]public static extern bool PostMessage(IntPtr h,int m,IntPtr w,IntPtr l);}'
function Who { $q=0; $h=[L]::GetForegroundWindow(); [void][L]::GetWindowThreadProcessId($h,[ref]$q); "$((Get-Process -Id $q).Name)" }
$inv=[System.Windows.Automation.InvokePattern]::Pattern
foreach($rx in 'volume|network|status|quick','search'){ $b=Button $rx; "start $(Who)"; $b.GetCurrentPattern($inv).Invoke(); Start-Sleep -Milliseconds 700; "open $(Who)"
 if(Fg){ [void][M]::PostMessage([L]::GetForegroundWindow(),0x100,[IntPtr]27,[IntPtr]0x10001); [void][M]::PostMessage([L]::GetForegroundWindow(),0x101,[IntPtr]27,[IntPtr]0xC0010001L) }; Start-Sleep -Milliseconds 600; "after escape $(Who)" }
