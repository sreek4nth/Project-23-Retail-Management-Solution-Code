param(
    [string]$OutputDir = "backups",
    [string]$DatabaseName = "boutiquepos_c1",
    [string]$DbUser = "postgres",
    [string]$DbPassword = $env:PGPASSWORD
)
$ErrorActionPreference = "Stop"
if ([string]::IsNullOrEmpty($DbPassword)) { throw "Set PGPASSWORD or pass -DbPassword." }
if (-not (Test-Path $OutputDir)) { New-Item -ItemType Directory -Path $OutputDir | Out-Null }
$timestamp = Get-Date -Format "yyyyMMdd_HHmmss"
$backupFile = Join-Path $OutputDir "boutiquepos_backup_$timestamp.sql"
$env:PGPASSWORD = $DbPassword
$psql = "C:\Program Files\PostgreSQL\16\bin\pg_dump.exe"
Write-Host "Backing up '$DatabaseName' to '$backupFile'..." -ForegroundColor Yellow
& $psql -U $DbUser -d $DatabaseName -f $backupFile --no-owner --no-privileges
if ($LASTEXITCODE -eq 0) {
    $size = (Get-Item $backupFile).Length / 1KB
    Write-Host "Backup complete: $backupFile ($([math]::Round($size,1)) KB)" -ForegroundColor Green
    # W5 slice 6: the evidence to record on Administration > Backup & diagnostics (no password is printed).
    $bytes = (Get-Item $backupFile).Length
    $sha = (Get-FileHash -Algorithm SHA256 -Path $backupFile).Hash.ToLowerInvariant()
    Write-Host "Record this backup:" -ForegroundColor Cyan
    Write-Host "  Ran at (UTC): $((Get-Date).ToUniversalTime().ToString('yyyy-MM-dd HH:mm'))"
    Write-Host "  Size (bytes): $bytes"
    Write-Host "  SHA-256:      $sha"
} else {
    Write-Host "ERROR: pg_dump failed with exit code $LASTEXITCODE" -ForegroundColor Red
    exit 1
}
