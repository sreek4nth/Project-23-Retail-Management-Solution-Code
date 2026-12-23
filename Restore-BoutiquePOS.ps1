param(
    [Parameter(Mandatory=$true)]
    [string]$BackupFile,
    [string]$TargetDb = "boutiquepos_c1_restoretest",
    [string]$DbUser = "postgres",
    [string]$DbPassword = $env:PGPASSWORD,
    [string]$PgBin = ""
)
$ErrorActionPreference = "Stop"
# W5-7: find the PostgreSQL tools (any installed version), not one fixed version folder.
function Find-PgTool([string]$Name, [string]$PgBin) {
    if ($PgBin) {
        $p = Join-Path $PgBin "$Name.exe"
        if (Test-Path $p) { return $p }
        throw "$Name.exe not found in '$PgBin'."
    }
    $cmd = Get-Command "$Name.exe" -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $root = "C:\Program Files\PostgreSQL"
    if (Test-Path $root) {
        $dirs = Get-ChildItem $root -Directory | Where-Object { $_.Name -match '^\d+(\.\d+)?$' } |
            Sort-Object { [double]$_.Name } -Descending
        foreach ($d in $dirs) {
            $p = Join-Path $d.FullName "bin\$Name.exe"
            if (Test-Path $p) { return $p }
        }
    }
    throw "$Name.exe not found. Install PostgreSQL client tools or pass -PgBin 'C:\Program Files\PostgreSQL\<version>\bin'."
}
# W5-7: this script drops and re-creates the target, so it only restores into a test copy.
if ($TargetDb -notmatch 'restoretest') {
    Write-Host "ERROR: the target database name must contain 'restoretest' (it is dropped and re-created)." -ForegroundColor Red
    exit 1
}

if ([string]::IsNullOrEmpty($DbPassword)) { throw "Set PGPASSWORD or pass -DbPassword." }
if (-not (Test-Path $BackupFile)) {
    Write-Host "ERROR: Backup file '$BackupFile' not found." -ForegroundColor Red
    exit 1
}
$env:PGPASSWORD = $DbPassword
$psql = Find-PgTool "psql" $PgBin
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
    # W5-7: the SQL goes in on standard input; Windows PowerShell 5.1 strips the double quotes from a -c argument.
    $migrations = 'SELECT count(*) FROM "__EFMigrationsHistory";' | & $psql -U $DbUser -d $TargetDb -t -A
    $bills = 'SELECT count(*) FROM sales;' | & $psql -U $DbUser -d $TargetDb -t -A
    Write-Host "Record this restore test:" -ForegroundColor Cyan
    Write-Host "  Ran at (UTC):          $((Get-Date).ToUniversalTime().ToString('yyyy-MM-dd HH:mm'))"
    Write-Host "  Restored backup SHA-256: $sha"
    Write-Host "  Migrations in copy:    $migrations"
    Write-Host "  Bills in copy:         $bills"
} else {
    Write-Host "ERROR: restore failed with exit code $LASTEXITCODE" -ForegroundColor Red
    exit 1
}
