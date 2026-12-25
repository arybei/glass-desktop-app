# Builds ..\bin\GlassFiles.exe, the file finder. The target folder is short on purpose: the linker cannot handle long paths.
$ErrorActionPreference = 'Stop'
$env:CARGO_TARGET_DIR = Join-Path $env:TEMP 'glassfiles'
Push-Location $PSScriptRoot
try { & "$env:USERPROFILE\.cargo\bin\cargo.exe" build --release --offline --quiet; if ($LASTEXITCODE) { exit $LASTEXITCODE } } finally { Pop-Location }
Copy-Item "$env:CARGO_TARGET_DIR\release\GlassFiles.exe" (Join-Path $PSScriptRoot '..\bin\GlassFiles.exe') -Force
'built bin\GlassFiles.exe'
