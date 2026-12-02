# tools/get-dotnet.ps1 — portable .NET SDK kurulumu (admin gerekmez).
# Kullanim: powershell -ExecutionPolicy Bypass -File tools/get-dotnet.ps1 -InstallDir tools/dotnet
param([string]$InstallDir = "")
$ErrorActionPreference = "Stop"
if ([string]::IsNullOrWhiteSpace($InstallDir)) { $InstallDir = Join-Path $PSScriptRoot "dotnet" }
if (Test-Path (Join-Path $InstallDir "dotnet.exe")) { Write-Host "dotnet zaten kurulu."; exit 0 }
$tmp = Join-Path $env:TEMP "dotnet-install-nexvm.ps1"
Write-Host "SDK indiriliyor (ilk sefer, ~200MB)..."
Invoke-WebRequest -Uri "https://dot.net/v1/dotnet-install.ps1" -OutFile $tmp
& $tmp -Channel 10.0 -InstallDir $InstallDir
if (-not (Test-Path (Join-Path $InstallDir "dotnet.exe"))) { Write-Host "HATA: dotnet kurulamadi."; exit 1 }
Write-Host "Kuruldu."
