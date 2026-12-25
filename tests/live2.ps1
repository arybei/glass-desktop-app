param([string]$Exe)
$src=Get-Content "$PSScriptRoot\live.ps1" -Raw; $src=$src -replace '\$p=\(Get-Process GlassDesktop\)\.Id;',''; $src=$src.Substring(0,$src.IndexOf('$r=New-Object'))
Start-Process $Exe; Start-Sleep 6
$p=(Get-CimInstance Win32_Process -Filter "Name='GlassDesktop.exe'" | ? { $_.CommandLine -notmatch '--watch' }).ProcessId; Invoke-Expression $src
Add-Type 'using System;using System.Runtime.InteropServices;public class K{[DllImport("user32")]public static extern void keybd_event(byte k,byte s,uint f,IntPtr e);public static void Tap(byte k){keybd_event(k,0,0,IntPtr.Zero);keybd_event(k,0,2,IntPtr.Zero);}}'
function Who { $q=0; $h=[L]::GetForegroundWindow(); [void][L]::GetWindowThreadProcessId($h,[ref]$q); $n=''; try{ if($q -eq $p){$n=$A::FromHandle($h).Current.Name} }catch{}; "$((Get-Process -Id $q).Name) $n" }
$bin=Join-Path (Split-Path $PSScriptRoot) 'bin'
"start: $(Who)"
[K]::Tap(0x5B); Start-Sleep -Milliseconds 500; "Windows key: $(Who)"
if(Fg){ & "$PSScriptRoot\shot.ps1" -X 880 -Y 500 -W 800 -H 850 -Out "$bin\live-start.png" }
[K]::Tap(0x5B); Start-Sleep -Milliseconds 500; "again: $(Who)"
[K]::Tap(0x5B); Start-Sleep -Milliseconds 400
if(Fg){ foreach($c in 0x53,0x50,0x4F,0x54){ [K]::Tap($c); Start-Sleep -Milliseconds 15 }; Start-Sleep -Milliseconds 600; "typed 'spot' in Start: $(Who), text '$($A::FocusedElement.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value)'"; if(Fg){ [K]::Tap(0x1B); Start-Sleep -Milliseconds 80; [K]::Tap(0x1B) } }
Start-Sleep -Milliseconds 500; "after escape: $(Who)"
& "$PSScriptRoot\shot.ps1" -X 0 -Y 0 -W 2560 -H 40 -Out "$bin\live-bar.png"
Get-Content "$Exe.log" -Tail 4
