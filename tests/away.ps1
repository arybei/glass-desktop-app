# Waits until nobody has touched the PC for 8 s (at most $Max s), then says so.
param([int]$Max=45)
Add-Type 'using System;using System.Runtime.InteropServices;public class L{[StructLayout(LayoutKind.Sequential)]public struct I{public uint n,t;}[DllImport("user32")]public static extern bool GetLastInputInfo(ref I i);public static uint Ms(){var i=new I{n=8};GetLastInputInfo(ref i);return unchecked((uint)Environment.TickCount-i.t);}}'
for($k=0;$k -lt $Max;$k++){ if([L]::Ms() -gt 8000){ 'away'; exit 0 }; Start-Sleep 1 }; 'in use'; exit 1
