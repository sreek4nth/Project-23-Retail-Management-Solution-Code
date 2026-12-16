param(
    [Parameter(Mandatory=$true)]
    [string]$BackupFile,
    [string]$TargetDb = "boutiquepos_c1_restoretest",
    [string]$DbUser = "postgres",
    [string]$DbPassword = $env:PGPASSWORD
)
$ErrorActionPreference = "Stop"
if ([string]::IsNullOrEmpty($DbPassword)) { throw "Set PGPASSWORD or pass -DbPassword." }
if (-not (Test-Path $BackupFile)) {
    Write-Host "ERROR: Backup file '$BackupFile' not found." -ForegroundColor Red
    exit 1
}
$env:PGPASSWORD = $DbPassword
$psql = "C:\Program Files\PostgreSQL\16\bin\psql.exe"
Write-Host "Creating target database '$TargetDb'..." -ForegroundColor Yellow
& $psql -U $DbUser -d postgres -c "DROP DATABASE IF EXISTS `"$TargetDb`";"
& $psql -U $DbUser -d postgres -c "CREATE DATABASE `"$TargetDb`";"
Write-Host "Restoring '$BackupFile' into '$TargetDb'..." -ForegroundColor Yellow
& $psql -U $DbUser -d $TargetDb -f $BackupFile
if ($LASTEXITCODE -eq 0) {
    Write-Host "Restore complete. Target DB: $TargetDb" -ForegroundColor Green
} else {
    Write-Host "ERROR: restore failed with exit code $LASTEXITCODE" -ForegroundColor Red
    exit 1
}
