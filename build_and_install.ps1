param(
    [string]$GameDir = "E:\steam\steamapps\common\Slay the Spire 2",
    [switch]$NoInstall
)

$ErrorActionPreference = "Stop"
$ProjectRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$Csproj = Join-Path $ProjectRoot "SpireDamageMeter.csproj"
$Manifest = Join-Path $ProjectRoot "SpireDamageMeter.json"
$OutDll = Join-Path $ProjectRoot "bin\Release\net9.0\SpireDamageMeter.dll"

Write-Host "[1/3] Building SpireDamageMeter (Release / net9.0)..." -ForegroundColor Cyan
dotnet build $Csproj -c Release -p:Sts2GameDir="$GameDir" --nologo
if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE"
}

Write-Host "[2/3] Staging Steam Workshop content..." -ForegroundColor Cyan
$WorkshopContent = Join-Path $ProjectRoot "workshop\content"
New-Item -ItemType Directory -Force -Path $WorkshopContent | Out-Null
Copy-Item -Force $OutDll (Join-Path $WorkshopContent "SpireDamageMeter.dll")
Copy-Item -Force $Manifest (Join-Path $WorkshopContent "SpireDamageMeter.json")

if (-not $NoInstall) {
    Write-Host "[3/3] Installing into game mods folder..." -ForegroundColor Cyan
    $ModDir = Join-Path $GameDir "mods\SpireDamageMeter"
    New-Item -ItemType Directory -Force -Path $ModDir | Out-Null
    Copy-Item -Force $OutDll (Join-Path $ModDir "SpireDamageMeter.dll")
    Copy-Item -Force $Manifest (Join-Path $ModDir "SpireDamageMeter.json")
    Write-Host "Installed to: $ModDir" -ForegroundColor Green
} else {
    Write-Host "[3/3] Skipped install (-NoInstall)." -ForegroundColor Yellow
}

Write-Host "Done! Artifacts:" -ForegroundColor Green
Get-ChildItem $WorkshopContent | Select-Object Name, Length, LastWriteTime
