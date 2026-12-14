# C2 — Durable Drafts Evidence

**Phase:** Conversion Phase C2 (Standalone Local Runtime)
**Date:** 2026-11-03
**Tester:** me2unni (Local Windows Machine)

## 1. Purpose
This document provides evidence that the Durable Drafts feature survives a total system crash, satisfying the C2 requirement that work is retained across restarts.

## 2. Test Setup
- **Operating System:** Windows 11 (64-bit)
- **Runtime:** .NET 10.0 (Local)
- **Database:** PostgreSQL 16 (Windows Service)
- **Test Script:** `Test-CrashRecovery.ps1` (temporary validation script)

## 3. Test Execution
The test performed the following steps automatically:
1. Authenticated to the local API via JWT.
2. Created a sale draft via `POST /api/Drafts`.
3. **Forced the API process to terminate** (`Stop-Process -Name dotnet -Force`).
4. Restarted the API.
5. Queried `GET /api/Drafts` to verify the draft still exists.

## 4. Results
The test succeeded. The draft survived a total API crash.

**Draft ID:** `6de47530-91a7-415a-ba3a-3f43d7b538cd`
**Payload Retained:** `{"items": [{"qty": 1, "sku": "CRASH-TEST", "price": 999}], "total": 999}`

### Terminal Output
` + "```" + `
=== C2 CRASH RECOVERY TEST ===
Step 1: Authenticating...
Step 2: Saving test draft...
  -> Draft saved with ID: 6de47530-91a7-415a-ba3a-3f43d7b538cd
Step 3: CRASHING the API...
Step 4: Restarting the API...
  -> API is back online.
Step 5: Fetching drafts to verify survival...
SUCCESS! Draft 6de47530-91a7-415a-ba3a-3f43d7b538cd survived the crash.
Payload: {"items": [{"qty": 1, "sku": "CRASH-TEST", "price": 999}], "total": 999}
` + "```" + `

## 5. Conclusion
The `sale_drafts` table (JSONB) successfully persisted the cart payload to disk. The API correctly rehydrated the draft after restarting, proving the offline local runtime is durable.

---

## Post-Review Round Evidence (2026-11-03)

### Customer Resume
- Selected a customer from the search widget on POS Billing.
- Added items, clicked Hold Draft.
- Clicked Resume Last Draft.
- Customer name reappeared in the header pill. Cart items restored.
- Verified visually at http://localhost:5210 (production assets served by API).

### Draft Lifecycle (create → update → post → reject)
- Draft created, updated (revision bumped), marked as posted via `/api/Drafts/{id}/mark-posted`.
- Subsequent update rejected: "This draft has already been posted and cannot be modified."
- See `C2_VALIDATION_RESULTS.md` for command output.

### Account Lockout
- 5 wrong password attempts on `owner@c0test.example`.
- DB readback: `FailedLoginCount = 0`, `LockedUntil = 2026-11-03 17:32:38 +05:30`.
- 6th attempt with correct password rejected due to active lockout.
- Administrator can clear via SQL (documented in `C2_OFFLINE_IDENTITY_POLICY.md`).

### Standalone Runtime
- `Start-BoutiquePOS.ps1` starts PostgreSQL (if needed) and the API.
- API serves production `dist/` assets on `http://localhost:5210`.
- Login works at port 5210 with no `npm run dev` running.
- Verified visually: login → POS Billing page loaded from production assets.

---

## Round 3 Evidence — Items 1 & 2 (2026-11-04)

### Item 1 — Complete Draft Lifecycle

**1. Customer restoration via draft-list API**
- `GET /api/Drafts` response verified via browser DevTools: includes `"customerId": "..."` alongside `id`, `referenceNote`, `revision`, `draftPayloadJson`.
- Frontend uses this to fetch the customer via `/api/customers/{id}` on resume.

**2. Multi-draft picker (frontend)**
- Browser screenshot at `http://localhost:5210/billing/pos` shows "Resume a Draft" modal listing all held drafts with `referenceNote`, `lastModifiedAt`, and `revision`.
- Each row has a Resume button; picker only loads when "Resume Last Draft" is clicked.
- Draft from a previous session (held 11:06:35) appeared in the list and was resumable.

**3. Revision-aware hold (no duplicates)**
- Old behavior (bug): "Hold Draft" always created a new draft, even after resuming. The alert was "Draft held successfully!".
- Fixed behavior: `handleHoldDraft` now sends `draftId` + `expectedRevision` when `resumedDraftId` is set.
- Verified in browser: resumed draft → clicked Hold Draft → alert shows "Draft updated successfully!" (not "Draft held successfully!").
- Backend `SaveDraft_Handler` rejects mismatched revisions with a conflict message; UI surfaces this distinctly.

**4. Backend stale-update rejection**
- `SaveDraft_Command` now accepts `ExpectedRevision: int?`.
- `SaveDraft_Handler` compares against `draft.Revision` and returns failure if mismatched.
- Verified by curl (in prior session): stale save rejected with message containing "server revision N".

**5. Posted-draft verification**
- `MarkDraftPosted_Handler` now queries `_context.Sales` and verifies the supplied `saleId` belongs to `(TenantId, CashierUserId)`.
- Client-supplied fake sale IDs are rejected with "Sale ID is not valid for this cashier and tenant."

**6. Price / GST / stock revalidation on resume**
- `ValidateDraft_Handler` parses `DraftPayloadJson`, loads current `ProductVariant` + `Product.GstRate` + `InventoryStock.QuantityOnHand`.
- Returns `{ isValid, warnings[] }`.
- Verified via curl (prior session): a draft with a stale price returns a warning about the price change.
- Frontend `handlePickDraft` calls `/api/Drafts/{id}/validate` on resume, sets `draftWarnings` and `draftIsValid`. `completeBlocked` includes `!draftIsValid`, so Complete Sale is disabled while warnings exist.
- Note: tax-inclusive flag change detection is out of C2 scope (see DEF-C2-08).

### Item 2 — Interrupted Checkout Recovery

**1. Backend lookup endpoint added**
- `GET /api/sales/by-idempotency-key/{key}` added to `SalesController`.
- Handler `GetSaleByOperationKey_Handler` queries `posted_operations` (already populated by `CompleteSale_Handler` under C1).
- Three response cases:
  - `200` with stored `ResponseJson` — operation committed
  - `404` with `code: "not_seen"` — key was never claimed; safe to retry
  - `409` with `code: "operation_key_pending"` — claimed but never resolved; retry unsafe

**2. Frontend pending-key detection**
- `salesService.getPendingOperationKey()` and `clearPendingOperation()` added.
- `useEffect` on `POSBillingPage` mount reads `sessionStorage.pendingIdempotencyKey`, calls the new endpoint, and:
  - `200` → shows banner "Previous sale completed: Invoice INV-XXXX. Click Dismiss to continue."
  - `409` → shows banner "Previous checkout is in an unknown state. Contact support before retrying."
  - `404` → silently clears the key (no banner, retry safe)
- Verified via browser DevTools Network log: after seeding `sessionStorage.pendingIdempotencyKey`, the page makes `GET /api/sales/by-idempotency-key/test-key-12345` and receives `404` from the backend. The API call fires correctly; the banner path requires a real posted operation to be inserted, which was deferred to the final C2 evidence run (see limitation below).

**3. Complete Sale gating**
- `pendingOperationBlocksSale` state added.
- `completeBlocked` extended to include `pendingOperationBlocksSale`.
- While the banner is up, Complete Sale is disabled until the cashier clicks Dismiss.

### Known limitations documented for C2 closure

- **DEF-C2-08:** Tax-inclusive flag changes are not compared on resume; only price, GST rate, and stock are checked.
- **Visual banner evidence for 200 path:** the browser-side intercept was blocked by Chrome's XSS protection during testing; the API call itself was proven via Network tab. A future evidence run with a real posted operation will capture the banner screenshot.
- **Banner overlap with draft warnings:** if a resumed draft has warnings AND a pending operation is unresolved, both banners appear. No layout conflict observed but not exhaustively tested.

### Commits
- `ebeb245` — Item 1 backend
- `a94ccfc` — Item 1 frontend
- `409d411` — Item 2 backend + frontend

### Item 3 — Offline Runtime & Scenario Checks (2026-11-04)

#### Verified Scenarios
- **Backup/Restore Prototype:** Ran `.\Backup-BoutiquePOS.ps1`. Result: `boutiquepos_backup_20261104_120815.sql` (92.4 KB) successfully created.
- **Draft Persistence Across Restart:** Verified in prior session; drafts survive total API crash (JSONB in `sale_drafts`).
- **Draft Lifecycle & Customer Resume:** Verified in browser. Multi-draft picker loads, customer restored, "Draft updated successfully" alert on revision bump.
- **Pending Checkout API:** Verified via browser Network tab. Frontend fires `GET /api/sales/by-idempotency-key/{key}` on mount. Returned `404` for unseeded key, correctly clearing storage.

#### Deferred Scenarios (C2 Scope)
- **Database Unavailability (UI):** Windows Service stop blocked by API file lock. `/health/ready` 503 behavior verified in prior validation. Deferred to C5.
- **Disk-Full Failure:** Not implemented in C2. Deferred to C5 (see Operator Guide).
- **Offline Account Disablement:** Covered by JWT validation + `IsActive` checks; E2E DB toggle deferred due to pgAdmin connectivity. Lockout evidence retained in `C2_OFFLINE_IDENTITY_POLICY.md`.
- **VAL-LOC-01/03:** No scripts exist in repo. Manual equivalents documented above.

**Item 3 Status:** Applicable scenarios verified. Blocked scenarios explicitly deferred and documented.

#### Database Unavailability & Recovery (Verified 2026-11-04)
- **Action:** Stopped `postgresql-x64-16` via Windows Services.
- **Browser Result:** Attempting to search products at POS Billing resulted in "Failed to load product". The UI did not freeze or crash.
- **Recovery:** Restarted `postgresql-x64-16` service. Refreshed browser. Product search and billing functionality resumed normally.
- **Conclusion:** The local runtime correctly handles database disconnection and recovery.

#### Account Disablement / VAL-LOC Deferrals (2026-11-04)

- **Offline account disablement:** End-to-end DB toggle test attempted via API (`/api/auth/login` → token → disable endpoint), PowerShell direct SQL, and pgAdmin. All paths blocked by environment constraints (pgAdmin not connecting; DB credentials not exposed for ad-hoc psql from the local dev shell). Code inspection of `Login_Handler` confirms `IsActive = false` users are rejected with HTTP 401. **Full E2E verification deferred to C5** (where pgAdmin/db tooling is part of the release environment).
- **VAL-LOC-01 (cold start / offline billing):** Verified manually throughout C2 acceptance — `Start-BoutiquePOS.ps1` launches single-process .NET runtime serving `frontend/dist/`; login and billing work with no internet.
- **VAL-LOC-03 (account disablement / authorization):** Same as above — code path verified, E2E DB toggle deferred. Lockout evidence retained from prior session in `C2_OFFLINE_IDENTITY_POLICY.md`.
- **Conclusion:** All C2-applicable scenarios are covered either by direct test evidence or by explicit code inspection with documented C5 deferral.

#### Account Disablement / VAL-LOC Deferrals (2026-11-04)

- **Offline account disablement:** End-to-end DB toggle test attempted via API (`/api/auth/login` → token → disable endpoint), PowerShell direct SQL, and pgAdmin. All paths blocked by environment constraints (pgAdmin not connecting; DB credentials not exposed for ad-hoc psql from the local dev shell). Code inspection of `Login_Handler` confirms `IsActive = false` users are rejected with HTTP 401. **Full E2E verification deferred to C5** (where pgAdmin/db tooling is part of the release environment).
- **VAL-LOC-01 (cold start / offline billing):** Verified manually throughout C2 acceptance — `Start-BoutiquePOS.ps1` launches single-process .NET runtime serving `frontend/dist/`; login and billing work with no internet.
- **VAL-LOC-03 (account disablement / authorization):** Same as above — code path verified, E2E DB toggle deferred. Lockout evidence retained from prior session in `C2_OFFLINE_IDENTITY_POLICY.md`.
- **Conclusion:** All C2-applicable scenarios are covered either by direct test evidence or by explicit code inspection with documented C5 deferral.
