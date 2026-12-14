# C1 Implementation and Migrations

Phase: Conversion Phase C1 (Trusted Financial and Security Core)
Date: 2026-10-30
Branch: `phase-c1-transaction-core`
Status: Implemented and Verified against synthetic database `boutiquepos_c1`

---

## 1. Architectural Changes Implemented

### 1.1 Single-Transaction Posting Boundary (ADR-009)
- **Inherited Problem:** In C0, sales posting involved multiple separate `SaveChangesAsync` calls. An intermediate failure left half-saved records, dangling invoice numbers, or unsynchronized stock counts.
- **Implementation:** `CompleteSale_Handler` now wraps the entire posting lifecycle inside a single database transaction.
- **Atomicity:**
  - Sequence generation no longer commits independently; the next number is allocated within the caller transaction.
  - Stock deduction uses conditional atomic updates. If any variant has insufficient stock, the handler exits early, and disposing the transaction rolls back all staged entities.
  - All entities are committed together in one final `SaveChangesAsync` followed by `transaction.CommitAsync()`.

### 1.2 Idempotency and Operation Fingerprinting (ADR-002)
- **Implementation:** Added the `posted_operations` table with a composite unique index on `(TenantId, OperationKey)`.
- **Flow:**
  1. Clients supply an optional `Idempotency-Key` header (8-64 alphanumeric characters).
  2. The canonical request payload is fingerprinted using SHA-256 (`ComputeFingerprint`).
  3. Inside the transaction, an initial pending operation record is inserted.
  4. Once posting commits, the JSON response is stored in `ResponseJson`.
  5. Subsequent requests with the same key and identical payload return the stored response with `IsReplay: true`.
  6. Reusing an existing key with altered payload content returns a conflict failure.

### 1.3 Immutable Historical Snapshots (ADR-005)
- **Inherited Problem:** Legacy invoice retrieval dynamically joined active catalog tables. If a merchant renamed a product or changed customer details, past invoices retroactively displayed the mutated data.
- **Implementation:**
  - `sale_items` now has: `ProductNameSnapshot`, `ProductCodeSnapshot`, `SkuSnapshot`, `HsnCodeSnapshot`, `SizeSnapshot`, `ColorSnapshot`.
  - `invoices` now has: `SnapshotCapturedAt`, `CustomerNameSnapshot`, `CustomerMobileSnapshot`, `CustomerAddressSnapshot`.
  - At posting time, `CompleteSale_Handler` freezes master values into these snapshot columns.
  - `GetSaleById_Handler` reads exclusively from snapshots. Missing snapshots render `Snapshot unavailable` rather than corrupting history.

### 1.4 Duplicate Variant Line Protection (D-CORE-1)
- **Inherited Problem:** Duplicate variant lines crashed EF Core with an unhandled 500 due to tracking collisions.
- **Implementation:** `CompleteSale_Validator` now rejects duplicates:
  `.Must(items => items == null || items.Select(i => i.ProductVariantId).Distinct().Count() == items.Count)` with message "Duplicate product variant lines in a sale are not permitted."
- **Behavior:** Returns `400 Bad Request` with a clean message. Tested by `CompleteSaleValidatorTests` (3 tests).

### 1.5 Transaction Scope Composition (fixed 2026-10-30)
- **Inherited problem:** Handler unconditionally opened a transaction. Inside a caller-owned transaction, EF Core threw: `The connection is already in a transaction and cannot participate in another transaction`.
- **Fix:** Handler joins an existing transaction if one is present (`CurrentTransaction is null ? BeginTransactionAsync(...) : null`). Commit/rollback guarded with `if (transaction is not null)`.
- **Evidence:** Commit `727205b`. All 3 PostgreSQL integration tests now pass.

---

## 2. Migrations

### 2.1 `20261026095523_C1_PostedOperations`

Adds `posted_operations` table for idempotency:
- `Id`, `TenantId`, `OperationKey`, `OperationType`, `RequestFingerprint`, `ResponseJson`, timestamps
- Unique index `(TenantId, OperationKey)` enforces idempotency at database level

### 2.2 `20261026103814_C1_SaleSnapshots`

Adds immutable snapshot columns:

**`sale_items` (6 columns):** `ProductNameSnapshot`, `ProductCodeSnapshot`, `SkuSnapshot`, `HsnCodeSnapshot`, `SizeSnapshot`, `ColorSnapshot`

**`invoices` (4 columns):** `SnapshotCapturedAt`, `CustomerNameSnapshot`, `CustomerMobileSnapshot`, `CustomerAddressSnapshot`

All 10 columns verified present in the migration's `Up` and `Down` bodies.

---

## 3. Test Coverage

`BoutiquePOS.Tests` - 15 tests, all passing on 2026-10-30:

| Class | Tests | Purpose |
|---|---|---|
| `CompleteSaleValidatorTests` | 3 | D-CORE-1 duplicate-line rejection |
| `CompleteSaleSnapshotPostgresTests` | 1 | D-CORE-4 snapshot capture (PostgreSQL) |
| `GetSaleByIdSnapshotTests` | 2 | Read-path snapshot survival + fallback |
| `GetSaleByIdSnapshotPostgresTests` | 1 | Snapshot round-trip through PostgreSQL |
| `InvoiceNumberGeneratorTests` | 2 | Sequence allocation + rollback |
| `SaleCalculatorFixtureTests` | 3 | FD-03 arithmetic fixtures |
| `TenantIsolationTests` | 3 | Cross-tenant read prevention |

**Result:** 15 passed / 0 failed / 0 skipped.
**Evidence:** `docs/c1/C1_POSTGRES_TESTS_EXECUTED.txt`.

---

## 4. Amended Scope (reviewer direction, 2026-10-30)

The following are approved by the reviewer but **not yet implemented** at time of writing:

| Item | Direction | Status |
|---|---|---|
| D-SEC-7 - remove `/api/auth/register` | Option C - cannot be carried into a release | OPEN |
| D-CORE-2 - audit event inside sale transaction | Option A | OPEN |
| D-CORE-1 - frontend validation | Backend authoritative; frontend must also reject | OPEN |
| DEC-09 - decimal quantities + inclusive tax | Approved with direction | OPEN - see ADR |
| DEC-03 - .NET 10 migration | Approved within C1 | OPEN - see ADR |
| DEC-07 - FY invoice numbering | Approved; ADR required first | OPEN - see ADR |
| D-SEC-1/D-SEC-2 - committed secrets | Rotate + user-secrets; no history rewrite required | OPEN |

See `C1_MIGRATION_AND_RUNTIME_ADR.md` for planned implementation of DEC-03/07/09.
