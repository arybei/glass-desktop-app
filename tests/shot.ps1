# Captures one screen rectangle (physical pixels) to a PNG. Keep the rectangle tight: the rest of the screen is private.
param([int]$X,[int]$Y,[int]$W,[int]$H,[string]$Out)
Add-Type -AssemblyName System.Drawing
Add-Type 'using System;using System.Runtime.InteropServices;public class Dpi{[DllImport("user32")]public static extern bool SetProcessDpiAwarenessContext(IntPtr v);[DllImport("user32")]public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr v);}'
[void][Dpi]::SetThreadDpiAwarenessContext([IntPtr](-4))
$b=New-Object System.Drawing.Bitmap $W,$H; $g=[System.Drawing.Graphics]::FromImage($b); $g.CopyFromScreen($X,$Y,0,0,$b.Size); $b.Save($Out)
