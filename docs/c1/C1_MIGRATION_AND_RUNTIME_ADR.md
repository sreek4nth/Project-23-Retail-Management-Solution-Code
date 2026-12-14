# C1 Migration and Runtime ADR

Phase: Conversion Phase C1 (Trusted Financial and Security Core)
Date: 2026-10-30
Status: DRAFT - pending [FINALIZE] decisions and reviewer acknowledgement
Decision owner: Aliya (Phase C1 engineer)
Reviewer: me2unni

---

## Purpose

Record the bounded architectural and migration decisions required by the
C1 reviewer (me2unni, 2026-10-30) before implementing:

- DEC-03 - .NET 8 to .NET 10 runtime migration
- DEC-07 - Financial-year invoice numbering
- DEC-09 - Decimal quantity and money precision

This ADR precedes implementation, per the reviewer direction:
"Select a compact, configurable invoice format and record the final decision
in the ADR before implementing the numbering migration."

---

## DEC-03 - Runtime migration to .NET 10

### Decision

Migrate the backend runtime from .NET 8.0 to .NET 10 (LTS) within C1.

### Rationale

The maintainer approved the migration in review point #5:
"Approve migration to .NET 10 within C1. Verify compatibility across EF Core,
Npgsql, authentication, migrations, APIs and existing application workflows."

.NET 10 is the current LTS at phase execution time. The application targets
net8.0 today; staying on a superseded runtime after C1 would compound the
cost of the migration into later phases with a broader test surface.

### Scope boundary

In scope:
- Backend projects (API, Application, Domain, Infrastructure, Tests)
- Package upgrade: EF Core 8 to 10, Npgsql EF provider to compatible version
- Rebuild, re-test, re-validate all 15 existing tests on .NET 10

Out of scope (per reviewer):
- Frontend Vite/React runtime unchanged
- Architecture change - no new patterns, no refactoring beyond what is required
- PostgreSQL version change - PostgreSQL 16 retained

### Migration steps

1. Branch phase-c1-transaction-core already exists.
2. Edit backend/*/*.csproj: TargetFramework -> net10.0
3. dotnet restore - accept resolvable upgrade paths; pin versions per matrix
4. dotnet build - fix compile errors
5. dotnet test (with Postgres env var) - expect 15 passed / 0 failed / 0 skipped
6. Manual smoke: start API, login, complete a sale, view invoice
7. If any test fails: diagnose. If unfixable within C1, revert TargetFramework
   change and record as Blocked - do not ship a partially migrated runtime.

### Rollback strategy

Each step is reversible via git revert. Reverting the TargetFramework and
package versions is safe; the database schema is unchanged by DEC-03.

### Verification gate

- [ ] dotnet build succeeds on net10.0
- [ ] dotnet test -> 15/0/0
- [ ] API smoke test on net10.0 passes
- [ ] No new high-severity warnings introduced

### Risks

- Serialization behaviour changes (System.Text.Json defaults) - checked in smoke test
- EF Core LINQ translation changes - covered by existing tests
- JWT validation library binding changes - smoke-tested via login

---

## DEC-07 - Financial-year invoice numbering

### Decision

Adopt financial-year-based invoice numbering with a configurable series
per business/GST registration + store + device.

### Series schema (new table invoice_series)

- Id (UUID, PK)
- TenantId (UUID, NOT NULL)
- StoreId (UUID, NOT NULL)
- DeviceId (VARCHAR(50), NULL) - NULL means store-wide series
- FinancialYear (VARCHAR(7), NOT NULL) - e.g. "2025-26"
- SeriesCode (VARCHAR(8), NOT NULL) - e.g. "INV", "GST"
- Prefix (VARCHAR(20), NOT NULL)
- CurrentNumber (BIGINT, NOT NULL, DEFAULT 0)
- Format (VARCHAR(64), NOT NULL) - e.g. "{Prefix}/{FY}/{Number:0000}"
- CreatedAt, UpdatedAt

Unique index: (TenantId, StoreId, COALESCE(DeviceId, ''), FinancialYear, SeriesCode)

### Invoice format [FINALIZE]

Proposed: {SeriesCode}/{FYshort}/{Number:0000} where FYshort = "25-26".
Example: INV/25-26/0001 (14 chars) fits the 16-char GST constraint.
Alternative: INV-2526-0001 (13 chars) if the maintainer prefers compact.

Reviewer constraint: "Keep GST invoice identifiers within the applicable
16-character constraint."

### Financial-year rollover

- Indian FY = April 1 to March 31.
- Generator reads DateTime.UtcNow converted to Asia/Kolkata, computes FY string.
- If no invoice_series row exists for current FY + series key, one is lazily
  created at first issuance with CurrentNumber = 0.
- Prior FY rows are retained indefinitely (historical immutability).

### Concurrency safety

Sequence allocation runs inside the posting transaction with a row lock:
SELECT ... FOR UPDATE on the invoice_series row, UPDATE CurrentNumber = CurrentNumber + 1,
then insert invoice. A unique index on (TenantId, InvoiceNumber) remains the
final guard. Concurrent requests serialize on the row lock; retries preserve
operation identity for idempotency.

### Gap policy [FINALIZE]

Proposed: gaps permitted on aborted transactions. If a posting begins, allocates
number N, then rolls back, N is permanently unused. This is standard for
multi-tenant SaaS with concurrent posting because retrying to reuse the number
adds lock contention, and auditors accept gaps as long as no duplicates exist
and the audit trail explains them.

Alternative (stricter): sequential-with-no-gaps requires serializing all
postings per series - unacceptable throughput cost. Not recommended.

### Backdating policy [FINALIZE]

Proposed: posting uses server current time, not client-supplied date. This
prevents merchants from backdating invoices to evade GST periods. Future
corrections should use credit notes / amendment documents, not new invoices
in a closed FY.

### Migration of existing invoice_sequences rows

- Existing rows migrated into invoice_series with FinancialYear derived from
  the row's last CreatedAt (or "2025-26" as default).
- CurrentNumber carried forward verbatim - no renumbering of issued invoices.
- Existing invoices keep their assigned InvoiceNumber - no changes.

---

## DEC-09 - Decimal precision and tax calculation

### Decision

Support decimal quantities (3 fractional digits) and decimal money
(2 fractional digits INR) with documented rounding and one authoritative
server-side calculation.

### Schema

| Column type | Precision | Rationale |
|---|---|---|
| Quantities | decimal(18,3) | 3 fractional digits per reviewer |
| Prices / amounts (INR) | decimal(18,2) | 2 fractional digits per Indian retail convention |
| Tax rates | decimal(5,2) | e.g. 18.00, 12.50 |

### Rounding rules [FINALIZE]

Proposed: MidpointRounding.AwayFromZero at the line total level, then component
allocation from the rounded line total. This matches Indian retail convention
(a rupee 100.005 rounds to rupee 100.01).

Alternative: MidpointRounding.ToEven (banker's rounding) - used in some
jurisdictions. Not recommended for Indian retail.

### Inclusive tax computation

For an inclusive-tax line at rate r:
  net = amount / (1 + r)
  tax = amount - net
Both rounded to 2 dp. The tax = amount - net form avoids the "lost paise" bug
where net + tax does not equal amount.

Example: amount 118.00 inclusive at 18% -> net 100.00, tax 18.00, total 118.00.
Example with 10% inclusive discount: amount after discount = 106.20,
net = 106.20 / 1.18 = 90.00, tax = 106.20 - 90.00 = 16.20.

### Exclusive tax computation

  net = amount
  tax = amount * r / 100
  total = net + tax

### Component allocation (CGST/SGST/IGST)

Intra-state (CGST+SGST):
  cgst = tax / 2 (round 2 dp, AwayFromZero)
  sgst = tax - cgst (residual to SGST, no lost paise)
Inter-state (IGST): igst = tax.

### Bill-level discount allocation

Proportional to line net, residual to largest line (deterministic).

### Single source of truth

All calculations live in SaleCalculator (and GstCalculator for tax decomposition).
Frontend displays server totals; it may preview but persisted values are
authoritative. Preview totals compared against server totals in regression test.

### Historical preservation

Existing posted invoices are NOT recalculated. Existing integer quantity columns
migrated to decimal(18,3) with a USING cast. Values unchanged (integers fit
exactly). Historical tax calculations remain as persisted - future calculation
corrections apply only to new postings.

### Migration steps

1. Add USING cast migration for each int quantity column -> decimal(18,3).
2. Update SaleCalculator, GstCalculator, entities, DTOs.
3. Update API request/response DTOs - integer to decimal acceptance with
   backward compatibility (accept 2 for 2.000).
4. Rebuild, re-run all 15 tests + new decimal-specific tests.
5. Add tests: 118.00 @ 18% inclusive; 10% inclusive discount; mixed exclusive
   bases; half-paise rounding; zero-payable; component allocation residual.

---

## Cross-cutting: secrets (reviewer point #7)

- appsettings.json currently contains a committed DB password and JWT signing key.
- Action: replace with placeholders, move real values to dotnet user-secrets,
  rotate the exposed credentials (new password, new JWT key), document in
  C1_DEFECT_REGISTER.md.
- Git history rewrite is not required per the reviewer: revoke/rotate is sufficient.

---

## Sign-off

| Decision | Sign-off | Date |
|---|---|---|
| DEC-03 - .NET 10 | [FINALIZE] | |
| DEC-07 - FY format and policy | [FINALIZE] | |
| DEC-09 - rounding and precision | [FINALIZE] | |

---

## References

- C1 phase post (GitHub issue #2)
- Reviewer response (me2unni, 2026-10-30)
- FD-03 rules/states
- FD-04 domain/migration
- Existing migrations: 20261026095523_C1_PostedOperations, 20261026103814_C1_SaleSnapshots
