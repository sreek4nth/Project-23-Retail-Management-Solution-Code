# Backup and recovery runbook (W6-2, local rehearsal)

This is how to take, copy, check and restore backups of the laptop database. It is a **local rehearsal**, not a
production backup service: the approved backup policy (DEC-10) and the approved hosting decide that. All data used in
rehearsals is synthetic. Backup `.sql` files and their `.json` receipts stay local (`backups/` is git-ignored); never
attach them anywhere.

## 1. One backup now
```powershell
$sec = Read-Host "DB password" -AsSecureString
$env:PGPASSWORD = [System.Net.NetworkCredential]::new('', $sec).Password
.\Backup-BoutiquePOS.ps1 -CopyTo "E:\BoutiquePOS-backups"      # -CopyTo: another drive or share (optional)
Remove-Item Env:\PGPASSWORD; Remove-Variable sec
```
The script prints the time, size and SHA-256, checks the second copy against the SHA-256, and writes a `.json`
receipt next to the backup. A failed run deletes its partial file and ends with a non-zero exit code.

## 2. Daily backup (scheduled task)
```powershell
.\Register-BackupTask.ps1 -At 21:30 -CopyTo "E:\BoutiquePOS-backups" -KeepDays 30
Start-ScheduledTask -TaskName 'BoutiquePOS daily backup'                     # try it now
Get-ScheduledTaskInfo -TaskName 'BoutiquePOS daily backup' | Select-Object LastRunTime, LastTaskResult   # 0 = success
.\Register-BackupTask.ps1 -Unregister                                         # remove it
```
- The password is typed once (hidden) and kept only in this Windows user's PostgreSQL password file
  (`%APPDATA%\postgresql\pgpass.conf`, readable only by this user). It is never in the task or a script.
- The task runs while this user is signed in; a run missed while the laptop was off starts when it is next on.
- `-KeepDays` deletes only `boutiquepos_backup_*.sql/.json` files older than that, in the backup folder and the copy.

## 3. Record each backup in the app
Administration > Backup & diagnostics > **Fill from receipt** (choose the `.json`), check the values, **Record**.
The app counts only recorded backups. The owner's dashboard warns when none is recorded, the last one is older than
the approved policy (Settings: `backup.frequency`), or the last attempt failed.

## 4. Restore rehearsal (separate copy; the live database is not touched)
```powershell
.\Restore-BoutiquePOS.ps1 -BackupFile .\backups\boutiquepos_backup_YYYYMMDD_HHMMSS.sql
```
- Uses the password file from section 2 when it exists; otherwise set `PGPASSWORD` first, as in section 1.
- Restores into `boutiquepos_c1_restoretest` (the name must contain `restoretest`; it is dropped and re-created).
- Prints the counts of the main tables in the copy and in the live database. "DIFFERENT" means something was posted
  after the backup, or the restore is incomplete - check which before recording the result.
- Prints how to start an **isolated service** on the copy (port 5299, a random one-time login key, `--no-build`).
  Check `http://localhost:5299/health/ready`: it answers `"status":"ready"` and `"database":"connected"`. Stop it with Ctrl+C.
- Record the restore test on the backup page (What = Restore test, How = Restore script (psql), Backup restored = the
  backup's SHA-256). An audit row written by recording the backup itself shows as one extra `audit_logs` row in live.

## Not covered here (open gates)
- An approved backup policy and retention (DEC-10), an off-site copy service and its cost, and recovery targets
  (RPO/RTO). None are invented here; GAP-W5.1-003 stays a mandatory gate before production.
