# Who would get the pointer at the bottom edge? Only asks Windows; moves nothing.
Add-Type 'using System;using System.Runtime.InteropServices;public class E{[StructLayout(LayoutKind.Sequential)]public struct P{public int x,y;}[DllImport("user32")]public static extern IntPtr WindowFromPoint(P p);[DllImport("user32")]public static extern int GetWindowThreadProcessId(IntPtr h,out int p);[DllImport("user32")]public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr v);}'
[void][E]::SetThreadDpiAwarenessContext([IntPtr](-4))
foreach($q in @(1280,1439),@(1280,1400),@(1280,1300),@(100,1439)){ $p=New-Object E+P; $p.x=$q[0]; $p.y=$q[1]; $id=0; [void][E]::GetWindowThreadProcessId([E]::WindowFromPoint($p),[ref]$id); "$($q -join ',') -> $((Get-Process -Id $id).Name)" }
