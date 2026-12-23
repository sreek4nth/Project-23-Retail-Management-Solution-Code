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
# W5 slice 6: the checksum of the backup being restored (record it with the restore test result).
$sha = (Get-FileHash -Algorithm SHA256 -Path $BackupFile).Hash.ToLowerInvariant()
Write-Host "Backup SHA-256: $sha" -ForegroundColor Cyan
Write-Host "Creating target database '$TargetDb'..." -ForegroundColor Yellow
& $psql -U $DbUser -d postgres -c "DROP DATABASE IF EXISTS `"$TargetDb`";"
& $psql -U $DbUser -d postgres -c "CREATE DATABASE `"$TargetDb`";"
Write-Host "Restoring '$BackupFile' into '$TargetDb'..." -ForegroundColor Yellow
& $psql -U $DbUser -d $TargetDb -v ON_ERROR_STOP=1 -f $BackupFile
if ($LASTEXITCODE -eq 0) {
    Write-Host "Restore complete. Target DB: $TargetDb" -ForegroundColor Green
    # W5 slice 6: simple checks on the restored copy, to note with the restore test result.
    $migrations = & $psql -U $DbUser -d $TargetDb -t -A -c 'SELECT count(*) FROM "__EFMigrationsHistory";'
    $bills = & $psql -U $DbUser -d $TargetDb -t -A -c 'SELECT count(*) FROM sales;'
    Write-Host "Record this restore test:" -ForegroundColor Cyan
    Write-Host "  Ran at (UTC):          $((Get-Date).ToUniversalTime().ToString('yyyy-MM-dd HH:mm'))"
    Write-Host "  Restored backup SHA-256: $sha"
    Write-Host "  Migrations in copy:    $migrations"
    Write-Host "  Bills in copy:         $bills"
} else {
    Write-Host "ERROR: restore failed with exit code $LASTEXITCODE" -ForegroundColor Red
    exit 1
}
