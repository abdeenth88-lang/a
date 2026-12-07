# AB Bridges 2024 - builds both add-ins: Revit 2024 and Civil 3D 2024 (close Revit and Civil 3D first).
# Installs the .NET 8 SDK for this user the first time (no admin).
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
$dir = "$env:LOCALAPPDATA\Microsoft\dotnet"
if (-not (Test-Path "$dir\sdk")) {
    Write-Host "Downloading the .NET 8 SDK (about 200 MB)..."
    Invoke-WebRequest "https://dot.net/v1/dotnet-install.ps1" -OutFile "$env:TEMP\dotnet-install.ps1"
    & "$env:TEMP\dotnet-install.ps1" -Channel 8.0 -InstallDir $dir
    [Environment]::SetEnvironmentVariable("PATH", "$dir;" + [Environment]::GetEnvironmentVariable("PATH", "User"), "User")
}
$env:PATH = "$dir;$env:PATH"; $env:DOTNET_ROOT = $dir
$ok = @{}
foreach ($p in @("ABBridgesRevit2024", "ABBridgesCivil2024")) {
    Write-Host ""
    Write-Host "==================== $p ====================" -ForegroundColor Cyan
    Set-Location (Join-Path $PSScriptRoot $p)
    dotnet build -c Release
    $ok[$p] = ($LASTEXITCODE -eq 0)
}
Write-Host ""
foreach ($k in $ok.Keys) { if ($ok[$k]) { Write-Host "$k : OK" -ForegroundColor Green } else { Write-Host "$k : FAILED" -ForegroundColor Red } }
Read-Host "Done - press Enter to close"
