# Live check through UI Automation (no mouse or keyboard input). Screenshots cover only our own windows.
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Windows.Forms
Add-Type 'using System;using System.Runtime.InteropServices;public class L{[StructLayout(LayoutKind.Sequential)]public struct R{public int l,t,r,b;}[DllImport("user32")]public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr v);[DllImport("user32")]public static extern IntPtr GetForegroundWindow();[DllImport("user32")]public static extern int GetWindowThreadProcessId(IntPtr h,out int p);[DllImport("user32")]public static extern bool SystemParametersInfo(int a,int b,out R r,int c);}'
[void][L]::SetThreadDpiAwarenessContext([IntPtr](-4))
$p=(Get-Process GlassDesktop).Id; $A=[System.Windows.Automation.AutomationElement]
function Windows-Of { $c=New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty,$p); $A::RootElement.FindAll('Children',$c) }
function Names { foreach($w in (Windows-Of)){ $r=$w.Current.BoundingRectangle; "window '$($w.Current.Name)' $($r.X),$($r.Y) $($r.Width)x$($r.Height)" } }
function Button($rx){ $c=New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty,[System.Windows.Automation.ControlType]::Button); foreach($w in (Windows-Of)){ foreach($b in $w.FindAll('Descendants',$c)){ if($b.Current.Name -match $rx -and $b.Current.BoundingRectangle.Y -lt 40){ return $b } } } }
function Fg { $q=0; [void][L]::GetWindowThreadProcessId([L]::GetForegroundWindow(),[ref]$q); $q -eq $p }
$r=New-Object L+R; [void][L]::SystemParametersInfo(48,0,[ref]$r,0); "work area $($r.l),$($r.t),$($r.r),$($r.b)"
Names
$s=Button 'search'; $n=Button 'volume|network|status|quick'
"search button: $($s.Current.Name) / status button found: $([bool]$n)"
$inv=[System.Windows.Automation.InvokePattern]::Pattern
$n.GetCurrentPattern($inv).Invoke(); Start-Sleep -Milliseconds 900
"panel has focus: $(Fg)"; & "$PSScriptRoot\shot.ps1" -X 2110 -Y 44 -W 440 -H 480 -Out "$PSScriptRoot\..\bin\live-panel.png"
$n.GetCurrentPattern($inv).Invoke(); Start-Sleep -Milliseconds 600
$s.GetCurrentPattern($inv).Invoke(); Start-Sleep -Milliseconds 700
"search has focus: $(Fg); focused element: $($A::FocusedElement.Current.ControlType.ProgrammaticName)"
if(Fg){ $A::FocusedElement.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('fl st'); Start-Sleep -Milliseconds 150
& "$PSScriptRoot\shot.ps1" -X 870 -Y 280 -W 820 -H 130 -Out "$PSScriptRoot\..\bin\live-search.png" }
$s.GetCurrentPattern($inv).Invoke(); Start-Sleep -Milliseconds 500; "after closing, still ours: $(Fg)"
