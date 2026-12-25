# Several captures of one rectangle in quick succession, into one tall picture: shows what happens while a window opens.
param([int]$X,[int]$Y,[int]$W,[int]$H,[int]$N=6,[int]$Every=30,[string]$Out,[int]$Key=0x5B)
Add-Type -AssemblyName System.Drawing
Add-Type 'using System;using System.Runtime.InteropServices;public class F{[DllImport("user32")]public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr v);[DllImport("user32")]public static extern void keybd_event(byte k,byte s,uint f,IntPtr e);}'
[void][F]::SetThreadDpiAwarenessContext([IntPtr](-4)); $b=New-Object Drawing.Bitmap $W,($H*$N); $g=[Drawing.Graphics]::FromImage($b)
[F]::keybd_event($Key,0,0,[IntPtr]::Zero);[F]::keybd_event($Key,0,2,[IntPtr]::Zero); $sw=[Diagnostics.Stopwatch]::StartNew(); $t=@()
0..($N-1) | % { while($sw.ElapsedMilliseconds -lt $_*$Every){}; $t+=$sw.ElapsedMilliseconds; $g.CopyFromScreen($X,$Y,0,$_*$H,(New-Object Drawing.Size $W,$H)) }
Start-Sleep -Milliseconds 300; [F]::keybd_event($Key,0,0,[IntPtr]::Zero);[F]::keybd_event($Key,0,2,[IntPtr]::Zero); $b.Save($Out); "frames at $($t -join ', ') ms"
