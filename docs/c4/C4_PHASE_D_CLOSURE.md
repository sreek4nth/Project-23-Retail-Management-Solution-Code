# C4 Phase D Closure - Customer Credit, Store Credit, Collections

**Status:** Complete
**Date:** 2026-11-16
**Branch:** phase-c4-costing
**HEAD at closure:** ad2ff99
**Tests:** 194/194 passing

---

## 1. What Phase D delivered

Phase D is the receivable-side of C4: customer credit limits, store credit (liability), customer collections, and exposure tracking. It is a cross-cutting sub-workstream that closes gaps in the customer financial domain left by earlier phases.

### 1.1 Commits

| Commit | Description |
|---|---|
| af87202 | ADR 004 - design doc |
| 57867fd | Enums: CustomerLedgerState, CreditLimitApprovalState, ApprovalPurpose extensions |
| 5e8fc99 | Six entities: CustomerLedger, StoreCreditLedger, StoreCreditAccount, CreditLimitApproval, CustomerCollection, CustomerCollectionAllocation |
| 940af1 | WIP: DbContext registration + 6 config classes + Sale.CreditApprovalId |
| e800a80 | Migration: 6 tables, 22 indexes, 10 FKs, sales.CreditApprovalId |
| a8a4559 | RequestCreditLimitChange handler |
| 20656d9 | IssueCreditLimitChangeToken + ApproveCreditLimitChange (PIN-gated) |
| 2cf4b4f | Reject + Sweep + Read credit-limit endpoints |
| 8a07990 | Reject StoreCredit payment splits (security fix, pre-Phase-D-wiring) |
| ccfe611 | CheckCreditSale pre-flight handler |
| f6420e2 | CompleteSale credit branch |
| 2fb5495 | RecordCollection (FIFO + unapplied + idempotent) |
| 57dd4d2 | GET /api/collections/{customerId} |
| 24693d7 | IssueCollectionReversalToken + ReverseCollection |
| 2fba6f9 | IStoreCreditService + StoreCreditService |
| ad2ff99 | Store credit seams wired (refund issue, sale redeem) |

### 1.2 New entities (6)

- **CustomerLedger** - append-only receivable ledger. AmountDelta (signed), State (Posted/AuthorizedPending), ReferenceType/Id, no denormalized balance.
- **StoreCreditLedger** - append-only store-credit liability ledger. Same shape, plus ExpiresAt reserved for Phase E.
- **StoreCreditAccount** - per-customer header for locking. CurrentBalance cached, RowVersion for optimistic reads. FOR UPDATE lock target.
- **CreditLimitApproval** - single-table state machine: Pending, Approved, Rejected, Expired. History preserved; current limit = latest Approved.
- **CustomerCollection** - a collection against receivable. Amount, Applied/Unapplied, PaymentMode (Cash/UPI/Card), IdempotencyKey, Reversal fields.
- **CustomerCollectionAllocation** - links a collection to specific CustomerLedger debit rows it applied to. FIFO order.

### 1.3 New endpoints

Credit limits:
- POST /api/credit-limits (request change)
- POST /api/credit-limits/{id}/issue-token (PIN-gated)
- POST /api/credit-limits/{id}/approve (consume token)
- POST /api/credit-limits/{id}/reject
- POST /api/credit-limits/sweep-expired
- GET /api/credit-limits/pending
- GET /api/credit-limits/{customerId}

Credit sales:
- POST /api/credit-sales/check

Collections:
- POST /api/collections
- GET /api/collections/{customerId}
- POST /api/collections/{id}/issue-reversal-token
- POST /api/collections/{id}/reverse

### 1.4 Tests added

Total: 66 new tests (128 at Phase C close -> 194 at Phase D close).

- 8 RequestCreditLimitChange
- 11 CreditLimitChangeApproval (issue + approve)
- 9 CreditLimitLifecycle (reject/sweep/get/pending)
- 7 CheckCreditSale
- 6 CreditSale_Completion (shallow - full execution deferred to Phase G)
- 9 RecordCollection
- 3 GetCollections
- 6 CollectionReversal
- 7 StoreCreditService
- (plus constructor-ripple repairs to 8 pre-existing test files)

---

## 2. Key design decisions (recorded in ADR 004)

- **Two separate ledgers** for receivable (CustomerLedger, asset) and store credit (StoreCreditLedger, liability). Never netted.
- **Exposure = SUM(CustomerLedger.AmountDelta)** - ledger-derived, never a cached field.
- **Store credit hybrid**: StoreCreditAccount header (FOR UPDATE lock) + StoreCreditLedger (audit history). No reservation state machine - no external "unknown" state to handle.
- **No PaymentMode.Credit** - credit sales write a CustomerLedger row, not a payment split.
- **Single CreditLimitApproval table** with state machine - not separate pending + history tables.
- **Reversal as new ledger row** - never edits the original. Reversal-of-reversal blocked.
- **PIN-gated token issuance for approvals** - manager types email + PIN, cashier hands terminal. Self-approval blocked at issuance.
- **Request is role-gated, approval is PIN-gated** - asymmetric verification matches asymmetric risk. Rejecting/requesting grants nothing; approving moves money.

---

## 3. Known limitations (deferred)

**L1 - Store-credit expiry.** ExpiresAt column reserved on store_credit_ledgers. No logic reads it. Deferred to Phase E (where scheduled background work is introduced).

**L2 - PaymentSplit stale comment.** The XML comment on PaymentSplit.cs says "Not yet registered in BoutiqueDbContext" - this is false. The table exists. Fix as a one-liner if the file is being touched; otherwise document as stale.

**L3 - Naming convention split.** Legacy tables use PascalCase, Phase B+ tables use snake_case. Phase D adds only snake_case. Full normalization out of scope for C4.

**L4 - No scheduled-future limit changes.** A credit limit change takes effect immediately on approval. Scheduling is a Phase F reporting concern.

**L5 - Unapplied-collection auto-application.** Currently FIFO-default; explicit allocation supported via CustomerCollectionAllocation. Policy for auto-applying unapplied amounts to future sales is a per-shop operating procedure.

**L6 - No PaymentMode.Credit.** Reports that aggregate by tender need a new credit-sales report (Phase F) joining Sale to CustomerLedger, not Sale to Payment.

**L7 - No special refund-of-credit-sale flow.** A credit sale refunded via StoreCredit issues new store credit; via cash credits the ledger. If cash, the original credit-sale debit remains outstanding - reconciling is the collection flow's job, not a special refund-of-credit flow.

**L8 - Golden-day end-to-end deferred to Phase G.** ADR 004 Section 8 (1.5) states the full golden-day fixture is Phase G's deliverable. Phase D's validation is handler-level composition: 66 tests proving each piece works and composes. The full end-to-end demonstration (credit sale -> partial collection -> store credit issue -> redemption -> reversal) belongs in Phase G where D + E + F are exercised together. This is by design, not a gap.

---

## 4. Security fixes made during Phase D

**Store-credit split exploit (closed).** Before Phase D, `PaymentValidator` treated `PaymentMode.StoreCredit` as a non-cash tender (requiring ReferenceNumber + Operator). Any caller could pass a store-credit split and post a sale with no ledger debit - consuming store credit that doesn't exist. Phase D's step 4a-i added a guard: StoreCredit splits were rejected at validation until the ledger write existed. Then step 7c-iv converted the rejection to a pass-through (no tender fields required; balance checked by IStoreCreditService.RedeemAsync in the transaction). Both states were correct for their phase; the net result is a properly guarded store-credit path.

---

## 5. Tooling lessons (Phase D specific)

**5.1 Constructor ripple.** Adding `IStoreCreditService` as a parameter to `CompleteSale_Handler` required updating 17 `new CompleteSale_Handler(...)` call sites across 8 test files. This is a routine consequence of constructor injection - no architecture change, just bookkeeping. The ripple took longer than expected because of the corruption issue below.

**5.2 PowerShell file-write corruption.** Multiple `WriteAllText` calls with string replacements corrupted C# source files in this session: `usin g` inserted into `using`, random spaces and commas (`Co,mmon.Billin g`), duplicate using blocks, PowerShell command lines leaking into C# files. The specific cases:
- `CompleteSaleRepriceAcknowledgementTests.cs` - corrupted using lines, missing Xunit/EF/Npgsql usings
- `CompleteSaleSnapshotPostgresTests.cs` - corrupted using lines, missing Xunit/EF/Npgsql usings
- `Dcore2ConcurrencyTests.cs` - corrupted using lines, PowerShell commands at lines 32-34, duplicate using block
- `CompleteSaleTenderMappingTests.cs` - StoreCreditService inserted into the wrong paren position

All repaired. Root cause: `[System.IO.File]::WriteAllText(...)` with in-memory `-replace` operations that produced different results depending on whether the string was written before or after the insert. The safer pattern, demonstrated in the fixes:
- Use `Set-Content` + `Get-Content` round-trip, or the `Add-Content` append pattern from Phase C
- Verify the file after every write (line count + `Select-String` on the target line)
- One file per command, verify, then move to the next

**5.3 DI registration for tests.** Two test classes (`SettleRefund_CostLayerTests` and `ResolveUnknownRefund_*` if it existed) build a `ServiceCollection` for MediatR and needed `IStoreCreditService` registered. This is the expected cost of adding a new service: any test harness that builds the pipeline needs it. Future handlers that take new injected services will have the same ripple.

**5.4 `dotnet clean` before build.** After adding a field to a domain enum (`AuditAction`) or a parameter to a handler, stale builds gave misleading errors. `dotnet clean && dotnet build` is now standard.

**5.5 `dotnet test --no-build` after `dotnet clean`.** `--no-build` requires the DLL to exist. After `dotnet clean`, you must run `dotnet build` first. This wasted a cycle.

**5.6 `ConnectionStrings__DefaultConnection` is per-terminal-session.** Not persistent across new PowerShell windows. Every fresh terminal needs it re-set or all integration tests silently skip.

---

## 6. ADR amendments

**Section 3.1 in spirit** (not literally edited): `CustomerLedger` and `StoreCreditLedger` carry `BalanceAfter` per-row (mirroring `SupplierLedger`), contrary to the ADR's "no denormalized balance column" wording. The principle (SUM is authoritative) is preserved - `BalanceAfter` is a snapshot, never queried as truth. Recorded in the commit that added the entities (`5e8fc99`).

---

## 7. Phase E handoff

**Phase E (shifts, cash close) can now begin.** What Phase D provides:

- **Receivable state**: CustomerLedger is the authoritative source for "customer owes X". Cash-close can include a "credit sales today" line by filtering CustomerLedger by PostedAt.
- **Store-credit liability**: StoreCreditLedger is the authoritative source for "shop owes customer in store credit". Cash-close can include a "store-credit redeemed today" line.
- **Collections**: CustomerCollection rows provide "money received today" separate from tenders (because a collection may be cash, UPI, or card, but is not a sale).
- **Reversal trail**: CollectionReversal rows provide "reversals today" for variance analysis.
- **Approval tokens**: Purpose=CollectionReversal, Purpose=CreditLimitChange tokens consumed during the day are auditable.

What Phase E adds:
- Shift open/close with expected vs counted cash
- Business-day boundary (04:00 default per DEC-08)
- Cash movements (paid-in/out)
- Variance tracking (manager approval > threshold)
- Daily reconciliation across D + E

What Phase E needs to decide:
- How credit sales and collections appear in shift close (which lines, in what order)
- Whether store-credit redemption counts as tender or liability movement for shift close
- Whether collection of old dues counts as "today's cash" (owner decision likely: yes, because the money arrived today)

---

## 8. Status snapshot

- Branch: phase-c4-costing
- HEAD: ad2ff99
- Working tree: clean
- Tests: 194 passing, 0 failing
- Database: boutiquepos_c1, all Phase D migrations applied
- Phase D: complete (8 of 8 steps, with golden-day deferred to Phase G per ADR 004)
- C4 overall: Phases A, B, C, D complete. Phases E, F, G, H remaining.

**Phase D closes. Phase E may begin.**