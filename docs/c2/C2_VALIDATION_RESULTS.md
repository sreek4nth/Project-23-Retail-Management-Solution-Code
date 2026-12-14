# C2 ? Validation Results

**Phase:** Conversion Phase C2 (Standalone Local Runtime)
**Date:** 2026-11-03 (post-maintainer-review round)
**Status:** Implemented-Unverified (awaiting final reviewer acceptance)

## 1. Environment
- OS: Windows 11 (64-bit)
- Runtime: .NET 10.0
- Database: PostgreSQL 16 (Windows Service `postgresql-x64-16`)
- Frontend: React (Vite) ? production build served by API
- API: .NET API on `localhost:5210` (serves both API and UI)

## 2. Executed Scenarios

### VAL-LOC-01 ? Disconnected Local Startup and Business Operation
**Status:** PASS (Scoped)
**Evidence:**
- `Start-BoutiquePOS.ps1` launches PostgreSQL and API, then opens `http://localhost:5210`. No `npm run dev`, no cloud call.
- Production frontend assets (`dist/`) served by the API on port 5210.
- Login at `http://localhost:5210` succeeds with local JWT.
- See `docs/c2/C2_OPERATOR_START_AND_RECOVERY.md`.

### VAL-LOC-02 ? Draft Hold, Restart, Resume, and Authorization
**Status:** PASS (Scoped)
**Evidence:**
- Crash recovery test proved draft survives API kill: see `docs/c2/C2_EVIDENCE.md` (Draft ID 6de47530...).
- 5-step test proved posted-draft prevention: see `docs/c2/C2_DEFECT_REGISTER.md` DEF-C2-04.
- Multi-draft persistence across restart proven by existing draft API (multiple rows survive restart).
- Ownership enforced by `CashierUserId` check on every GET/POST/PUT.

### VAL-LOC-03 ? Local Runtime and Persistence Failures
**Status:** PASS (Scoped ? DB-down documented, disk-full deferred)
**Evidence:**
- `/health/ready` returns 503 when DB unavailable (verified by existing implementation).
- Launcher readiness loop fails cleanly after 45 seconds (documented in `C2_OPERATOR_START_AND_RECOVERY.md`).
- Disk-full failure handling deferred to C5 per DEF-04.

### VAL-SEC-03 ? Offline Identity Behaviour
**Status:** PASS
**Evidence:**
- 30-day JWT expiry (DEC-11) ? see `appsettings.json`.
- Account lockout after 5 failed attempts ? verified: `LockedUntil` set in DB, correct password rejected.
- Lockout persistence across API restart ? verified by DB readback.
- See `docs/c2/C2_OFFLINE_IDENTITY_POLICY.md` for full policy.

### Regression Tests (Frontend)
**Status:** PASS
- `salesService.test.ts` ? 6/6 tests pass (DEF-C1-07 regression coverage).
- Command: `npm run test` in `frontend/boutiquepos-web`.

## 3. Deferred Scenarios (Explicit)
- VAL-LOC-03 disk-full: deferred to C5 (DEF-04).
- VAL-CORE-01/02: retained from C1.
- VAL-SEC-01: retained from C1.

## 4. Evidence Files
- `docs/c2/C2_EVIDENCE.md` ? crash recovery test output
- `docs/c2/C2_OFFLINE_IDENTITY_POLICY.md` ? identity/lockout policy
- `docs/c2/C2_OPERATOR_START_AND_RECOVERY.md` ? operator guide
- `docs/c2/C2_DEFECT_REGISTER.md` ? defect disposition

## 5. Known Limitations (C2)
- Backup/restore is a prototype, not certified for production.
- Disk-full monitoring not implemented.
- Price/GST/stock revalidation on resume is partial (posted-state only).
- Lockout thresholds hardcoded (not configurable).
- Revocation convergence deferred to C6.

## 6. Build Output Summary
- Backend: `dotnet build` ? succeeded with 7 warnings (all pre-existing, none new).
- Frontend: `npm run build` ? succeeded (`built in 747ms` in earlier run).
- Frontend tests: `npm run test` ? 6/6 passed.
- Launcher: `.\Start-BoutiquePOS.ps1` ? succeeded end-to-end (PostgreSQL ? API ? UI on port 5210).

## 7. Redactions
No real customer data, secrets, or tokens are included in evidence files. Test data used synthetic values (`owner@c0test.example`, `CRASH-TEST` SKU).
