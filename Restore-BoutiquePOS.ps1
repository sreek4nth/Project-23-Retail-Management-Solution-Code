param(
    [Parameter(Mandatory=$true)]
    [string]$BackupFile,
    [string]$TargetDb = "boutiquepos_c1_restoretest",
    [string]$DbUser = "postgres",
    [string]$DbPassword = $env:PGPASSWORD,
    [string]$PgBin = "",
    # W6-2: the live database to compare counts with (counts differ when something was posted after the backup).
    [string]$SourceDb = "boutiquepos_c1"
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

# W6-5: like the backup script, the PostgreSQL password file of this Windows user (written by Register-BackupTask.ps1)
# is enough; psql reads it itself, so no password is typed or kept here.
$pgpass = Join-Path $env:APPDATA "postgresql\pgpass.conf"
if ([string]::IsNullOrEmpty($DbPassword) -and -not (Test-Path $pgpass)) { throw "Set PGPASSWORD, pass -DbPassword, or create the password file with Register-BackupTask.ps1." }
if (-not (Test-Path $BackupFile)) {
    Write-Host "ERROR: Backup file '$BackupFile' not found." -ForegroundColor Red
    exit 1
}
if (-not [string]::IsNullOrEmpty($DbPassword)) { $env:PGPASSWORD = $DbPassword }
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

    # W6-2: row counts of the main records in the copy and in the live database. A difference means either that
    # something was posted after the backup was taken, or that the restore is incomplete - check which.
    $tables = @('__EFMigrationsHistory', 'sales', 'invoices', 'sale_items', 'customers', 'Suppliers', 'customer_ledgers',
        'supplier_ledgers', 'supplier_bills', 'inventory_stocks', 'inventory_ledger', 'location_stocks', 'posted_operations', 'audit_logs')
    $sql = (($tables | ForEach-Object { "SELECT '$_' AS t, count(*) FROM `"$_`"" }) -join " UNION ALL ") + ";"
    $copyCounts = @{}; $liveCounts = @{}
    ($sql | & $psql -U $DbUser -d $TargetDb -t -A -F '|') | Where-Object { $_ } | ForEach-Object { $cells = $_ -split '\|'; $copyCounts[$cells[0]] = $cells[1] }
    $liveRows = $sql | & $psql -U $DbUser -d $SourceDb -t -A -F '|'
    $liveOk = ($LASTEXITCODE -eq 0)
    if ($liveOk) { $liveRows | Where-Object { $_ } | ForEach-Object { $cells = $_ -split '\|'; $liveCounts[$cells[0]] = $cells[1] } }
    Write-Host "Counts (copy / live '$SourceDb'):" -ForegroundColor Cyan
    $diff = 0
    foreach ($t in $tables) {
        $c = $copyCounts[$t]
        $l = if ($liveOk) { $liveCounts[$t] } else { "?" }
        if ($c -eq $l) { $mark = "same" } else { $mark = "DIFFERENT"; $diff++ }
        Write-Host ("  {0,-22} {1,10} / {2,-10} {3}" -f $t, $c, $l, $mark)
    }
    if ($diff -eq 0) { Write-Host "All counts are the same as the live database." -ForegroundColor Green }
    else { Write-Host "$diff count(s) differ: check whether anything was posted after the backup was taken." -ForegroundColor Yellow }

    # W6-2: an isolated service on the copy (another port; the live service and database are not touched).
    Write-Host "To start an isolated service on this copy (new PowerShell window, in the backend folder):" -ForegroundColor Cyan
    Write-Host '  $sec = Read-Host "DB password" -AsSecureString'
    Write-Host "  `$pw  = [System.Net.NetworkCredential]::new('', `$sec).Password"
    Write-Host ('  $env:ConnectionStrings__DefaultConnection = "Host=localhost;Port=5432;Database=' + $TargetDb + ';Username=' + $DbUser + ';Password=$pw"')
    Write-Host '  Remove-Variable pw, sec'
    # W6-5: without a launch profile the service runs as Production and refuses the placeholder login key, so it gets
    # a random one-time key here (never typed or saved; gone when the window closes). --no-build: the live service may
    # be running and holding the build files.
    Write-Host '  $b = New-Object byte[] 48; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)'
    Write-Host '  $env:Jwt__Secret = [Convert]::ToBase64String($b); Remove-Variable b'
    Write-Host '  dotnet run --project BoutiquePOS.API --no-launch-profile --no-build --urls http://localhost:5299'
    Write-Host '  Then open http://localhost:5299/health/ready - it must answer "status":"ready" and "database":"connected".'
    Write-Host '  Stop it with Ctrl+C and close that window.'
} else {
    Write-Host "ERROR: restore failed with exit code $LASTEXITCODE" -ForegroundColor Red
    exit 1
}
