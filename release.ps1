# Builds bin\release\GlassDesktop-Setup.exe, the one file for others: installs, and updates copies that are out there.
# Raise the version in src\Core\Version.cs first. Then publish it:
#   gh release create v1.0.0 bin\release\GlassDesktop-Setup.exe --repo arybei/glass-desktop-app --title "Glass Desktop 1.0.0" --notes "What is new"
$ErrorActionPreference = 'Stop'; $root = $PSScriptRoot; $to = Join-Path $root 'bin\release'; New-Item -ItemType Directory -Force "$root\bin\payload", $to | Out-Null
& "$root\build.ps1" -Out GlassDesktop -Share; if (-not (Test-Path "$root\bin\GlassFiles.exe")) { & "$root\files\build.ps1" }
Copy-Item "$root\bin\GlassDesktop.exe", "$root\bin\GlassDesktop.exe.config", "$root\bin\GlassFiles.exe" "$root\bin\payload" -Force
& "$root\build.ps1" -Out GlassDesktop-Setup -Share -Sources 'setup,src\Core\Version.cs' -Resources 'bin\payload\GlassDesktop.exe;bin\payload\GlassDesktop.exe.config;bin\payload\GlassFiles.exe'
Copy-Item "$root\bin\GlassDesktop-Setup.exe" $to -Force; Get-Item "$to\GlassDesktop-Setup.exe" | ForEach-Object { "$($_.Length) bytes, version $($_.VersionInfo.FileVersion)" }
