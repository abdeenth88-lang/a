# AB Bridges for Revit 2024 - installs the .NET 8 SDK for this user (no admin) and builds the add-in.
# Put this file (and "Run me.bat") inside the ABBridgesRevit2024 folder, close Revit 2024, double-click "Run me.bat".
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
$dir = "$env:LOCALAPPDATA\Microsoft\dotnet"
if (-not (Test-Path "$dir\sdk")) {
    Write-Host "Downloading the .NET 8 SDK (about 200 MB)..."
    Invoke-WebRequest "https://dot.net/v1/dotnet-install.ps1" -OutFile "$env:TEMP\dotnet-install.ps1"
    & "$env:TEMP\dotnet-install.ps1" -Channel 8.0 -InstallDir $dir
    [Environment]::SetEnvironmentVariable("PATH", "$dir;" + [Environment]::GetEnvironmentVariable("PATH", "User"), "User")
}
$env:PATH = "$dir;$env:PATH"; $env:DOTNET_ROOT = $dir
$proj = if (Test-Path "$PSScriptRoot\ABBridgesRevit.csproj") { $PSScriptRoot } else { "$env:USERPROFILE\Downloads\ABBridgesRevit2024_source\ABBridgesRevit2024" }
Set-Location $proj
Write-Host "Building in $proj ..."
dotnet build -c Release
Read-Host "Done - press Enter to close"
