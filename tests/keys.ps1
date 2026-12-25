# Presses our shortcuts and volume down/up while nobody is at the PC; prints only whether our windows appear.
. "$PSScriptRoot\state.ps1" | Out-Null
Add-Type 'using System;using System.Runtime.InteropServices;public class K{[DllImport("user32")]public static extern void keybd_event(byte v,byte s,uint f,IntPtr e);public static void Tap(params byte[] k){foreach(var x in k)keybd_event(x,0,(uint)(x==0x26||x>=0xAD&&x<=0xAF?1:0),IntPtr.Zero);System.Threading.Thread.Sleep(40);for(int i=k.Length-1;i>=0;i--)keybd_event(k[i],0,(uint)(2|(k[i]==0x26||k[i]>=0xAD&&k[i]<=0xAF?1:0)),IntPtr.Zero);}}'
$ids=[int[]]@((Get-Process GlassDesktop).Id)
function Ours { [W]::All($ids) | ? { $_ -match '^ours' -and $_ -notmatch 'Dock|Top bar|backing|Shell_' } }
'before:'; Ours
[K]::Tap(0x11,0x12,0x56); Start-Sleep -Milliseconds 900; 'clipboard shortcut:'; Ours; [K]::Tap(0x11,0x12,0x56); Start-Sleep -Milliseconds 700; 'closed:'; Ours
[K]::Tap(0x11,0x12,0x26); Start-Sleep -Milliseconds 1200; 'overview shortcut:'; Ours; [K]::Tap(0x11,0x12,0x26); Start-Sleep -Milliseconds 1000; 'closed:'; Ours
if($args[0] -eq 'volume'){ [K]::Tap(0xAE); Start-Sleep -Milliseconds 400; 'volume down:'; Ours; [K]::Tap(0xAF); Start-Sleep -Milliseconds 2300; 'after volume up:'; Ours }
