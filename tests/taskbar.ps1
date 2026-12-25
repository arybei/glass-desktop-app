param([string]$Exe, [switch]$Start)
Add-Type 'using System;using System.Text;using System.Runtime.InteropServices;public class T{[DllImport("user32",CharSet=CharSet.Unicode)]public static extern IntPtr FindWindow(string c,string n);[DllImport("user32")]public static extern bool IsWindowVisible(IntPtr h);[DllImport("user32")]public static extern bool ShowWindowAsync(IntPtr h,int c);[DllImport("user32")]public static extern void keybd_event(byte k,byte s,uint f,IntPtr e);[DllImport("user32")]public static extern IntPtr GetForegroundWindow();[DllImport("user32")]public static extern int GetWindowThreadProcessId(IntPtr h,out int p);}'
function Bar { [T]::IsWindowVisible([T]::FindWindow('Shell_TrayWnd',$null)) }
function Front { $q=0; [void][T]::GetWindowThreadProcessId([T]::GetForegroundWindow(),[ref]$q); (Get-Process -Id $q).Name }
"before: taskbar visible $(Bar)"
Start-Process $Exe; Start-Sleep 6; "running: visible $(Bar), processes $(@(Get-Process GlassDesktop).Count)"
[void][T]::ShowWindowAsync([T]::FindWindow('Shell_TrayWnd',$null),8); Start-Sleep -Milliseconds 300; "someone shows it: visible $(Bar)"
if($Start){ [T]::keybd_event(0x5B,0,0,[IntPtr]::Zero);[T]::keybd_event(0x5B,0,2,[IntPtr]::Zero); Start-Sleep -Milliseconds 1200; "Windows key: front is $(Front), taskbar visible $(Bar)"
 if((Front) -match 'StartMenu|Search'){ [T]::keybd_event(0x1B,0,0,[IntPtr]::Zero);[T]::keybd_event(0x1B,0,2,[IntPtr]::Zero); Start-Sleep -Milliseconds 600 }; "after Escape: front is $(Front), taskbar visible $(Bar)" }
$main=Get-CimInstance Win32_Process -Filter "Name='GlassDesktop.exe'" | ? { $_.CommandLine -notmatch '--watch' }
Stop-Process -Id $main.ProcessId -Force; Start-Sleep 1; "after hard kill: visible $(Bar), processes $(@(Get-Process GlassDesktop -EA SilentlyContinue).Count)"
Start-Process $Exe; Start-Sleep 5; "again: visible $(Bar)"; & $Exe --quit; Start-Sleep 2; "after quit: visible $(Bar), processes $(@(Get-Process GlassDesktop -EA SilentlyContinue).Count)"
