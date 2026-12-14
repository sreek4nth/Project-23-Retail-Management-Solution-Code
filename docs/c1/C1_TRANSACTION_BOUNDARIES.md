# C1 Transaction Boundaries

Phase: C1, Trusted Financial and Security Core
Branch: phase-c1-transaction-core
Baseline commit: 9ad4db2
Status: Baseline analysis (sections 1-9) plus implemented CompleteSale design (section 10, commit 6cbe75b).

## 1. Purpose

Record every place the backend commits to the database, identify which financial
paths commit more than once, and define the target boundary for C1 atomic posting.
Required by the C1 phase post, section 11.

## 2. Evidence basis

- Static scan of backend/ (Application/ and Infrastructure/), migrations excluded.
  Result: 52 SaveChanges / SaveChangesAsync call sites.
- Direct source reading on 2026-10-24: CompleteSale_Handler.cs (commit points),
  InvoiceNumberGenerator.cs, AuditLogService.cs, and a search of all backend code
  for IAuditLogService / LogAsync callers.
- Not yet done: runtime reproduction against a live database (C1 execution step 1).
  Everything below is a source-derived finding, not a runtime-proven one.

## 3. Multi-commit financial paths

| Handler / service | Commits | Risk | Owner phase |
|---|---|---|---|
| CompleteSale_Handler + InvoiceNumberGenerator | 2 | Generator commits the sequence increment on its own. A crash between the two commits leaves a permanent invoice number gap. | C1 |
| InvoiceNumberGenerator | 1 | Reads and increments the sequence with no lock or concurrency token. Two simultaneous sales can receive the same number. | C1 |
| AuditLogService | 1 (inside try, exception swallowed) | Not called by the sale path, so sales have no audit row. Where it is used elsewhere it saves the shared context and hides failures. | C1 |
| ErrorLogs_Retry_Handler | 3 | Multi-commit, not a posting path. | C6 |
| InventorySync_RunSync_Handler | 2 | Multi-commit sync path. | C6 |
| ProductSync_RunSync_Handler | 2 | Multi-commit sync path. | C6 |

The remaining 45 handlers commit once and are accepted as they are.

## 4. Known misleading code

CompleteSale_Handler.cs line 297 carries the comment
"8. One single SaveChangesAsync - atomic commit".
This is false: the invoice number generator has already committed earlier in the
same request (line 248). Correct the comment when the atomic posting work is done.

## 5. Current CompleteSale flow (verified from source, 2026-10-24)

1. The handler validates the request and builds the sale (CompleteSale_Handler.cs).
2. Line 248: the handler calls GenerateNextInvoiceNumberAsync.
3. InvoiceNumberGenerator reads the tenant's sequence, adds 1 and calls
   SaveChangesAsync itself (commit 1). It uses no lock or concurrency token.
4. Line 298: the handler's single SaveChangesAsync saves the sale, items and
   stock movements (commit 2).
5. The sale path makes no call to the audit service. A search of Billing found
   no use of IAuditLogService or LogAsync, so completed sales write no audit row.

Elsewhere, AuditLogService.LogAsync saves the shared context and swallows every
exception.

Findings:

- A crash between commits 1 and 2 leaves a permanent invoice number gap.
- Two simultaneous sales can read the same sequence value and receive the same
  invoice number (VAL-CORE-03 risk). Only a database uniqueness index would stop
  it, and none has been confirmed.
- Sales are not audited at all. Adding a sale audit row is new behaviour and needs
  reviewer confirmation.

## 6. Failure points to reproduce (VAL-CORE-01)

| Point | Expected current behaviour (hypothesis) |
|---|---|
| Before number allocation | Nothing written. |
| After number commit, before sale commit | Sequence advanced, no invoice: number gap. |
| Two simultaneous sales | Possible duplicate invoice number. |
| After sale commit, response lost | Client may retry and double-post (no idempotency yet). |

These are hypotheses until reproduced with before/after database rows.

## 7. Target boundary (proposed, pending ADR-009)

One IDbContextTransaction per posting command, covering:

1. Operation key check (idempotency, ADR-002, later task).
2. Invoice number allocation.
3. Invoice and sale items.
4. Payment / tender.
5. Inventory movement.
6. Audit row (new for the sale path, pending reviewer confirmation).

Rules:

- Commit once at the end. Roll back on any failure.
- The generator and audit service join the caller's transaction and never commit on their own.
- If a sale audit row is required, an audit failure inside a posting transaction fails the posting (no silent swallow).
- Database uniqueness on the document number remains the final guard.

## 8. Out of scope here

ErrorLogs_Retry, InventorySync_RunSync and ProductSync_RunSync are carried to C6
and are not changed in C1.

## 9. Open items

- Confirm ADR-009 (single-transaction posting) is accepted.
- Confirm whether sales must be audited, and if so whether an audit failure fails the sale.
- Reproduce section 6 against synthetic data on boutiquepos_c1.

## 10. Update 2026-10-24: implemented design and validation status

Sections 1 to 9 describe the baseline and the original proposal. This section supersedes them where they differ.

Implemented (commit 6cbe75b), CompleteSale only:

- One transaction per sale. The handler opens it first and commits last. An early return or exception rolls back.
- InvoiceNumberGenerator no longer saves. It increments the tenant sequence with one atomic upsert inside the transaction.
- Stock is deducted by a conditional UPDATE (only if enough stock), in ProductVariantId order.
- The audit row is not part of the sale path. This is still open.

Validated on boutiquepos_c1 with synthetic data (evidence files in docs/c1/):

| Check | Result |
|---|---|
| 10 concurrent sales | all succeeded, unique consecutive numbers, no orphan rows, stock exact |
| 5 sales for 1 remaining unit | 1 success, 4 rejected, stock 0, no partial rows |
| Failure forced at the stock-movement insert | all counts, sequence and stock unchanged; next number had no gap |

Still open: first sale for a new tenant (sequence INSERT branch), other failure points, response loss and replay (Task 4),
duplicate variant lines (SaleCalculator throws; reviewer decision needed), multi-variant deadlock behaviour,
sale audit policy, stable error contract. ADR-009 is still PROPOSED.

## 11. Update 2026-10-26: validation status since section 10

This section supersedes the "Still open" list in section 10. Code is unchanged since commit 6cbe75b.

| Check (synthetic data, database boutiquepos_c1) | Result | Evidence file in docs/c1/ |
|---|---|---|
| First sale for a new tenant | INV-000001; sequence, invoice, sale and stock agree | C1_VAL_CORE_NEW_TENANT_FIRST_SALE_EVIDENCE.md |
| Ten simultaneous first sales for a new tenant | INV-000001 to INV-000010, no duplicates, no errors | C1_VAL_CORE_NEW_TENANT_CONCURRENT_FIRST_SALES_EVIDENCE.md |
| Forced failure mid-save and at commit | HTTP 500; counts, sequence and stock unchanged; no number gap | C1_VAL_CORE_01_FAILURE_INJECTION_PART2_EVIDENCE.md |
| 20 two-variant sales in opposite item orders | all HTTP 200; no deadlock; stock exact | C1_VAL_CORE_MULTI_VARIANT_CONCURRENCY_EVIDENCE.md |
| Duplicate variant lines in one sale | HTTP 500; no partial document; open defect | C1_VAL_CORE_DUPLICATE_LINE_EVIDENCE.md |

Still open:

- Duplicate variant lines: reviewer decision (reject with a clear 400, or merge) and a code change.
- Sale audit row: reviewer decision on policy.
- Response loss and replay (Task 4, idempotency).
- Error contract: unhandled errors already return JSON with an error field; sale failure messages are free text without error codes (optional improvement).
- Failure injection covered the payments insert and the stock-movement insert; the stock UPDATE and the sequence upsert were not targeted.
- ADR-009 is still PROPOSED.
