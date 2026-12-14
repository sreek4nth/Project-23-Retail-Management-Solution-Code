# C1 After-Fix Evidence: CompleteSale Transaction and Concurrency

**Date:** 2026-10-24  
**Branch:** `phase-c1-transaction-core`  
**Environment:** Windows 11, .NET 8.0.426, PostgreSQL 16  
**API:** `http://localhost:5210`  
**Database:** `boutiquepos_c1` — synthetic test data only  
**Tenant:** `test-a`  
**Purpose:** Record observed results after implementing atomic invoice-number allocation and transaction-based sale posting.

## 1. Scope and Evidence Boundaries

This document records after-fix observations. The original `C1_VAL_CORE_BASELINE_EVIDENCE.md` remains the historical before-fix record and must not be altered.

The implementation changes cover:
- Invoice-number allocation using a single PostgreSQL upsert statement.
- Invoice-number allocation within the caller's database transaction.
- Sale posting within a database transaction.
- Conditional stock deduction to prevent deductions when sufficient stock is unavailable.

This evidence does not, by itself, establish that idempotency, immutable sale snapshots, or decimal-quantity requirements are complete.

## 2. Synthetic Test Fixture

- Product: `Test Shirt`
- SKU: `TS-001-M`
- Variant ID: `165ae66b-ca49-4e33-98b7-959326d3e0cd`
- Product ID: `61e25e3c-290f-4f7f-bbe4-5afbf9b3c9af`
- Unit selling price: AED 500.00
- GST: 5%
- Expected total for one unit: AED 525.00
- Cost price: AED 300.00

The recorded inventory before the after-fix sales was 194 units. This reflects the earlier test fixture and baseline activity, including a stock entry of 100 units; it is not the original untouched stock quantity.

## 3. Single-Sale Verification

A sale was submitted through the API and persisted successfully.

- Sale ID: `9e25004d-84b8-4008-be45-f6d8a0d14584`
- Invoice number: `INV-000009`
- Quantity: 1
- Subtotal: AED 500.00
- GST: AED 25.00
- Grand total: AED 525.00
- Payment method: Cash
- Payment total: AED 525.00

A subsequent API GET request for the sale returned matching persisted sale details, invoice number, line totals, GST, and payment amount.

**Result:** Passed.

## 4. Concurrent-Sale Verification

Ten sale requests were submitted concurrently against the synthetic test database.

Observed results:
- Successful HTTP responses: 10 of 10
- Failed requests: 0
- Invoice numbers: `INV-000010` through `INV-000019`
- Duplicate invoice numbers in this batch: None
- Persisted sale details checked through GET requests: 10 of 10 passed
- Grand total for each sale: AED 525.00
- Payment total for each sale: AED 525.00

**Result:** Passed for the tested concurrent batch.

This is runtime evidence for the tested scenario, not a guarantee covering every possible concurrency or failure condition.

## 5. Inventory and Ledger Verification

The stock quantity before the single after-fix sale was 194 units.

- After `INV-000009`: 193 units
- After ten concurrent sales (`INV-000010`–`INV-000019`): 183 units
- Total quantity deducted by these eleven sales: 11 units
- Final recorded quantity on hand: 183 units
- Unit cost: AED 300.00
- Recorded inventory value: AED 54,900.00

The inventory ledger API returned entries for all ten concurrent invoices. The observed entries formed a continuous sequence of one-unit deductions:

| Invoice | Quantity before | Change | Quantity after |
|---|---:|---:|---:|
| INV-000010 | 193 | -1 | 192 |
| INV-000011 | 192 | -1 | 191 |
| INV-000012 | 191 | -1 | 190 |
| INV-000013 | 190 | -1 | 189 |
| INV-000014 | 189 | -1 | 188 |
| INV-000015 | 188 | -1 | 187 |
| INV-000016 | 187 | -1 | 186 |
| INV-000017 | 186 | -1 | 185 |
| INV-000018 | 185 | -1 | 184 |
| INV-000019 | 184 | -1 | 183 |

**Result:** Passed for the observed stock and ledger entries.

## 6. Invoice-Sequence Transaction Rollback Test

The outdated InMemory characterization test was replaced with a PostgreSQL integration test:

`InvoiceNumberGeneratorTests.SequenceAllocation_RollsBackWithCallerTransaction`

The test:
1. Requires the `ConnectionStrings__DefaultConnection` environment variable.
2. checks that the configured database is `boutiquepos_c1`.
3. Begins a database transaction.
4. Allocates an invoice number for a newly generated tenant ID.
5. Does not commit the transaction.
6. Opens a verification context and checks that the tenant's sequence row does not exist.

The integration test executed successfully against the configured C1 test database.

**Result:** Passed. The sequence allocation rolled back with the caller's uncommitted transaction.

**Boundary:** This test verifies rollback of invoice-sequence allocation. It is not, on its own, a complete failure-injection test of every entity written during sale posting.

## 7. Automated Test Results

Command:

`dotnet test .\backend\BoutiquePOS.Tests\BoutiquePOS.Tests.csproj --no-build --no-restore`

Observed final result:

- Passed: 5
- Failed: 0
- Skipped: 0
- Total: 5

The test project also built successfully with zero warnings and zero errors in the final build observed during this work.

**Result:** Passed.

## 8. Implementation and Change Record

The following files were modified during this work:

- `backend/BoutiquePOS.Application/BoutiquePOS.Application.csproj`
- `backend/BoutiquePOS.Application/Common/Billing/InvoiceNumberGenerator.cs`
- `backend/BoutiquePOS.Application/Features/Billing/CompleteSale/CompleteSale_Handler.cs`
- `backend/BoutiquePOS.Tests/InvoiceNumberGeneratorTests.cs`

The application project adds the EF Core relational package version `8.0.0` for relational SQL execution.

The working tree was observed to contain these four modified files. No commit was made as part of the evidence collection recorded here.

## 9. Remaining Verification

The following are not marked complete by this evidence:

- Full sale-posting rollback verification under a deliberately injected failure.
- Idempotent retry handling for duplicate requests.
- Immutable snapshots of product and pricing information on posted sales.
- Decimal quantity support and associated precision validation.
- Final review of migration/runtime decisions and all C1 acceptance criteria.
- Final Git diff review and commit verification.

## 10. Conclusion

The after-fix runtime checks demonstrated successful single-sale posting, ten successful concurrent sales with unique invoice numbers, matching persisted sale totals, continuous inventory-ledger deductions, and successful rollback of invoice-sequence allocation when its caller transaction was not committed.

The automated test suite completed with five passing tests and no failures or skips.

These results support the tested atomic-posting and invoice-sequence behaviours. They do not establish completion of the remaining C1 requirements listed above.

## 11. Update 2026-10-24 (after commit)

Sections 8 and 9 describe the state when this evidence was collected. Since then the four files listed in section 8 were committed (6cbe75b). Failure injection with rollback is recorded separately in C1_VAL_CORE_01_FAILURE_INJECTION_EVIDENCE.md, and the last-unit race in C1_VAL_CORE_04_LAST_UNIT_EVIDENCE.md. Idempotency, immutable snapshots and decimal quantities remain open.
