# C2 — Operator Start and Recovery Guide

**Phase:** Conversion Phase C2 (Standalone Local Runtime)
**Date:** 2026-11-03
**Status:** Prototype (release certification belongs to C5)

## 1. Architecture

The local runtime is a **single process**: the .NET API on `http://localhost:5210`. It serves both:
- The REST API (`/api/*`)
- The **production React frontend** from `frontend/boutiquepos-web/dist/`

There is **no Node.js / Vite dev server** in the runtime. PostgreSQL runs as the Windows service `postgresql-x64-16`.

## 2. Startup

The operator runs `Start-BoutiquePOS.ps1`. Steps:

1. If `frontend/boutiquepos-web/dist/index.html` is missing, the script runs `npm run build` once. Subsequent launches skip this step.
2. The script checks the PostgreSQL Windows service. If stopped, it starts it.
3. It launches the .NET API in a hidden background window.
4. It polls `GET /health/ready` until the API returns `{"status":"ready"}` (max 45 seconds).
5. It opens the default browser to `http://localhost:5210`.
6. It waits for the operator to press Enter.

**If `/health/ready` does not succeed within 45 seconds**, the launcher kills the API process and exits with a clear error. No browser is opened.

## 3. Shutdown

The operator presses **Enter** in the launcher's terminal window. The script kills the API process. PostgreSQL remains running as a Windows service (per Windows service policy).

## 4. Health Endpoints

- `GET /health/live` — Returns `{"status":"alive"}` if the API process is up. Does not check the DB.
- `GET /health/ready` — Executes `SELECT 1` against PostgreSQL. Returns `{"status":"ready","database":"connected"}` on success, or `{"status":"degraded","database":"disconnected","error":"..."}` with **HTTP 503** on failure.

The launcher uses `/health/ready` as its readiness gate.

## 5. Database-Down Behaviour

If PostgreSQL is not running:

- `/health/ready` returns **HTTP 503**.
- The launcher's readiness loop times out after 45 seconds, prints `ERROR: API did not become ready`, kills the API, and exits.
- No browser is opened.
- The operator sees the error in the launcher terminal.

If the DB goes down **after** startup:

- Existing sessions continue to serve cached assets.
- Any `/api/*` request that needs the DB returns **HTTP 500** with the exception handler's generic error.
- The operator must restart PostgreSQL and then restart the API.

## 6. Disk-Full Behaviour

- PostgreSQL will return an error on the first write that fails (`could not extend file ... No space left on device`).
- The API returns **HTTP 500** with a generic error message to the UI.
- In-progress cart state is preserved in browser session storage and in the draft API if the cashier explicitly held the draft.
- Automated disk-space monitoring is **not implemented in C2** (deferred to C5).

## 7. Crash Recovery

If the machine crashes or loses power:

1. On reboot, PostgreSQL starts automatically (Windows service).
2. The operator runs `Start-BoutiquePOS.ps1`.
3. The API is started and the launcher waits for `/health/ready`.
4. The cashier logs in (30-day JWT still valid if under 30 days old).
5. The cashier clicks **Resume Last Draft** on the POS Billing page.
6. The draft's cart items, customer, discounts, and payment splits are restored from the `sale_drafts` table (JSONB payload).

Draft data survives API restart because it is persisted in PostgreSQL, not in memory.

## 8. Backup / Restore Prototype

- **Backup:** `.\Backup-BoutiquePOS.ps1` produces `backups/boutiquepos_backup_YYYYMMDD_HHMMSS.sql` via `pg_dump`.
- **Restore:** `.\Restore-BoutiquePOS.ps1 -BackupFile <path>` creates `boutiquepos_c1_restoretest` and replays the SQL file via `psql`.
- Verified round-trip during C2 validation. Not certified for production: scheduling, retention, encryption, off-site storage belong to C5.

## 9. Emergency Administrative Recovery

Requires physical access to the machine and `psql`:

- **Unlock a user:** `UPDATE "Users" SET "LockedUntil" = NULL, "FailedLoginCount" = 0 WHERE "Email" = '...';`
- **Re-enable a disabled user:** `UPDATE "Users" SET "IsActive" = true WHERE "Email" = '...';`
- **Reset a password:** generate a BCrypt hash and `UPDATE "Users" SET "PasswordHash" = '...' WHERE "Email" = '...';`

## 10. Limitations (C2 scope)

- Backup/restore is a prototype. Automated scheduling not implemented.
- Disk-full monitoring not implemented.
- Multi-counter sync not in scope.
- Central revocation convergence not in scope.
- Automatic installation as a Windows service is deferred to C5.
