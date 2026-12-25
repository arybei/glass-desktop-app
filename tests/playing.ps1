# Is the game in front? Ends with 0 when it has not been for 20 s, or 1 after -Max seconds.
param([int]$Max=0)
Add-Type 'using System;using System.Runtime.InteropServices;public class G{[DllImport("user32")]public static extern IntPtr GetForegroundWindow();[DllImport("user32")]public static extern int GetWindowThreadProcessId(IntPtr h,out int p);}'
$t=Get-Date;$free=0
do{ $p=0;[void][G]::GetWindowThreadProcessId([G]::GetForegroundWindow(),[ref]$p); if((Get-Process -Id $p -ea 0).Name -like 'Roblox*'){$free=0}else{$free++}; if($free -ge 20){"not playing";exit 0}; if($Max -eq 0 -and ((Get-Date)-$t).TotalSeconds -gt 25){"playing";exit 1}; sleep 1 }while($Max -eq 0 -or ((Get-Date)-$t).TotalSeconds -lt $Max)
"still playing"; exit 1
