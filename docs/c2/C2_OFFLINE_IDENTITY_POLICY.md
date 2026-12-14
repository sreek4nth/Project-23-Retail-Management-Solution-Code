# C2 ? Offline Identity Policy

**Phase:** Conversion Phase C2 (Standalone Local Runtime)
**Date:** 2026-11-03
**Status:** Implemented (Items 4a?4c)

## 1. Authentication Model
- Local stateless JWT with 30-day expiry (DEC-11).
- No cloud call is required to authenticate; the JWT signing secret is stored locally.
- The API validates tokens locally on every request.

## 2. Account Lockout (DEF-04)
- Threshold: 5 consecutive failed password attempts on a single account.
- Lockout duration: 15 minutes.
- Reset: A successful login resets the counter and clears the lock.
- Persistence: Stored in Users.FailedLoginCount and Users.LockedUntil. Survives API restarts.
- Behaviour when locked: Even a correct password is rejected with "Account is locked due to repeated failed attempts. Try again in N minute(s)."
- Manual unlock: An administrator can clear the lock via SQL (see Section 8).

## 3. Account Disablement
- Setting Users.IsActive = false immediately blocks login and every authenticated request.
- No API restart required.

## 4. Database-Unavailable Behaviour
- /health/ready executes SELECT 1 against the DB on every call.
- If the DB is unavailable:
  - /health/ready returns HTTP 503 with {"status":"degraded","database":"disconnected"}.
  - The launcher readiness loop fails after 45 seconds and exits cleanly.
  - Existing authenticated requests return HTTP 500 with a generic error.
- The UI is served only after /health/ready reports ready.

## 5. Disk-Full Behaviour
- PostgreSQL returns an error on the first write (No space left on device).
- The API surfaces this as HTTP 500.
- In-progress cart data is preserved in browser session storage and in the draft API if explicitly held.
- Automated disk-space monitoring is not implemented in C2 (deferred to C5).

## 6. Backup/Restore Prototype
- Scripts: Backup-BoutiquePOS.ps1 and Restore-BoutiquePOS.ps1.
- Backup: pg_dump to backups/boutiquepos_backup_YYYYMMDD_HHMMSS.sql.
- Restore: psql replay into boutiquepos_c1_restoretest.
- Verified: full round-trip executed during C2 validation; restored Users and Tenants rows match source.
- Not certified for production: scheduling, retention, encryption at rest, and off-site storage belong to C5.

## 7. Clock-Change Behaviour
- The API uses DateTime.UtcNow for lockout and token expiry.
- Forward clock changes expire tokens/locks earlier (cashier re-authenticates).
- Backward clock changes keep tokens valid longer but do not weaken security beyond 30 days.
- Hardened time-source handling deferred to C5.

## 8. Emergency Administrative Recovery
- Unlock a user: UPDATE "Users" SET "LockedUntil" = NULL, "FailedLoginCount" = 0 WHERE "Email" = '...';
- Reset a password: generate a BCrypt hash and update Users.PasswordHash.
- Re-enable a user: UPDATE "Users" SET "IsActive" = true WHERE "Email" = '...';
- These require direct psql access, not the API.

## 9. Unknowns (Explicit)
- Revocation convergence from central authority is not in C2 (C6+).
- Password rotation/policy enforcement is not in C2 (C3 candidate).
- Hardware-key or biometric auth is not in scope.
