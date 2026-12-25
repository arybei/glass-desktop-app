# Runs a test in picture mode and saves every rectangle it announces.
param([string]$Exe,[string]$Args_,[string]$Out)
Add-Type -AssemblyName System.Drawing
Add-Type 'using System;using System.Runtime.InteropServices;public class Dpi{[DllImport("user32")]public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr v);}'
[void][Dpi]::SetThreadDpiAwarenessContext([IntPtr](-4))
$i=New-Object Diagnostics.ProcessStartInfo $Exe,$Args_; $i.UseShellExecute=$false; $i.RedirectStandardOutput=$true; $i.WorkingDirectory=Split-Path $Exe
$p=[Diagnostics.Process]::Start($i); $n=0
while($null -ne ($l=$p.StandardOutput.ReadLine())){ if($l -match '^RECT (-?\d+) (-?\d+) (\d+) (\d+)'){ Start-Sleep -Milliseconds 300; $b=New-Object Drawing.Bitmap ([int]$matches[3]),([int]$matches[4]); [Drawing.Graphics]::FromImage($b).CopyFromScreen([int]$matches[1],[int]$matches[2],0,0,$b.Size); $b.Save("$Out$n.png"); $n++ } elseif($l -match 'FAIL|timeout|xcep'){ $l } }
"$n pictures"
