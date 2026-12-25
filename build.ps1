# Builds bin\<Out>.exe from src\**\*.cs (or the globs given) with the C# compiler that ships with Visual Studio.
# Examples:  .\build.ps1        .\build.ps1 -Out DockTest -Sources src\Core,src\Dock,tests\DockTest.cs
param([string]$Out = 'GlassDesktop', [string[]]$Sources = @('src'), [ValidateSet('winexe','exe')][string]$Target = 'winexe', [switch]$Share, [string]$Resources = '')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$Sources = $Sources | ForEach-Object { $_ -split ',' }
$vs = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"; $found = if (Test-Path $vs) { & $vs -latest -products * -find 'MSBuild\**\Bin\Roslyn\csc.exe' }
$csc = @('C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\Roslyn\csc.exe',
         'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe') + $found | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $csc) { throw 'No C# compiler found. Install Visual Studio or its Build Tools' }
$fx = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$refs = 'mscorlib','System','System.Data','System.Core','System.Drawing','System.Xaml','System.Runtime','System.Runtime.InteropServices.WindowsRuntime','System.Runtime.WindowsRuntime','System.Security','System.Numerics','System.Numerics.Vectors','System.Web.Extensions','System.Threading.Tasks','System.ObjectModel','System.Collections' | ForEach-Object { "/r:$fx\$_.dll" }
$refs += 'PresentationCore','PresentationFramework','WindowsBase','UIAutomationProvider','UIAutomationClient','UIAutomationTypes' | ForEach-Object { "/r:$fx\WPF\$_.dll" }
$refs += '/r:C:\Program Files (x86)\Windows Kits\10\UnionMetadata\10.0.26100.0\Windows.winmd'
$files = foreach ($s in $Sources) { $p = Join-Path $root $s; if (Test-Path $p -PathType Container) { (Get-ChildItem $p -Recurse -Filter *.cs).FullName } else { (Resolve-Path $p).Path } }
$bin = Join-Path $root 'bin'; New-Item -ItemType Directory -Force $bin | Out-Null
$rsp = Join-Path $bin "$Out.rsp"
@('/nologo','/noconfig','/nostdlib+','/langversion:latest','/nullable-','/unsafe+','/optimize+',$(if ($Share) { '/debug-' } else { '/debug:pdbonly' }),'/platform:x64','/nowarn:1701,1702,0067',"/target:$Target","/out:`"$bin\$Out.exe`"","/win32manifest:`"$root\app.manifest`"","/win32icon:`"$root\design\app.ico`"") + ($Resources -split ';' | Where-Object { $_ } | ForEach-Object { "/resource:`"$(Join-Path $root $_)`",$(Split-Path $_ -Leaf)" }) + ($refs | ForEach-Object { $_ -replace '^/r:(.*)$','/r:"$1"' }) + ($files | ForEach-Object { "`"$_`"" }) | Set-Content $rsp -Encoding utf8
& $csc "@$rsp"
if ($LASTEXITCODE) { exit $LASTEXITCODE }
Copy-Item (Join-Path $root 'app.config') "$bin\$Out.exe.config" -Force
if (Test-Path "$root\assets") { Copy-Item "$root\assets" $bin -Recurse -Force }
"built bin\$Out.exe"
