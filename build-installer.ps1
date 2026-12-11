# Builds artifacts\PredatorSense-Setup-<version>.exe
#   powershell -ExecutionPolicy Bypass -File build-installer.ps1
param([string]$Version = "1.0.0")
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 not found (winget install JRSoftware.InnoSetup)" }

Write-Host "== Tests" -ForegroundColor Cyan
dotnet test tests/PredatorSense.Core.Tests -c Release --nologo
if ($LASTEXITCODE) { throw "Tests failed" }

Write-Host "== Publish (self-contained, single file)" -ForegroundColor Cyan
if (Test-Path artifacts/publish) { Remove-Item artifacts/publish -Recurse -Force }
dotnet publish src/PredatorSense.App -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:Version=$Version -o artifacts/publish --nologo
if ($LASTEXITCODE) { throw "Publish failed" }

Write-Host "== Installer" -ForegroundColor Cyan
& $iscc "/DAppVersion=$Version" installer/PredatorSense.iss
if ($LASTEXITCODE) { throw "ISCC failed" }

Get-Item "artifacts/PredatorSense-Setup-$Version.exe"
