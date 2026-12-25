param(
    [string]$OutputDir = "backups",
    [string]$DatabaseName = "boutiquepos_c1",
    [string]$DbUser = "postgres",
    [string]$DbHost = "localhost",
    [int]$DbPort = 5432,
    [string]$DbPassword = $env:PGPASSWORD,
    [string]$PgBin = "",
    # W6-2: a second copy in another place (an external drive, a network share or a synced folder). The copy is
    # checked against the backup's SHA-256 before the run counts as done.
    [string]$CopyTo = "",
    # W6-2: delete this script's own backup files older than this many days (0 = keep everything). Only files named
    # boutiquepos_backup_*.sql (and their .json receipts) in OutputDir and CopyTo are touched.
    [int]$KeepDays = 0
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

# W6-2: old backup files of this script only, older than KeepDays.
function Remove-OldBackups([string]$Dir, [int]$Days) {
    if ($Days -le 0 -or -not (Test-Path $Dir)) { return }
    $limit = (Get-Date).AddDays(-$Days)
    Get-ChildItem -Path $Dir -File | Where-Object { $_.Name -match '^boutiquepos_backup_\d{8}_\d{6}\.(sql|json)$' -and $_.LastWriteTime -lt $limit } |
        ForEach-Object { Write-Host "  Removing old backup file $($_.Name)"; Remove-Item -LiteralPath $_.FullName -Force }
}

# W6-2: a password is needed unless the Windows profile has a PostgreSQL password file (used by the scheduled task;
# see Register-BackupTask.ps1). The password itself is never printed or written to the receipt.
$pgpass = Join-Path $env:APPDATA "postgresql\pgpass.conf"
if ([string]::IsNullOrEmpty($DbPassword) -and -not (Test-Path $pgpass)) { throw "Set PGPASSWORD, pass -DbPassword, or create the password file with Register-BackupTask.ps1." }
if ($CopyTo -and -not (Test-Path $CopyTo)) { throw "The copy place '$CopyTo' is not reachable (is the drive connected?). Nothing was backed up." }
if (-not (Test-Path $OutputDir)) { New-Item -ItemType Directory -Path $OutputDir | Out-Null }
$timestamp = Get-Date -Format "yyyyMMdd_HHmmss"
$backupFile = Join-Path $OutputDir "boutiquepos_backup_$timestamp.sql"
if (-not [string]::IsNullOrEmpty($DbPassword)) { $env:PGPASSWORD = $DbPassword }
$pgDump = Find-PgTool "pg_dump" $PgBin
Write-Host "Backing up '$DatabaseName' to '$backupFile'..." -ForegroundColor Yellow
& $pgDump -h $DbHost -p $DbPort -U $DbUser -d $DatabaseName -f $backupFile --no-owner --no-privileges
if ($LASTEXITCODE -ne 0) {
    Write-Host "ERROR: pg_dump failed with exit code $LASTEXITCODE" -ForegroundColor Red
    if (Test-Path $backupFile) { Remove-Item -LiteralPath $backupFile -Force }
    exit 1
}

$bytes = (Get-Item $backupFile).Length
$sha = (Get-FileHash -Algorithm SHA256 -Path $backupFile).Hash.ToLowerInvariant()
$ranAt = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd HH:mm')
$version = (& $pgDump --version) -join ' '
$receipt = [ordered]@{
    file = (Split-Path $backupFile -Leaf); database = $DatabaseName; ranAtUtc = $ranAt; sizeBytes = $bytes; sha256 = $sha
    tool = $version; copiedTo = $null; copyVerified = $false
}

# W6-2: the second copy, checked byte for byte through its SHA-256.
if ($CopyTo) {
    $target = Join-Path $CopyTo (Split-Path $backupFile -Leaf)
    Copy-Item -LiteralPath $backupFile -Destination $target -Force
    $copySha = (Get-FileHash -Algorithm SHA256 -Path $target).Hash.ToLowerInvariant()
    if ($copySha -ne $sha) {
        Write-Host "ERROR: the copy in '$CopyTo' does not match the backup (SHA-256 differs). Check the drive and run again." -ForegroundColor Red
        exit 2
    }
    $receipt.copiedTo = $CopyTo
    $receipt.copyVerified = $true
}
$receiptFile = [System.IO.Path]::ChangeExtension($backupFile, ".json")
$receipt | ConvertTo-Json | Set-Content -LiteralPath $receiptFile -Encoding UTF8
if ($CopyTo) { Copy-Item -LiteralPath $receiptFile -Destination (Join-Path $CopyTo (Split-Path $receiptFile -Leaf)) -Force }

Remove-OldBackups $OutputDir $KeepDays
if ($CopyTo) { Remove-OldBackups $CopyTo $KeepDays }

Write-Host "Backup complete: $backupFile ($([math]::Round($bytes / 1KB, 1)) KB)" -ForegroundColor Green
if ($CopyTo) { Write-Host "Second copy checked: $CopyTo" -ForegroundColor Green }
# W5 slice 6: the evidence to record on Administration > Backup & diagnostics (no password is printed).
Write-Host "Record this backup:" -ForegroundColor Cyan
Write-Host "  Ran at (UTC): $ranAt"
Write-Host "  Size (bytes): $bytes"
Write-Host "  SHA-256:      $sha"
if ($CopyTo) { Write-Host "  Copy:         $CopyTo (SHA-256 checked)" }
exit 0
