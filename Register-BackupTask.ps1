# W6-2 (W6-02; NR-22): runs Backup-BoutiquePOS.ps1 every day as a Windows scheduled task, with a checked second
# copy in another place and an optional clean-up of old backup files.
#   - The task runs as the signed-in Windows user, only while that user is signed in (no Windows password is
#     stored). A run missed while the computer was off starts when it is next on ("start when available").
#   - The database password is NOT put in the task or in any script. It is kept in the PostgreSQL password file of
#     this Windows user (%APPDATA%\postgresql\pgpass.conf, readable only by this user), typed once here, hidden.
#   - Each run writes a .json receipt next to the backup. Record it on Administration > Backup & diagnostics
#     ("Fill from receipt"); the app only counts recorded backups.
#   - This is a local rehearsal tool for the laptop. It is not a production backup service (that needs the approved
#     policy, DEC-10, and the approved hosting).
param(
    [string]$At = "21:30",
    [string]$CopyTo = "",
    [int]$KeepDays = 0,
    [string]$OutputDir = "",
    [string]$DatabaseName = "boutiquepos_c1",
    [string]$DbUser = "postgres",
    [string]$DbHost = "localhost",
    [int]$DbPort = 5432,
    [string]$TaskName = "BoutiquePOS daily backup",
    [switch]$Unregister
)
$ErrorActionPreference = "Stop"

if ($Unregister) {
    if (Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue) {
        Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false
        Write-Host "Removed the scheduled task '$TaskName'. The password file was left in place." -ForegroundColor Yellow
    } else { Write-Host "No scheduled task named '$TaskName'." }
    exit 0
}

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$script = Join-Path $here "Backup-BoutiquePOS.ps1"
if (-not (Test-Path $script)) { throw "Backup-BoutiquePOS.ps1 was not found next to this script." }
if (-not $OutputDir) { $OutputDir = Join-Path $here "backups" }
if (-not (Test-Path $OutputDir)) { New-Item -ItemType Directory -Path $OutputDir | Out-Null }
$OutputDir = (Resolve-Path $OutputDir).Path
if ($CopyTo) {
    if (-not (Test-Path $CopyTo)) { throw "The copy place '$CopyTo' is not reachable now. Connect the drive or share and run again." }
    $CopyTo = (Resolve-Path $CopyTo).Path
    if ($CopyTo.TrimEnd('\') -eq $OutputDir.TrimEnd('\')) { throw "The copy place must be a different place from the backup folder." }
} else {
    Write-Host "Note: no -CopyTo given. Backups will stay on this computer only (a disk failure would lose them)." -ForegroundColor Yellow
}
if ($At -notmatch '^\d{1,2}:\d{2}$') { throw "-At must be a time like 21:30." }

# The PostgreSQL password file of this Windows user (hidden input; never echoed).
$pgDir = Join-Path $env:APPDATA "postgresql"
$pgpass = Join-Path $pgDir "pgpass.conf"
if (-not (Test-Path $pgpass)) {
    if (-not (Test-Path $pgDir)) { New-Item -ItemType Directory -Path $pgDir | Out-Null }
    $sec = Read-Host "Database password for $DbUser (stored only in your Windows profile)" -AsSecureString
    $pw = [System.Net.NetworkCredential]::new('', $sec).Password
    $escaped = $pw.Replace('\', '\\').Replace(':', '\:')
    Set-Content -LiteralPath $pgpass -Value "${DbHost}:${DbPort}:*:${DbUser}:$escaped" -Encoding ASCII
    Remove-Variable pw, escaped, sec
    & icacls $pgpass /inheritance:r /grant:r "$($env:USERDOMAIN)\$($env:USERNAME):(R,W)" | Out-Null
    Write-Host "Password file created for this Windows user only: $pgpass" -ForegroundColor Green
} else {
    Write-Host "Using the existing password file: $pgpass"
}

$taskArgs = "-NoProfile -ExecutionPolicy Bypass -File `"$script`" -OutputDir `"$OutputDir`" -DatabaseName `"$DatabaseName`" -DbUser `"$DbUser`" -DbHost `"$DbHost`" -DbPort $DbPort -KeepDays $KeepDays"
if ($CopyTo) { $taskArgs += " -CopyTo `"$CopyTo`"" }
$action = New-ScheduledTaskAction -Execute "powershell.exe" -Argument $taskArgs -WorkingDirectory $here
$trigger = New-ScheduledTaskTrigger -Daily -At $At
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -ExecutionTimeLimit (New-TimeSpan -Hours 2) -MultipleInstances IgnoreNew
$principal = New-ScheduledTaskPrincipal -UserId "$($env:USERDOMAIN)\$($env:USERNAME)" -LogonType Interactive -RunLevel Limited
Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Settings $settings -Principal $principal -Force | Out-Null

Write-Host "Scheduled task '$TaskName' runs every day at $At." -ForegroundColor Green
Write-Host "  Backups:      $OutputDir"
if ($CopyTo) { Write-Host "  Second copy:  $CopyTo (checked by SHA-256 each run)" }
if ($KeepDays -gt 0) { Write-Host "  Clean-up:     backup files older than $KeepDays days" } else { Write-Host "  Clean-up:     off (all backups kept)" }
Write-Host "Try it now:     Start-ScheduledTask -TaskName '$TaskName'"
Write-Host "Last result:    Get-ScheduledTaskInfo -TaskName '$TaskName' | Select-Object LastRunTime, LastTaskResult   (0 = success)"
Write-Host "Remove it:      .\Register-BackupTask.ps1 -Unregister"
