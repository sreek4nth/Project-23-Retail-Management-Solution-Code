# Start-BoutiquePOS.ps1
# C2 Standalone Local Runtime Launcher ? Production Assets Edition
# Uses production frontend assets served by the API (no npm run dev).

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

Write-Host "=========================================" -ForegroundColor Cyan
Write-Host "  BoutiquePOS Local Runtime Launcher" -ForegroundColor Cyan
Write-Host "=========================================" -ForegroundColor Cyan

# 1. Build production frontend if dist/ doesn't exist
$distIndex = Join-Path $root "frontend\boutiquepos-web\dist\index.html"
if (-not (Test-Path $distIndex)) {
    Write-Host "Building production frontend (first run only)..." -ForegroundColor Yellow
    Push-Location "frontend\boutiquepos-web"
    npm run build
    Pop-Location
    if (-not (Test-Path $distIndex)) {
        Write-Host "ERROR: Frontend build failed - dist/index.html not found." -ForegroundColor Red
        exit 1
    }
    Write-Host "Frontend build complete." -ForegroundColor Green
} else {
    Write-Host "Production frontend assets already built." -ForegroundColor Green
}

# 2. Start PostgreSQL if not running
$pgService = Get-Service -Name "postgresql*" -ErrorAction SilentlyContinue
if ($pgService -and $pgService.Status -ne 'Running') {
    Write-Host "Starting PostgreSQL Service..." -ForegroundColor Yellow
    Start-Service $pgService.Name
    Start-Sleep -Seconds 3
} else {
    Write-Host "PostgreSQL is already running." -ForegroundColor Green
}

# 3. Start the API (which serves both API + frontend)
Write-Host "Starting BoutiquePOS API + UI on http://localhost:5210 ..." -ForegroundColor Yellow
$apiProcess = Start-Process dotnet -ArgumentList "run --project backend\BoutiquePOS.API\BoutiquePOS.API.csproj" -PassThru -WindowStyle Hidden -WorkingDirectory $root

# 4. Wait for API readiness
Write-Host "Waiting for API readiness..." -ForegroundColor Yellow
$ready = $false
for ($i = 0; $i -lt 45; $i++) {
    Start-Sleep -Seconds 1
    try {
        $response = Invoke-RestMethod -Uri "http://localhost:5210/health/ready" -TimeoutSec 2 -ErrorAction Stop
        if ($response.status -eq "ready") {
            $ready = $true
            break
        }
    } catch { }
}

if (-not $ready) {
    Write-Host "ERROR: API did not become ready within 45 seconds." -ForegroundColor Red
    Stop-Process -Id $apiProcess.Id -Force -ErrorAction SilentlyContinue
    exit 1
}

Write-Host "API + DB ready." -ForegroundColor Green
Write-Host "Opening BoutiquePOS UI..." -ForegroundColor Cyan
Start-Process "http://localhost:5210"

Write-Host ""
Write-Host "=========================================" -ForegroundColor Green
Write-Host "  BoutiquePOS Local Runtime is running." -ForegroundColor Green
Write-Host "  URL: http://localhost:5210" -ForegroundColor Green
Write-Host "  Press [Enter] to stop and exit." -ForegroundColor Green
Write-Host "=========================================" -ForegroundColor Green
Read-Host

Write-Host "Shutting down API..." -ForegroundColor Yellow
Stop-Process -Id $apiProcess.Id -Force -ErrorAction SilentlyContinue
Write-Host "Stopped." -ForegroundColor Green
