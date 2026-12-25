# The first texts of each top bar (app name and prices only), left to right.
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$c = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, 'Top bar')
Add-Type 'using System;using System.Runtime.InteropServices;public class F{[DllImport("user32",CharSet=CharSet.Unicode)]public static extern IntPtr FindWindowEx(IntPtr p,IntPtr a,IntPtr c,string n);public static IntPtr Next(IntPtr a){return FindWindowEx(IntPtr.Zero,a,IntPtr.Zero,"Top bar");}}'
$h = [IntPtr]::Zero
while (($h = [F]::Next($h)) -ne [IntPtr]::Zero) {
  $b = [Windows.Automation.AutomationElement]::FromHandle($h)
  $t = $b.FindAll('Descendants', (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Text)))
  $l = @($t | Sort-Object { $_.Current.BoundingRectangle.X } | Select-Object -First 4 | ForEach-Object { '{0:N0}: {1}' -f $_.Current.BoundingRectangle.X, $(if ($_.Current.Name.Length -gt 16) { '(long text)' } else { $_.Current.Name }) })
  "bar at $($b.Current.BoundingRectangle.X): " + ($l -join ' | ')
}
