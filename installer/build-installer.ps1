$ErrorActionPreference = "Stop"

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "   SD Formatter Pro - Production Build and Installer" -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

# 1. Setup PATH
$dotnetPath = "C:\Users\JA Gaming\AppData\Local\Microsoft\dotnet"
if (Test-Path $dotnetPath) {
    $env:PATH = "$dotnetPath;" + $env:PATH
}

# 2. Run Test Suite
Write-Host ""
Write-Host "[1/4] Running automated safety test suite..." -ForegroundColor Yellow
& dotnet test tests\SDFormatterPro.Tests\SDFormatterPro.Tests.csproj -c Release
if ($LASTEXITCODE -ne 0) {
    Write-Error "Unit tests failed. Aborting production build."
    exit 1
}
Write-Host "All tests passed successfully!" -ForegroundColor Green

# 3. Publish Self-Contained Release Build
Write-Host ""
Write-Host "[2/4] Publishing self-contained win-x64 Release build..." -ForegroundColor Yellow
$publishDir = "dist\publish"
if (Test-Path $publishDir) {
    Remove-Item $publishDir -Recurse -Force
}

& dotnet publish src\SDFormatterPro\SDFormatterPro.csproj `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $publishDir

if ($LASTEXITCODE -ne 0) {
    Write-Error "Dotnet publish failed."
    exit 1
}
Write-Host "Self-contained build published to: $publishDir" -ForegroundColor Green

# 4. Generate Installer with Inno Setup
Write-Host ""
Write-Host "[3/4] Compiling Windows Setup Installer with Inno Setup..." -ForegroundColor Yellow
$isccCandidates = @(
    "C:\Users\JA Gaming\AppData\Local\Programs\Inno Setup 6\ISCC.exe",
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe"
)

$isccPath = $null
foreach ($cand in $isccCandidates) {
    if (Test-Path $cand) {
        $isccPath = $cand
        break
    }
}

if (-not $isccPath) {
    Write-Error "ISCC.exe (Inno Setup Compiler) was not found."
    exit 1
}

$installerOutputDir = "dist\installer"
New-Item -ItemType Directory -Force -Path $installerOutputDir | Out-Null

& $isccPath "installer\SDFormatterPro.iss"

if ($LASTEXITCODE -ne 0) {
    Write-Error "Inno Setup compilation failed."
    exit 1
}

# 5. Output Summary
Write-Host ""
Write-Host "[4/4] Production Build Complete!" -ForegroundColor Green
$installerFile = Get-Item "dist\installer\SDFormatterPro_Setup_v1.0.0.exe"
Copy-Item $installerFile.FullName "SDFormatterPro_Setup_v1.0.0.exe" -Force
$sizeMb = [math]::Round($installerFile.Length / 1MB, 2)
Write-Host "----------------------------------------------------------" -ForegroundColor Cyan
Write-Host ("Installer (Root):     " + (Get-Item "SDFormatterPro_Setup_v1.0.0.exe").FullName) -ForegroundColor White
Write-Host ("Installer (dist):     " + $installerFile.FullName) -ForegroundColor White
Write-Host ("Installer size:       " + $sizeMb + " MB") -ForegroundColor White
Write-Host ("Standalone binary:    " + (Get-Item "dist\publish\SDFormatterPro.exe").FullName) -ForegroundColor White
Write-Host "----------------------------------------------------------" -ForegroundColor Cyan
