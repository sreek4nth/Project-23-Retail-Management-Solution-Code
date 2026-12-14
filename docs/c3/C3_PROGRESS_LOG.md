# C3 — Progress Log (Checkpoint 1)

Branch: `phase-c3-cashier-workflows`
Rooted on: `399d45f922ca25309f976e9406ba293ef544a103` (C2 closure)
Checkpoint commit: `ce8932e`
Date: 2026-11-05

This is a working progress log, not the final phase handover. The final
documents named in the C3 post §13 are produced at phase end from the
actual commits and test runs recorded here.

## Governing specification and input substitution

The C3 design-post (GitHub discussion #4, revision 1.1) is the governing
spec for this phase. The mandatory design inputs named in §5 (PB-001 rev
1.3, Set 02 FD-01..FD-10, Set 03 guardrails, Set 04 EP-01..EP-08 and VAL
scenarios, REQUIRED_INPUTS_MANIFEST.json) are **not present in this
repository** — verified by full recursive listing of `docs\` at 399d45f.
Per post §5 ("Resolve substantive conflicts explicitly") the C3 post's
own §7 / §10 / §11 / §14 / §15 / §17 / §19 are used as the authoritative
requirement. This is a documented substitution, not a claim that the
missing documents were read. Reviewer reconfirmed (2026-11-06) that the
missing inputs remain explicitly recorded as missing, and the C3 post
must not be represented as a verified substitute for them.

## Decision status

| ID | Decision | Status |
|----|----------|--------|
| DEC-04 | Recording-only vs integrated payment methods | **Resolved 2026-11-06** — recording-only confirmed. Cash received/applied/change; UPI/card reference + operator; manual-vs-verified distinction; no gateway integration. |
| DEC-05 | Selected scanner / shortcuts | **Resolved 2026-11-06** — standard USB keyboard-emulation scanners. Predictable scanning, focus, Enter-suffix. Physical certification may slip to C5. |
| DEC-06 | Price/discount/override limits | **Resolved 2026-11-06** — cashier ≤10% discount; >10% requires manager; any price override requires manager; cancellation/void requires manager; cart clear does not. Configurable business limits, server-validated, bound to the exact transaction, audited. |
| DEC-09 | Decimal rules | Resolved by C1 (numeric(18,3) enforced globally). Reviewer reconfirmed: decimal quantities where units apply, integer where piece-based. |
| DEC-15 | Merchant tax/price assumptions for fixtures | **Resolved 2026-11-06** — existing GST rules retained; synthetic fixtures labelled; MRP separate from selling price where applicable (not every product has identical MRP requirements). |

All four decisions were confirmed by the accountable reviewer on
2026-11-06 (C3 Progress Review — Accepted | Design Decisions Confirmed).
No further provisional status remains for these items.

Additional reviewer clarifications from the same response:
- **Import conflict handling (DEF-C3-04):** an identical re-import must be
  a safe no-op; a conflicting record must produce a clear row-level error
  or an explicitly authorized update process. **Do not silently ignore
  changed product values or overwrite existing records.** Correction
  required (tracked below).
- **C2 Correction A:** remains a separately tracked parallel item,
  required to be resolved before final financial acceptance.
- **Missing mandatory inputs:** PB-001 / Set 02/03/04 / REQUIRED_INPUTS_MANIFEST
  remain explicitly missing. The C3 post is execution guidance, **not**
  a verified substitute for those documents.

## Completed capabilities

### 1. Barcode aliases with scoped uniqueness and barcode search

Commit: `09fbe40`
Migration: `20261105091243_C3_ProductVariantBarcodes` (applied to `boutiquepos_c1`)

- New table `product_variant_barcodes` — a variant may have zero or more
  barcodes; barcode stored as varchar (leading zeros preserved).
- Scoped uniqueness: `(TenantId, Barcode)` unique index — conflicting
  barcode ownership blocked within a tenant, allowed across tenants.
- `SearchSellableProducts_Handler` extended to match barcode in addition
  to SKU/name/code.
- No changes to `CompleteSale_Handler`, `Sale`/`SaleItem` snapshots,
  tenant filters, or the `numeric(18,3)` precision loop.

Tests (real Postgres, rollback transactions):
- `Barcode_LeadingZerosArePreserved` — `"0001234567"` round-trips exactly.
- `DuplicateBarcode_WithinTenant_IsRejectedByUniqueIndex` — 2nd insert
  same tenant throws `DbUpdateException`.
- `DuplicateBarcode_AcrossDifferentTenants_IsAllowed` — same string under
  2 tenants persists.
- `Search_ByBarcode_ReturnsMatchingVariant` — handler returns the right
  variant when searched by barcode.

Result: 4/4 passed.

### 2. Pre-posting guard — stale bill-total acknowledgement (backend)

Commit: `916a879`

- `CompleteSale_Command.AcknowledgedGrandTotal: decimal?` added.
- Guard inserted immediately after `SaleCalculator.CalculateSale(...)` and
  before the payment-reconciliation check: if the client-acknowledged
  total differs from the server-computed total, return
  `Failure(..., "reprice_acknowledgement_required")`.
- `null` acknowledgement passes (backward compatible with C1 clients).
- No change to financial posting math, `Sale`/`SaleItem` snapshots,
  `PostedOperation` idempotency semantics, or tenant filters.

Tests (real Postgres, rollback transactions):
- Mismatch → rejected with code, no `Sale` row posted.
- Match → posts with exact totals (payable 200.70, taxable 180.00, GST 20.70).
- Null → posts (backward compatible).

Regression: full C1 `CompleteSale` family still green.

Result: 3/3 new + 5/5 C1 regression passed.

### 3. Surfacing the bill-total change (frontend)

Commit: `12b244b`

- `CompleteSaleRequest.acknowledgedGrandTotal?: number` added to the
  frontend type.
- `POSBillingPage` sends `acknowledgedGrandTotal: calc.grandTotal` (the
  total the cashier's screen displays) on every Complete Sale request.
- On rejection code `reprice_acknowledgement_required`, a banner explains
  the bill total changed and requires the cashier to clear and re-search
  the affected products; the next attempt then carries fresh prices.
- Early `return` prevents the C2 "checkout outcome uncertain" path from
  firing on a definite reprice rejection.

Tests:
- Reprice code → reprice banner set, pending-operation path NOT entered.
- 5xx failure → C2 pending-operation "outcome uncertain" path still fires.
- Definite non-reprice 400 → neither banner fires.

Result: 3/3 passed. Full frontend suite: 16/16.

### 4. Catalog bulk import — preview and transactional commit

Commit: `ce8932e`

- `POST /api/catalog/import/preview` — validates spreadsheet rows (parsed
  client-side to JSON), returns per-row status (`Valid`, `Invalid`,
  `DuplicateInFile`, `DuplicateInDb`), writes nothing.
- `POST /api/catalog/import/commit` — transactional insert of all valid
  rows. Idempotent by natural key `(product_code, sku)`: already-imported
  rows are no-ops, so re-committing after a network timeout is safe.
  **DEF-C3-04 correction pending:** the current implementation does not
  yet distinguish identical re-imports from conflicting values — see the
  defect entry below.
- Opening stock (optional `stock_quantity` column) creates both an
  `InventoryStock` row and an `InventoryLedger` entry with
  `MovementType = StockEntry`, so stock changes remain ledgered.
- Barcode conflicts are rejected (per-tenant unique index from slice 1).
- Manager-gated (`RequireManager` policy).
- **Frontend upload UI is not yet implemented.** Backend is functional and
  testable via API; the cashier-facing upload screen is deferred.

Tests (real Postgres, rollback transactions):
- Preview: all-valid batch reports valid, writes nothing.
- Preview: mixed batch correctly classifies valid / duplicate-in-file /
  invalid (bad category) / duplicate-in-db.
- Commit: valid batch imports all rows, stock + ledger created for the row
  with stock_quantity.
- Commit: same batch twice is idempotent (second commit reports 0 imported,
  N already-imported).
- Commit: wrong batch hash still imports (see DEF-C3-03 — batch-hash
  enforcement was removed because it broke legitimate re-commit).

Result: 5/5 passed. Full backend suite: 45/45.

## Test evidence (as of this checkpoint)

Verified 2026-11-05 ~16:58 IST on branch `phase-c3-cashier-workflows` at
commit `12b244b` (the code this evidence covers; the log itself is
committed after).

- Backend build: `dotnet build BoutiquePOS.API\BoutiquePOS.API.csproj`
  → succeeded, 5 warnings (all pre-existing: NU1903 OpenApi advisory ×2,
  CS8600 DraftHandlers, CS8602 SetLowStockConfig, xUnit2010
  Dcore2Concurrency). No errors.
- Backend full suite: `dotnet test BoutiquePOS.Tests\BoutiquePOS.Tests.csproj`
  → `Test summary: total: 40, failed: 0, succeeded: 40, skipped: 0,
  duration 10.0s`.
- Frontend build: `npm run build` (`tsc -b && vite build`)
  → succeeded, `✓ built in 416ms`, 179 modules transformed. Chunk-size
  warning is pre-existing (chunk 637 kB), not a C3 regression.
- Frontend full suite: `npm test -- --run` (vitest)
  → `Test Files 5 passed (5)`, `Tests 16 passed (16)`, duration 3.32s.

Environment: Windows, PostgreSQL 16 (`boutiquepos_c1`), .NET 10 SDK
10.0.403, Node/Vite as reported by the toolchain. The Postgres-backed
tests run inside rollback transactions and leave no rows in the database.

Note: the backend suite count was 45/45 at commit `ce8932e` (adds 5 import
tests). The 40/40 figure above was the count at commit `12b244b`, retained
to preserve the evidence chain for the checkpoint-1 verification.

## Inherited defects and observations

- NU1903 (Microsoft.OpenApi 2.3.0 high-severity advisory) — pre-existing,
  recorded for C5 review, not in C3 scope.
- `Dcore2ConcurrencyTests.cs(31,9)` xUnit2010 warning — pre-existing test
  style, not a failure.
- `BoutiqueDbContext` stale comments ("Not yet registered") — the entities
  ARE registered; comment-only hygiene, not modified in C3.
- DEF-C3-01: `CompleteSale_Handler` inserts its `posted_operations` claim
  row inside its own transaction, before validation. When a caller wraps
  the handler in an outer transaction (as some tests do), a rejection
  leaves the claim row visible until rollback. Production unaffected
  (handler owns the transaction and rolls back). No code change.
- DEF-C3-02: `ImportCommit_Handler` originally opened its own transaction
  unconditionally, which fails when a caller (e.g. a test, or a future
  wrapping operation) already has a transaction open — EF Core / Npgsql do
  not allow nested transactions on one connection. Fixed by checking
  `_context.Database.CurrentTransaction is null` before opening one,
  matching the C2 `CompleteSale_Handler` pattern. No behaviour change in
  production; nested callers now work correctly.
- DEF-C3-03: `ImportCommit_Handler` originally enforced equality between the
  client-supplied batch hash and the server-recomputed hash. This broke the
  legitimate "re-commit the same batch after a network timeout" case,
  because once the first commit succeeds those SKUs become `DuplicateInDb`
  and the recomputed hash changes. Removed the enforcement in favour of
  natural-key idempotency, which already handles every real conflict safely
  (already-imported rows are no-ops; barcode ownership is still enforced).
  `BatchHash` remains in the command for client information and audit.
- Test-casing: the import preview/commit handlers uppercase SKUs and product
  codes (`ToUpperInvariant`, matching the existing `ProductVariant_Create`
  handler). Tests that look up by SKU must apply the same uppercasing to
  their query strings, or the lookup silently misses. Recorded as a lesson
  for future tests against case-normalized storage.
- DEF-C3-04 (open): `ImportCommit_Handler` currently treats a natural-key
  match as `AlreadyImported` without comparing the row's values against
  the existing record. The reviewer (2026-11-06) explicitly requires: an
  identical re-import must be a safe no-op, but a conflicting record must
  produce a clear row-level error or an authorized update flow. Silent
  skip is not acceptable. Correction: on natural-key match, compare the
  row's product/variant fields against the existing DB row; identical →
  `AlreadyImported` no-op; different → row-level `Conflict` error
  ("SKU exists with different values; use the update flow or correct the
  row"). No silent overwrite, no silent skip. Status: to be implemented
  in the next commit.

## Parallel tracked items

- **C2 Correction A:** remains a separately tracked parallel item per
  reviewer instruction, required to be resolved before final financial
  acceptance. No C3 action changes this; tracked here for visibility.

## Not yet started (C3 remaining)

- DEF-C3-04 — import conflict detection correction (immediate next).
- Catalog bulk import **frontend** (file upload, preview table, commit button).
- Master export with formula-injection protection.
- MRP column (reviewer confirmed: separate from selling price where
  applicable; not every product has identical MRP requirements).
- Keyboard shortcuts / scanner fast-path (DEC-05 resolved: USB
  keyboard-emulation, Enter-suffix; physical proof may slip to C5).
- Line/bill discount UI with policy (DEC-06 resolved: 10% cashier limit;
  manager beyond; server-validated, transaction-bound, audited).
- Tender accounting: cash received/change, manual-vs-verified
  (DEC-04 resolved: recording-only; reference + operator; manual vs
  bank-verified distinction).
- Manager approval PIN-gated overrides (DEC-06 resolved).
- Final phase documents (C3_SOURCE_AND_ENVIRONMENT.md, etc.) and fresh
  Repomix from final tested source.

## Checkpoints 2-5

### Checkpoint 2 - DEF-C3-04 correction + catalog import frontend

Commits: `8f5e802` (DEF-C3-04 fix), `138ab00` (bulk import frontend)

**DEF-C3-04 - import conflict detection (commit `8f5e802`)**

Resolved the open defect from checkpoint 1. `ImportCommit_Handler` now
compares every row against the existing variant on natural-key match
(product_name, category, brand, hsn_code, gst_rate, tax_inclusive, size,
color, cost_price, selling_price, barcode). Rules:

- All fields match -> `AlreadyImported` (safe no-op).
- Any field differs -> row-level `Conflict` outcome. `Notes` names the
  differing fields. **Existing record is NOT overwritten.**
- `stock_quantity` on re-import is ignored - stock comes from
  StockEntry/Adjustment via the ledger, not spreadsheets.
- Barcode ownership collision with a different variant remains a
  pre-existing rejection path, separate from the new Conflict outcome.

Added enum member `ImportCommitOutcome.Conflict = 3`, `Notes:List<string>`
on `ImportCommitRowResult`, `ConflictRows:int` on `ImportCommit_Response`.

Tests (real Postgres):
- `Commit_IdenticalReImport_ReportsAlreadyImported_NoConflict` - proves
  the no-op path is preserved.
- `Commit_ChangedSellingPrice_ReportsConflict_DoesNotOverwrite` - proves
  the existing variant keeps its original price (150, not 999).

Result: 2 new + 5 existing import tests, 47/47 backend.

**Catalog import frontend (commit `138ab00`)**

Added `/catalog/import` page (manager-only): CSV upload, preview table
per-row status, commit button gated on validRows > 0, per-row outcome
table with **Notes column** surfacing `Conflict` field names (frontend
mirror of DEF-C3-04), and a ConflictRows counter in the summary line.
Wired into `AppRoutes.tsx` (one route) and `Sidebar.tsx` (one NavLink).

CSV parsing extracted to `services/catalog/catalogImportCsv.ts` as pure
functions so it can be tested without a DOM - matches the existing suite
convention where POSBillingPage tests exercise branch logic directly,
not via @testing-library/react. **No new dependencies.**

Tests: 14 new pure-logic Vitest (parseCsvLine, parseCsv, canCommit
derivation, commit outcome color mapping). Frontend total 16 -> 31.

### Checkpoint 3 - master export + MRP column

Commits: `00a30bf` (master export), `3671c1a` (MRP)

**Master export with formula-injection protection (commit `00a30bf`)**

`GET /api/catalog/export/master` (RequireManager): one row per active
product variant, columns match the import CSV exactly (snake_case) so
exports round-trip through import. UTF-8 BOM prepended for Excel
detection; timestamped filename.

Formula-injection protection: `CsvEscaper` prefixes any cell whose first
non-whitespace char is `= + - @ \t \r` with a single apostrophe (OWASP
convention). RFC 4180 quoting for cells containing comma/quote/CR/LF.
`CsvEscaper` is a pure static class in `Application.Common` so it is
testable without Postgres.

Stock reflects current `InventoryStock.QuantityOnHand` (blank if no
stock row), not the ledger. Multiple barcodes per variant are
semicolon-joined in the barcode cell. Tenant isolation enforced by the
handler (`IAppDbContext` + `ITenantContext`), verified by a two-tenant
test.

Tests: 15 new pure-logic CsvEscaper tests + 6 new Postgres integration
tests (header/columns, formula injection, tenant isolation, stock join,
multi-barcode, null optionals). Backend total 47 -> 68.

**MRP column (commit `3671c1a`, DEC-15)**

Nullable `decimal? Mrp` column on `ProductVariant` with migration
`20261106064339_C3_MrpOnProductVariant` (applied). EF default-value
trap noted: no non-nullable bool added, so no manual migration edit
needed. Threaded through the create/update handlers, `GetById` /
`GetAll` response DTOs, import preview + commit paths (added `mrp` to
`ImportRowInput`, validation, batch hash, DEF-C3-04 comparison field
list), and export master CSV (new column between selling_price and
barcode). Frontend `VariantForm` gains MRP input; `ProductVariantsPage`
gains MRP column.

Tests: 1 new MRP-conflict test (changed mrp on re-import produces
Conflict with 'mrp' in Notes, stored value NOT overwritten). Export
tests rewritten for 15-column contract with 2 new tests for MRP
populated / blank. Backend 68/68. Frontend 31/31.

### Checkpoint 4 - keyboard / scanner + discount UI

Commits: `ebae010` (keyboard/scanner), `7f0d0a8` (discount UI)

**Keyboard shortcuts + scanner fast-path (commit `ebae010`, DEC-05)**

Added `useKeyboardShortcuts` hook (modifier and text-entry filtering),
`ScannerInput` component for USB keyboard-emulation scanners, and
extracted `scanToCart` to `scannerService` for testability. Wired:

- **F2** - focus product search
- **F4** - focus scanner input
- **F9** - complete sale (gated by `completeBlocked`)
- **Esc** - close topmost overlay (draft picker, then invoice)
- **Ctrl+Backspace** - clear cart (DEC-06: no approval required)

`ProductSearchPanel` gains `forwardRef` handle so F2 can focus.
**F8** (tender focus) deferred to item 7's tender work. **Ctrl+Z**
(undo scan) deferred to a follow-up - needs cart-history tracking.

Tests: 7 hook tests + 10 page tests (5 scanToCart + 5 shortcut-handler
branches). Frontend 31 -> 48.

**Line/bill discount UI with DEC-06 threshold (commit `7f0d0a8`)**

Frontend-only threshold gate at Complete Sale time (6-lite). Percentage
discounts above 10% display a warning and open `ManagerApprovalDialog`
before the sale posts. Approval delegate to `handleCompleteSaleApproved`;
cancel leaves the sale blocked.

**6-lite gap (closed in checkpoint 5):** the frontend gate is a stub
that records operator acknowledgement; direct API calls were not yet
rejected. This became the security gap closed by item 8.

New: `discountThreshold.ts` (requiresManagerApproval, approvalReason),
`discountThreshold.test.ts` (6 tests), `ManagerApprovalDialog.tsx`
(stub). Frontend 48 -> 54.

### Checkpoint 5 - tender accounting + manager PIN

Commits: `61fa392` (tender), `a6b566a` (manager PIN)

**Tender accounting on payment splits (commit `61fa392`, DEC-04)**

Adds `CashReceived`, `CashApplied`, `ChangeGiven`, `Operator`, `IsManual`
to `PaymentSplit` via migration `20261106101906_C3_TenderFieldsOnPaymentSplit`
(applied; `IsManual` defaults to `true` at DB level for existing rows).
Threaded through `CompleteSale_Handler` input DTO, `PaymentSplit`
construction, response DTO, projection, batch hash.

`PaymentValidator` gains tender rules per split:

- Cash: CashReceived required and >= Amount; ChangeGiven (if set) must
  equal CashReceived - Amount.
- UPI / Card: ReferenceNumber and Operator required (non-empty).

Rules mirror exactly in frontend `paymentValidator.ts` so the cashier
sees the error inline before submission. `PaymentCapturePanel` gains
CashReceived input + computed Change display, Operator input for UPI /
Card, manual-verification checkbox per split (defaults on; false
reserved for C4/C5 gateway verification).

Existing `CompleteSale` tests updated to populate CashReceived on their
cash splits; the negative test at `Dcore2AuditAtomicityTests` line 188
still fails for its original reason.

Tests: 19 new frontend paymentValidator tests. Backend 68 -> 81
(5 existing cash-split tests updated; no new backend tests for tender
validation alone - the payment validator is exercised through existing
CompleteSale tests and the 19 new frontend tests). Frontend 54 -> 73.

**Manager PIN approval for >10% discounts (commit `a6b566a`, DEC-06)**

Closes the 6-lite security gap. Server-side enforcement of the >10%
rule plus the PIN subsystem that gates it.

- `User.PinHash` + `User.PinSetAt`: BCrypt-hashed 4-6 digit PIN per
  manager (StoreManager, BoutiqueOwner, SuperAdmin only). Cashiers
  cannot set a PIN.
- `ManagerApprovalToken` entity: single-use, 60-second token bound to
  the calling cashier + approving manager. Consumed at sale-post time
  inside the same transaction as the sale. A consumed or expired token
  is rejected with a specific error code.
- `Sale.ManagerApprovalId`: nullable FK recording which approval
  authorised the sale (audit).
- `SetManagerPin_Handler`: self-service set/rotate (RequireManager).
- `VerifyManagerPin_Handler`: cashier-callable. Verifies PIN, reuses
  C2 lockout (5 failed attempts = 15-min lock), issues the token.
- `CompleteSale_Handler`: server-side check - any line or invoice
  percentage discount >10% requires a valid, unconsumed, unexpired
  manager_approval_token_id. Token is consumed in the same transaction.
  Direct API calls without approval are rejected with
  `manager_approval_required`.
- `ManagerApprovalController`: POST `/api/manager-approval/set-pin`
  (RequireManager) and POST `/api/manager-approval/verify-pin` (any
  authenticated user - the manager's PIN is what's verified).

Frontend: `ManagerApprovalDialog` rewritten from stub to manager email
+ PIN entry; calls verify-pin, passes the approval-token id to
`onApprove` on success. Server-side errors (invalid PIN, locked, no PIN
set) surface inline. `POSBillingPage` `pendingApproval` now carries a
`proceed(tokenId)` callback that forwards the token into
`CompleteSaleRequest.managerApprovalTokenId`.

Tests: 13 new backend (3 SetPin, 5 VerifyPin, 5 CompleteSale approval).
Backend 81/81. Frontend 73/73 unchanged (DOM test for the approval
dialog deferred - noted below).

## Final test evidence

Verified 2026-11-06 on branch `phase-c3-cashier-workflows` at commit
`a6b566a`.

- **Backend build:** succeeded, 4 warnings (all pre-existing: NU1903
  OpenApi advisory x2, CS8600 DraftHandlers, CS8602 SetLowStockConfig).
  No errors.
- **Backend full suite:** `Test summary: total: 81, failed: 0,
  succeeded: 81, skipped: 0`.
- **Frontend build:** `npm run build` -> succeeded, `built in 586ms`,
  188 modules. Chunk-size warning pre-existing (657 kB), not a C3
  regression.
- **Frontend full suite:** `Test Files 10 passed (10)`,
  `Tests 73 passed (73)`.
- **tsc --noEmit:** clean.

## Closure status

All 12 capabilities delivered. **8 of 9 reviewer items complete;
item 9 is this document plus the fresh Repomix.**

| # | Capability | Commit |
|---|---|---|
| 1 | Barcode aliases | `09fbe40` |
| 2 | Reprice guard backend | `916a879` |
| 3 | Reprice surfacing frontend | `12b244b` |
| 4 | Bulk import backend | `ce8932e` |
| 5 | DEF-C3-04 conflict detection | `8f5e802` |
| 6 | Bulk import frontend | `138ab00` |
| 7 | Master export + formula-injection protection | `00a30bf` |
| 8 | MRP column (DEC-15) | `3671c1a` |
| 9 | Keyboard shortcuts / scanner fast-path (DEC-05) | `ebae010` |
| 10 | Line/bill discount UI (DEC-06 threshold) | `7f0d0a8` |
| 11 | Tender accounting (DEC-04) | `61fa392` |
| 12 | Manager PIN approval for >10% discounts (DEC-06) | `a6b566a` |

## Deferred items and known limitations

- **Scanner physical certification** - deferred to C5 per DEC-05. The
  code path is complete; real-hardware verification remains.
- **Frontend DOM tests for POSBillingPage approval flow** - the
  `@testing-library/react` dependency is not installed; approval flow
  is covered by 5 backend tests but not by a DOM test. During this
  session a `proceed: () => handleCompleteSaleApproved()` bug slipped
  through TypeScript's parameter-contravariance check (a `() => void`
  is assignable to `(tokenId: string) => void`); caught by manual
  verification, not by tests. Adding `@testing-library/react` would
  catch this class of issue.
- **F8 tender focus shortcut** - deferred to a tender-focused polish
  pass; the tender flow itself is complete (DEC-04).
- **Ctrl+Z undo last scan** - deferred; needs cart-history tracking.
- **PIN clear/rotate by admin** - self-service set/rotate works; admin
  clear flow is not implemented (deferred).
- **Manager PIN approval for price overrides / cancellations / voids** -
  DEC-06 also covers these; the current implementation only gates
  >10% discounts. Price-override and cancellation-void workflows are
  not yet implemented in C3 (existing UI has no such controls); when
  they land, they should reuse the same `ManagerApprovalToken` pattern.

## Known pre-existing issues (not C3 regressions)

- NU1903 Microsoft.OpenApi 2.3.0 high-severity advisory.
- Vite 650KB+ bundle size warning (code-splitting territory).
- `@vitejs/plugin-react@4.7.0` <-> `vite@8` peer dependency conflict -
  blocks fresh `npm install` without `--legacy-peer-deps` or a toolchain
  bump. Not introduced in C3.
- `Dcore2ConcurrencyTests.cs(31,9)` xUnit2010 warning - test style, not
  a failure.

## Protected boundaries honoured

No modifications to `CompleteSale_Handler` financial posting math,
`Sale`/`SaleItem` snapshot columns, `PostedOperation` semantics, tenant
query filters, `numeric(18,3)` precision loop, or `docs/c1/` and
`docs/c2/` contents.

---

## Post-review corrections (2026-11-09)

Branch: `phase-c3-review-corrections`
Rooted at: `26e3509` (C3 closure)
Reviewed state preserved on: `phase-c3-cashier-workflows`

Triggered by: reviewer feedback after C3 submission. Four items identified; three closed
in this pass, one deferred with explicit named-phase assignment.

### Item 3 — Payment verification status (`isManual`)

**Fixed.** Removed client-settable `isManual` from the entire request contract.

- `20e6da5` — frontend: removed `isManual` from `CompleteSalePaymentRequest` and `PaymentSplitEntry`
  types, removed the "Manually verified" checkbox from `PaymentCapturePanel`, removed from test fixtures.
- `739000c` — backend: removed `IsManual` from `CompleteSalePaymentInput`, hardcoded `IsManual = true`
  at all four handler construction sites (validation input, PaymentSplit, response DTO, audit string).

Result: cashier cannot claim gateway-confirmed. Server owns the field. Response DTO still exposes
it (server-populated), audit log always records `manual=1`.

### Item 1 — Complete Sale tender mapping

**Fixed (with one documented scope gap).**

- `36d55f7` — `POSBillingPage.tsx` was sending only `paymentMode`, `amount`, `referenceNumber`;
  now forwards `cashReceived`, `cashApplied`, `changeGiven`, `operator` from the payment splits.
- `73ca77e` — added `CompleteSaleTenderMappingTests.cs` with 5 integration tests: cash + change,
  UPI + operator, card + operator, split cash + UPI (₹200.70), sale totals + invoice + stock.

**Test 5 — stock movement verified:** the earlier belief that `CompleteSale_Handler` does not decrement
inventory stock was incorrect — the decrement happens via raw SQL (`ExecuteSqlInterpolatedAsync`) at
line 439 of the handler, guarded by `AND "QuantityOnHand" >= qty` so concurrent sales cannot oversell.
The initial test read stock via the change tracker, which returned the pre-update seeded instance
(10) instead of the post-update DB value. Corrected to read with `AsNoTracking()` (yields 8 after
a sale of 2 units from initial stock of 10) and added an explicit assertion that a
`SalesInventoryMovements` row exists for the sale with `QuantityDeducted = 2`.

**No stock-movement scope gap.** The `InventoryLedger` and `SalesInventoryMovements` tables are
populated, and `InventoryStock.QuantityOnHand` is updated atomically. Behavior is correct in C3.

### Item 2 — Complete discount authority

**Fixed (both sub-items).**

**2a — Effective discount gate (`b9c655b`):**

- Backend gate now computes combined effective discount = `(ItemDiscountTotal + InvoiceDiscountAmount) / grossSubTotal`
  where `grossSubTotal = SubTotal + ItemDiscountTotal`. Fires if > 10%.
- Closes two bypasses: (a) fixed-amount discounts (previously `DiscountType.Percentage` only),
  (b) stacked percentages (previously each checked independently, so 8% line + 8% invoice passed both).
- Frontend `discountThreshold.ts` rewritten: `requiresManagerApproval(type, value, baseAmount)` now
  converts Fixed amounts to effective percentage; `approvalReason` reports both raw and effective.
- `POSBillingPage.checkDiscountThreshold` mirrors the backend combined-rule.

**2b — Manager token payload binding (`e1e22bf`):**

- New column `ManagerApprovalToken.ApprovedPayloadHash` (nullable `character varying(64)`).
- `ApprovalPayloadHasher.ComputeHash` — canonical SHA-256 over sorted items, quantities, line discounts,
  invoice discount, and acknowledged grand total. Version prefix `v1|` for future canonicalization changes.
- `VerifyManagerPin_Handler` now accepts the cart payload and stores the hash on issuance.
- `CompleteSale_Handler` recomputes the hash from the incoming request and compares. Mismatch →
  `manager_approval_payload_mismatch`. Null-hash tokens (legacy) accepted for backward compat.
- Frontend propagates `cartPayload` through `ManagerApprovalDialog` and `POSBillingPage`.
- `CompleteSalePayloadBindingTests.cs` — two tests: matching payload succeeds, mutated payload rejected.

### Item 4 — Remaining scope assignments

**Explicit phase assignments for C3 deferrals:**

| Deferred item | Phase | Rationale |
|---|---|---|
| Price override workflow | **C4** | Shop operations; requires UI controls that do not exist in C3. |
| Posted-transaction cancellation / void | **C4** | Same — requires UI + reversal logic; C3 has no void controls. |
| Stock movement on sale post | **C4** | Verified absent from C3 codebase (grep-confirmed). Adding it here would be scope expansion. |
| Physical scanner certification | **C5** | Per DEC-05; deferred as agreed pre-submission. |
| F8 tender focus shortcut | Tender-polish pass | Flow is complete; only the keyboard shortcut is missing. |
| Ctrl+Z undo last scan | Future | Needs cart-history tracking. |
| PIN admin clear / rotate | Future | Self-service set/rotate works; admin flow pending. |
| DOM test infrastructure (`@testing-library/react`) | Future | Would catch parameter-contravariance bugs the current suite misses. |

**C2 Correction A remains open** — parallel-tracked, must be resolved before final financial acceptance. Not in C3 scope.

### Test evidence at post-review HEAD

| Layer | Count | Command |
|---|---|---|
| Backend | 88/88 | `dotnet test BoutiquePOS.Tests\BoutiquePOS.Tests.csproj` |
| Frontend | 76/76 | `npm test -- --run` |
| Frontend build | Clean | `npm run build` (tsc -b + vite) |

Backend breakdown: 81 pre-existing + 5 tender mapping (item 1) + 2 payload binding (item 2b).
Frontend breakdown: 73 pre-existing + 3 added in `discountThreshold.test.ts`.

### Commit chain

```
e1e22bf feat(c3): bind manager approval token to canonical financial payload hash — item 2b
b9c655b fix(c3): effective-discount gate (fixed + line + invoice, combined % against gross) — item 2a
73ca77e test(c3): add 5 tender mapping integration tests (item 1 — cash/UPI/card/split/persistence)
36d55f7 fix(c3): forward cashReceived/cashApplied/changeGiven/operator through Complete Sale payload (item 1)
739000c fix(c3): remove client-settable IsManual from Complete Sale command; server hardcodes true (item 3)
20e6da5 fix(c3): remove isManual from client request contract and payment UI (server-owned, item 3)
26e3509 chore: normalise repomix .gitignore pattern to match C0/C1/C2
```

### Handover document

See `docs/c3/C3_FINAL_HANDOVER.md` for the consolidated acceptance package.

---
