# C2 ? Defect Register

**Phase:** Conversion Phase C2 (Standalone Local Runtime)
**Last Updated:** 2026-11-03 (post-maintainer-review round)
**Status:** Implemented-Unverified (awaiting final reviewer acceptance)

## 1. Inherited / Known Issues (from C1)
- DEF-01 (Inherited): `Microsoft.OpenApi` package has a known high-severity vulnerability (warning NU1903). Status: Deferred to dependency maintenance phase.
- DEF-02 (Inherited): xUnit warning in `Dcore2ConcurrencyTests.cs` regarding `Assert.True` for string equality. Status: Cosmetic, does not affect runtime.

## 2. Resolutions from Maintainer Review Round

### DEF-C1-07 (RESOLVED)
**Issue:** Checkout idempotency signature only hashed items and customer ID, ignoring payments, discounts, and other financial fields. This could allow duplicate or mismatched financial posting after browser reload.
**Fix:** Replaced with recursive stable-stringify that sorts all keys at every level. Committed to `salesService.ts` with 6 regression tests covering:
- Payment method change
- Item quantity change
- Discount change
- Safe retry of identical cart (same key)
- Key order independence
- Successful post clears the key
**Files:** `frontend/boutiquepos-web/src/services/billing/salesService.ts`, `salesService.test.ts`

### DEF-C2-04 (RESOLVED)
**Issue:** No revision tracking on drafts; posted drafts could be modified or reused.
**Fix:** Added `Revision`, `SaleId`, `PostedAt` columns to `SaleDraft`. Every update bumps `Revision`. `SaveDraft_Handler` rejects any update to a posted draft with "This draft has already been posted and cannot be modified."
**Verified:** 5-step API test (create ? update ? mark-posted ? update-rejected ? PASS).
**Files:** `SaleDraft.cs`, `DraftHandlers.cs`, `DraftsController.cs`

### DEF-C2-05 (RESOLVED)
**Issue:** Frontend launcher ran `npm run dev` (developer runtime) instead of production assets.
**Fix:** `Program.cs` now serves `frontend/boutiquepos-web/dist/` as static files with SPA fallback. `Start-BoutiquePOS.ps1` builds `dist/` once, then starts only the API on port 5210. `TenantResolverMiddleware` now skips non-`/api/*` paths so static files pass through.
**Verified:** API startup + login at `http://localhost:5210` (no `npm run dev` needed).
**Files:** `Program.cs`, `TenantResolverMiddleware.cs`, `Start-BoutiquePOS.ps1`

### DEF-C2-04-lock (RESOLVED)
**Issue:** No lockout policy for repeated failed logins.
**Fix:** Added `FailedLoginCount` and `LockedUntil` columns to `User`. `Auth_Login_Handler` locks after 5 failed attempts for 15 minutes. Successful login resets counters.
**Verified:** 5 wrong attempts ? `LockedUntil` set in DB ? correct password rejected with lockout message. DB readback confirmed.
**Files:** `User.cs`, `Auth_Login_Handler.cs`, migration `20261103114505_C2_UserLockout`

### DEF-C2-06 (RESOLVED - Prototype)
**Issue:** No backup/restore capability.
**Fix:** Added `Backup-BoutiquePOS.ps1` (pg_dump) and `Restore-BoutiquePOS.ps1` (psql replay into a target DB). Round-trip verified: backup created, restore completed with all tables and data rows.
**Not certified for production:** Scheduling, retention, encryption, off-site storage deferred to C5.

## 3. Remaining Limitations (C2 Scope)

### DEF-C2-08 (Partial)
Draft validation endpoint exists and reports posted-state. Full price/GST/stock revalidation requires parsing DraftPayloadJson and comparing to current catalog ? deferred to C3 follow-up.

### DEF-C2-09 (Deferred)
Lockout threshold and duration are hardcoded (5 attempts, 15 minutes). Configurable policy belongs to C3.

### DEF-C2-10 (Deferred)
Password rotation and forced-expiry policies are not implemented in C2 (C3 candidate).

### DEF-C2-11 (Deferred)
Revocation convergence from a central authority is not implemented (C6+).

### DEF-C2-12 (Deferred)
Disk-full monitoring and automated warnings not implemented (C5).

### DEF-C2-13 (Deferred)
Frontend lockout message shown to user is basic ("Invalid email or password") ? the lockout reason is only visible on the 6th+ attempt (when the server returns the "Account is locked" message). Improving UX for this is C3 candidate.

## 4. Inherited/Future Defects
- DEF-03 (Scoped): Automated backup/restore prototype is not certified for release. Owner: C5.
- DEF-04 (Scoped): Disk-full failure handling not implemented. Owner: C5.
- DEF-05 (Scoped): Multi-counter sync and central revocation convergence excluded from C2. Owner: C6/Cloud phase.

## 5. Reviewer Questions (Open)
- Q1: Does the reviewer require `lockout` thresholds to be configurable in C2, or is 5/15m acceptable?
- Q2: Does the reviewer require the frontend to show the specific lockout reason on every failed attempt (not just the 6th)?
- Q3: Does the reviewer require the backup/restore to be tested against a real disk-full condition, or is the documented limitation acceptable for C2?

## C2 Closure Round (2026-11-04)
- **DEF-C2-14 (Fixed):** `handleHoldDraft` was creating a new draft on every click instead of updating the resumed draft. Fixed by sending `draftId` and `expectedRevision` when `resumedDraftId` exists.
- **DEF-C2-15 (Fixed):** `loadingDrafts` state was declared but unused, causing a frontend build failure. Removed.
- **DEF-C2-16 (Fixed):** Pending checkout recovery was missing on app load. Added `useEffect` detection of `sessionStorage.pendingIdempotencyKey` with backend resolution via `GET /api/sales/by-idempotency-key/{key}`.

## C2 Closure Round (2026-11-04)
- **DEF-C2-14 (Fixed):** `handleHoldDraft` was creating a new draft on every click instead of updating the resumed draft. Fixed by sending `draftId` and `expectedRevision` when `resumedDraftId` exists.
- **DEF-C2-15 (Fixed):** `loadingDrafts` state was declared but unused, causing a frontend build failure. Removed.
- **DEF-C2-16 (Fixed):** Pending checkout recovery was missing on app load. Added `useEffect` detection of `sessionStorage.pendingIdempotencyKey` with backend resolution via `GET /api/sales/by-idempotency-key/{key}`.

## C2 Follow-Up Round — Corrections A/B/C (2026-11-05)

### Correction A — Interrupted checkout recovery (fixed)
- **Issue:** The recovery banner allowed Dismiss to clear an unresolved operation key even when the server returned 409 or 404, potentially allowing duplicate sale creation.
- **Fix:**
  - 404 lookup no longer clears `pendingIdempotencyKey` — it blocks checkout and shows "Do not retry without manager confirmation."
  - `dismissPendingOperation` now requires an explicit `window.confirm()` acknowledgment before clearing the key.
- **Test:** `POSBillingPage.recovery.test.tsx` — 2 tests verifying 404 blocks, dismiss requires confirmation.

### Correction B — Draft validation failure handling (fixed)
- **Issue:** If `/api/Drafts/{id}/validate` failed, the frontend set `draftIsValid = true`, allowing a resumed draft to be completed without validation.
- **Fix:** Catch branch now sets `draftIsValid = false` and populates `draftWarnings` with a clear "Could not verify… retry or contact support" message. `completeBlocked` disables Complete Sale.
- **Test:** `POSBillingPage.validation.test.tsx` — 2 tests verifying fail-closed and blocked checkout.

### Correction C — Posted-draft sale verification (fixed)
- **Issue:** `MarkDraftPosted_Handler` assigned `request.SaleId` to `draft.SaleId` without checking that the sale existed or belonged to the same tenant and cashier.
- **Fix:** Added a `_context.Sales.AsNoTracking().FirstOrDefaultAsync` check for `(SaleId, TenantId, CashierUserId)`. Rejects unknown or foreign sale IDs with "Sale ID is not valid for this cashier and tenant."
- **Test:** `DraftMarkPostedVerificationTests.cs` — 3 tests: rejects unknown sale, rejects foreign cashier's sale, accepts own sale.

### Commits
- `bbbc26bf82be03b1a8860e99d1dfb01f99aa4828` — fix(c2): corrections A/B/C


## Correction A — Final Adjustments (2026-11-05)

### Additional fixes applied (commit `fc814de`)

- **5xx / network error blocks the UI immediately:** When `handleCompleteSale` catches a 5xx or network error, `pendingOperationBlocksSale` is set to `true` in the same render cycle — the cashier cannot modify the cart or attempt another sale within the same session. No reload required.
- **Operation identity preserved across changed carts:** `salesService.completeSale` now reuses the stored `pendingIdempotencyKey` whenever one exists, even if the cart signature differs. The backend's `posted_operations` fingerprint check either replays the stored response (same payload) or rejects with `operation_key_pending`/`operation_key_conflict` — no duplicate sale can be created by the client.
- **Typed acknowledgment required to clear:** `dismissPendingOperation` now requires the cashier to type `RESOLVED` (via `window.prompt`). A `window.confirm()` dialog is not sufficient to discard an uncertain operation.
- **Regression coverage:** `salesService.recovery.test.ts` (3 tests) exercises the actual checkout service flow — 5xx + changed cart preserves key, network error + changed cart preserves key, successful post then new sale uses fresh key. The 3 old tests in `salesService.test.ts` that asserted the pre-fix behavior have been updated to match the corrected semantics.
