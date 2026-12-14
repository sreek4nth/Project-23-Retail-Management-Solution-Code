# C1 Reviewer Request and Status Handover

Date: 2026-10-30
Branch: `phase-c1-transaction-core`
Predecessor: Conversion Phase C0 (accepted 2026-10-22 in Discussion #1)
Status: Awaiting Reviewer Decisions & Architectural Sign-off

---

## 1. Critical Security Finding: D-SEC-7 (Live Reproduced)

**Observation:**
The endpoint `POST /api/auth/register` is open to unauthenticated callers (allow-listed in `TenantResolverMiddleware`). It accepts any existing tenant slug and hardcodes the role to `UserRole.BoutiqueOwner`. A live call against `boutiquepos_c1` successfully created an owner account in a target tenant and returned a JWT token that granted full access to protected endpoints (`GET /api/products`).

**Decision Required:**
- **Option A:** Restrict `POST /api/auth/register` to authenticated `BoutiqueOwner` users, capping assigned roles at or below the caller's role.
- **Option C (Recommended):** Remove `POST /api/auth/register` entirely, relying on `POST /api/tenants/signup` for bootstrap tenant/owner creation and a dedicated staff-management endpoint for subsequent users.

---

## 2. Core Posting Decisions Needed

1. **D-CORE-1 (Duplicate variant lines):**
   - When a sale request contains duplicate SKU/variant lines:
     - **Option A (Recommended):** Reject with a clear `400 Bad Request` (`"Duplicate variant in sale payload"`).
     - **Option B:** Aggregate/merge quantities before stock deduction and calculation.
   - *Evidence:* `C1_VAL_CORE_DUPLICATE_LINE_EVIDENCE.md`

2. **D-CORE-2 (Sale audit trail):**
   - Should a financial audit row (`AuditLog`) be written:
     - **Option A:** Within the posting transaction (guaranteed audit atomicity).
     - **Option B:** Post-commit best-effort (audit failure does not abort sale).
     - **Option C:** Defer comprehensive audit log implementation to C5/C6.
   - *Evidence:* `C1_TRANSACTION_BOUNDARIES.md`

3. **DEC-09 (Tax & Quantity Precision):**
   - `SaleCalculator` currently supports exclusive tax with integer quantities.
   - Approving the decimal quantity and inclusive-tax model unblocks the remaining `VAL-CORE-05` test fixtures (e.g. 118 inclusive at 18%, 10% discount).

4. **DEC-03 (Runtime Migration) & DEC-07 (Series Rollover):**
   - Confirm timing of proposed migration from .NET 8 to supported target (.NET 10).
   - Confirm financial-year series format and rollover policy under contention.

5. **Secrets & Git History (D-SEC-1 to D-SEC-3):**
   - Secret rotation procedure and reviewer guidance on whether git history rewrite (e.g., `git filter-repo`) is mandatory prior to phase freeze.

---

## 3. Current Phase C1 Validation Status

| Scenario | Status | Evidence / Notes |
|---|---|---|
| **VAL-CORE-01** (Posting atomicity & failure injection) | Validated (Partial) | Traced with zero partial postings; documented in `C1_VAL_CORE_01_*.md`. |
| **VAL-CORE-02** (Idempotency key replay) | Validated | Handled via `Idempotency-Key` and `posted_operations`; replay stable. |
| **VAL-CORE-03** (Sequence / Numbering) | Validated (Partial) | Sequence rollback confirmed; FY rollover awaits DEC-07 policy. |
| **VAL-CORE-04** (Stock race & concurrency) | Validated | Last-unit race verified; prevents oversell; duplicate line needs D-CORE-1. |
| **VAL-CORE-05** (Tax & arithmetic fixtures) | Partial | Exclusive fixture passes (180 net + 20.70 tax = 200.70); inclusive Blocked on DEC-09. |
| **VAL-CORE-06** (Snapshot retention & immutability) | Validated | 4 InMemory + 1 Postgres tests pass. Snapshots survive catalog mutations. |
| **VAL-CORE-07** (Malformed inputs) | Validated | Direct API tests reject empty items, negative qty, bad enums with 400. |
| **VAL-SEC-01** (Cross-tenant isolation) | Validated | Mismatched `X-Tenant-Slug` yields 403; cross-tenant GET returns 404/empty. |
| **VAL-SEC-02** (Approvals) | Deferred | Awaiting shift/cashier limits in later phase. |
| **VAL-SEC-04** (Config & Secret scan) | Validated | Documented findings D-SEC-1 to D-SEC-12 in defect register. |

---

## 4. Test Suite Summary
- **Suite Result:** 9 Passed, 0 Failed, 2 Skipped (Postgres opt-in tests pass when connection string is provided).
- **Working Tree:** Clean on `phase-c1-transaction-core`.
