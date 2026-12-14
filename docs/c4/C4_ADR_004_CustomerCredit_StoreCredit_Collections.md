# ADR 004 - C4 Phase D: Customer Credit Limits, Store Credit, and Collections

**Status:** Proposed
**Date:** 2026-11-12
**Phase:** C4 Phase D
**Supersedes:** none
**Related:** ADR 002 (Refund Reservation Model), ADR 003 (Supplier Bills, 3-Way Match, AP Ledger), DEC-06 Section 6 (store credit as liability ledger), GitHub #5 Section 6 (owner decisions), C4 Phase C Closure Section 7 (tooling constraints)

---

## 1. Context and scope

### 1.1 Phase D position in C4

C4 is a cross-cutting milestone closing gaps in costing, refunds, credit, cash, and reporting across app Phases 0-10. It has eight sub-workstreams A-H. Phases A, B, and C are complete (~75% of C4). Phase D is the receivable-side mirror of Phase C: customer credit limits, store credit, customer collections, and exposure tracking.

Phases E (shifts, cash close), F (reports, exports), and G (full golden-day fixture) are blocked on Phase D. Phase H (review, corrections, closure) follows E/F/G. So Phase D is on the critical path for the back half of C4.

### 1.2 Owner decisions locked in GitHub #5 Section 6

These ten decisions are locked and not open for ADR debate:

1. Credit sales off by default, optional per-shop feature.
2. Enabled customer must have an approved positive limit.
3. Manager/owner sets limits.
4. Exposure = posted outstanding + authorized pending/in-flight (not drafts).
5. Over-limit: block by default, require specific manager approval for exception.
6. Partial and unapplied collections allowed, explicitly tracked.
7. Collection reversal: manager approval + audit; exposure updates with reversal.
8. Balances derive from ledger, never edited summaries.
9. Store credit (DEC-06 Section 6): model as liability ledger with scoped issue/redemption/reversal.
10. Store credit must not be conflated with discount, revenue, or customer receivable.

### 1.3 What discovery found - the five answers

Discovery was performed against branch `phase-c4-costing` at HEAD `c376a97`, working tree clean, database `boutiquepos_c1`, all migrations applied.

**Q1 - Customer credit fields.** The `Customer` entity is minimal: `Name`, `MobileNumber`, `Email`, `Address`, `IsActive`, `Sales`. No `CreditLimit`, no `CreditLimitHistory`, no `CustomerLedger`, no `StoreCreditLedger`. Confirmed by entity read and by the database table list - no `Credit*`, `CustomerLedger*`, or `StoreCredit*` tables exist.

**Q2 - Sale exposure source.** The `Sale` entity has no `PaymentStatus`, no `AmountPaid`, no `AmountDue`, no `Balance`. It has `GrandTotal` and a single `Payment? Payment` navigation. Therefore exposure cannot be derived from `Sale` fields. It must be ledger-derived. This confirms decision D2.

**Q3 - Existing customer handlers.** Six handlers exist under `BoutiquePOS.Application\Features\Customers\`: `Create`, `GetAll`, `GetById`, `GetPurchaseHistory`, `GetSpendingSummary`, `Update`. One controller: `CustomersController`. Zero collection, receivable, credit, or store-credit handlers. The Phase D handler layer is greenfield.

**Q4 - RefundReservation reuse.** `RefundReservation` (Phase B) is line-bound to a single `SaleReturnItem`, with whole-line immutable `ReservedAmount`, and double-spend prevention via a partial unique index on `(SaleReturnItemId) WHERE State IN ('Pending','Unknown')`. It cannot be reused as-is for store-credit spend, because store credit is a balance, not a line. But its pattern - `FOR UPDATE` on a parent row, a state machine, audit fields - is reusable in shape.

**Q5 - ApprovalPurpose cardinality.** `ApprovalPurpose` currently has eight values: `SaleDiscount`, `BillDiscrepancy`, `PurchaseReturn`, `DamagedStockWriteOff`, `DamagedStockReinstatement`, `Void`, `Reversal`, `Adjustment`. Phase D adds three: `CreditLimitChange`, `CollectionReversal`, `CreditLimitException`.

### 1.4 The four seams

Discovery surfaced four structural seams that Phase D must close or document. They are not all the same kind of problem.

**Seam 1 - Refund-side store credit with no ledger.** `PaymentMode.StoreCredit` exists as an enum value. Four Phase B refund handlers (`RecordRefund`, `SettleRefund`, `ResolveUnknownRefund`, and `RefundTransaction`) accept `StoreCredit` as a refund mode. `RefundTransactions.RefundMode` is a `varchar(20)` that can store the string `StoreCredit`. But no store-credit ledger exists for these refunds to credit. **Data check:** 11 `RefundTransactions` rows exist, all `RefundMode = Cash`, total INR 2,200. Zero store-credit refunds. The seam is latent - the code path exists, the data does not.

**Seam 2 - Sale-side store credit with no ledger.** `PaymentSplit` carries `PaymentMode` (stored as `integer` ordinal), and the `payment_splits` table exists in the database (snake_case naming, explicitly registered). A sale can therefore be split with a `StoreCredit` row. But no store-credit ledger exists to debit. **Data check:** 40 `payment_splits` rows exist, all `PaymentMode = 0` (Cash), total INR 19,843. Zero store-credit splits. The seam is latent.

**Seam 3 - No credit-sale entry point.** The current `CompleteSale_Handler` writes `Sale` + `SaleItem` + `Payment` + `PaymentSplit` + `Invoice` in one atomic save. The sale is treated as paid at completion. There is no branch for "the customer will pay later." Credit sales are a new flow, not a variant of an existing one.

**Seam 4 - Naming-convention split.** Legacy tables (Phase 0 through Phase 5 Returns) use PascalCase: `RefundTransactions`, `RefundReservations`, `SaleReturns`, `Suppliers`, `Customers`, and others. Modern tables (Phase B onward) use snake_case with explicit `ToTable(...)` overrides: `payment_splits`, `payments`, `sales`, `supplier_bills`, `supplier_ledgers`, `approval_tokens`, `audit_logs`, and others. Phase D tables follow the snake_case convention.

### 1.5 No backfill required

Combined data check: zero store-credit rows in `RefundTransactions`, zero store-credit rows in `payment_splits`. Both seams are latent only. Phase D introduces the ledger into a clean data state. There is no historical store-credit balance to reconcile. This removes the largest risk from Phase D's ADR: there is no migration-data section, no reconciliation job, no "customers with balances we cannot verify."

The seams still require documentation and guard rails (see Section 6), because the code paths that can write unledgered store credit are live. But the guard is a validator, not a backfill.

### 1.6 Scope and non-scope

**In scope:** `CustomerLedger` (receivable), `StoreCreditLedger` (liability) plus `StoreCreditAccount` header (concurrency), `CreditLimitApproval` (single table, state machine), `CustomerCollection` with allocation and unapplied tracking, `ApprovalPurpose` extensions, credit-sale branch in `CompleteSale_Handler`, over-limit exception flow, collection reversal flow, seam closure for store-credit issuance/redemption paths.

**Out of scope, named as limitations in Section 7:** store-credit expiry/dormancy (deferred to Phase E, `ExpiresAt` column reserved but no logic), full `PaymentSplit` doc-comment cleanup (fix as a one-liner if trivial, otherwise document as stale), and any change to the existing Phase B refund state machine (it is correct; Phase D wires to it, not through it).

---

## 2. Decisions

### D1 - Two separate ledgers: CustomerLedger (asset) and StoreCreditLedger (liability)

**Decision.** Model customer receivables and store credit as two distinct ledgers, not as purpose-tagged rows on one table.

**Rationale.** Customer receivable is an asset - the customer owes the shop. Store credit is a liability - the shop owes the customer. They move in opposite accounting directions and must not be netted. DEC-06 Section 6 explicitly describes store credit as a "liability ledger," which supports a separate entity. Mixing them into a single CustomerLedger with purpose tags would obscure the accounting identity and make every exposure query require a purpose filter, which is exactly the kind of denormalized-in-spirit structure Phase C avoided.

**Shape.** Both ledgers follow the SupplierLedger pattern established in Phase C: append-only rows with AmountDelta (signed decimal), PostedAt, TenantId, ReferenceType, ReferenceId, and no denormalized balance column. Balance is always SUM(AmountDelta) filtered by TenantId and (for CustomerLedger) CustomerId. This is consistent with the owner decision that balances derive from the ledger, never edited summaries.

**Consequence.** Every report that needs "customer owes us X" hits CustomerLedger; every report that needs "we owe customer Y in store credit" hits StoreCreditLedger. They never mix. The two ledgers can be joined at the customer level for a full statement view, but no single row ever carries both meanings.

### D2 - Exposure derivation

**Decision.** Customer exposure is defined as:

    Exposure(customer) = SUM(CustomerLedger.AmountDelta WHERE CustomerId = customer AND State = Posted)
                       + SUM(CustomerLedger.AmountDelta WHERE CustomerId = customer AND State = AuthorizedPending)

In other words: posted outstanding plus authorized pending/in-flight, exactly as the owner decision specifies. Drafts and un-authorized pending rows are excluded.

**Rationale.** Sale carries no PaymentStatus, no AmountPaid, no AmountDue (confirmed in discovery Q2). Therefore exposure cannot be derived from the sale table. Ledger derivation is the only correct source, and it matches the owner decision's wording precisely.

**Authorized-pending rows.** A CustomerLedger row can be in two states: AuthorizedPending (created by the credit-sale handler while the sale transaction is in-flight) or Posted (committed with the sale). In-flight rows are visible to the exposure query but are not yet final. This is how the "authorized pending/in-flight" clause is realized without a second table.

**Consequence.** Two concurrent credit sales for the same customer can both pass the exposure check before either commits, unless the check is serialized. See D5 and Section 5 for the serialization answer: the check runs inside a FOR UPDATE block on the customer's StoreCreditAccount row (if the customer has store credit) or on a dedicated customer-lock row (if not). The lock is on the customer, not on the ledger.

### D3 - Credit-sale entry point and the credit-enabled condition

**Decision.** Extend CompleteSale_Handler with a credit branch. Do not create a separate CreditSale handler.

**Rationale.** A credit sale is a sale. Splitting it into a separate handler would mean duplicating invoice numbering, tax calculation, inventory ledger writes, and audit logging - four subsystems that already exist and work. The only difference between a credit sale and a cash sale is what happens at the payment-split stage: cash writes splits, credit writes a CustomerLedger row.

**Branch location.** At the payment-split stage of CompleteSale_Handler, after the sale has been validated and before the Payment and PaymentSplit rows are written:

- Ordinary tender: write Payment and PaymentSplit rows as today.
- Credit sale (a new request-level boolean, not a PaymentMode enum value): write no payment_split for the credit portion. If the sale has mixed tender (e.g., 50 cash + 200 credit), write one payment_split for the cash portion and no split for the credit portion. Write a CustomerLedger row with AmountDelta = +creditPortion in the same transaction as the sale commit.

**Credit-enabled condition.** A customer is credit-enabled iff they have an approved CreditLimitApproval row with State = Approved and Amount > 0. No new Customer.CreditEnabled column. The existence of an approved limit row is the enablement. This is consistent with the no-denormalized-summaries principle: the enablement state is derived from the authoritative source (the approval table), not cached on the customer.

**Consequence.** The credit branch is a single if block inside CompleteSale_Handler, not a parallel code path. A reviewer reading CompleteSale_Handler sees the entire sale flow in one place, including the credit fork. The rejected alternative - a separate CreditSale handler - would have to call into CompleteSale_Handler or duplicate it, and both options are worse.

### D4 - Over-limit handling

**Decision.** Credit sales are blocked by default when Exposure(customer) + newSaleCredit > approvedLimit(customer). To allow a one-off over-limit sale, the manager obtains an ApprovalPurpose.CreditLimitException token before the sale is submitted. The token is recorded on the sale (new nullable column Sale.CreditApprovalId, mirroring the existing Sale.ManagerApprovalId). The credit branch in CompleteSale_Handler consumes the token, verifies it is purpose-bound and unexpired, and proceeds.

**Rationale.** Owner decision 5: block by default, require specific manager approval for exception. The CreditLimitException token is exactly the specific approval mechanism. It is consumed at the point of sale, not at a separate approval screen, so there is no window between approval and execution. The pattern mirrors Sale.ManagerApprovalId (C3 discount approval) precisely, which is cheap and already familiar to the codebase.

**Consequence.** A sale that would exceed the limit fails fast if no token is supplied. If a token is supplied but is invalid (wrong purpose, expired, already consumed, wrong tenant), the sale fails. The Sale.CreditApprovalId column is a nullable FK to approval_tokens, added in this phase's migration.

### D5 - Store-credit concurrency model: hybrid (account header + ledger + reconciliation)

**Decision.** Store credit uses a hybrid concurrency model: a StoreCreditAccount header row per customer, locked via SELECT ... FOR UPDATE during any spend or credit operation, carrying a denormalized CurrentBalance for locking purposes; plus a StoreCreditLedger append-only table underneath, whose SUM(AmountDelta) is the authoritative history; plus a reconciliation invariant that verifies StoreCreditAccount.CurrentBalance equals SUM(StoreCreditLedger.AmountDelta) for each account.

**Shape.** StoreCreditAccount has one row per customer per tenant, with CurrentBalance and a row version for optimistic reads. StoreCreditLedger has one row per store-credit movement: amount, direction, reference (refund, redemption, reversal, adjustment), posted timestamp, tenant. The ledger is append-only. The account balance is a cache of SUM(AmountDelta), updated in the same transaction as the ledger insert. The reconciliation invariant runs as a test in the near term and as a background job in Phase E.

**Handler pattern.** Every store-credit write follows this sequence in one transaction:

1. SELECT * FROM store_credit_accounts WHERE CustomerId = @id FOR UPDATE
2. Read CurrentBalance; for a spend, check CurrentBalance >= spendAmount; for a credit, no pre-check needed
3. INSERT INTO store_credit_ledgers with the appropriate AmountDelta
4. UPDATE store_credit_accounts SET CurrentBalance = CurrentBalance + @delta
5. Commit

Steps 2-4 are inside the same transaction, so a concurrent handler blocks at step 1 until step 5 commits. No lost updates. No sweep needed, because there is no state that can be left dangling between steps.

**Rationale - and why not copy Phase B wholesale.** Phase B's RefundReservation state machine exists because a payment gateway can genuinely be in an unknown state: the money left the shop, but did it arrive at the customer? That question is answerable only externally. The state machine (Pending, Settled, Failed, Unknown, Cancelled), the Unknown state in particular, and the 60-second stale sweep all exist to handle external unknowns.

For store credit, both sides of the transaction are internal to the same database. There is no external system that can be in an unknown state. Therefore:

- The Phase B Unknown state has no analog in Phase D.
- The 60-second stale sweep has no analog in Phase D.
- The purpose of Phase B's FOR UPDATE was serializing the entitlement check. Phase D's FOR UPDATE on the StoreCreditAccount header serves the same purpose, with one row locked instead of a state machine per line.

A reviewer familiar with Phase B will ask "why does store credit not have a sweep?" The answer is in the paragraph above, and it belongs in the ADR because the question is legitimate and the answer is structural, not incidental.

**Why not row-lock-only (Option B).** Locking the StoreCreditAccount header without a ledger below it would give correct concurrency but lose the audit trail. The owner decision that balances derive from the ledger requires a ledger. Option B is rejected.

**Why not pure reservation model (Option A).** The reservation model (Phase B shape) would work, but it carries a state machine, terminal states, and a stale sweep that are not justified by an external-unknown problem that does not exist in Phase D. Option A is rejected as over-engineered for the internal-only domain.

**Reconciliation invariant.** StoreCreditAccount.CurrentBalance is a cached value. The authoritative value is SUM(StoreCreditLedger.AmountDelta WHERE CustomerId = ...). A reconciliation job (or a test invariant, in the near term) asserts the two are equal after every operation. If they diverge, the account is flagged for manual review. This is the same discipline Phase C applies to SupplierLedger: Supplier carries no balance column, but SUM(SupplierLedger.AmountDelta) is always authoritative.

**Consequence.** The schema has one more table (store_credit_accounts) than the pure-ledger design would have. The lock target is StoreCreditAccount, not Customer. All writes to StoreCreditLedger go through the account-locked code path. A direct INSERT into store_credit_ledgers that bypasses the account lock is a bug, but it is also a bug in Phase B to bypass RefundReservation, so the discipline is consistent with existing patterns.

### D6 - Store-credit issuance and redemption

**Decision.** Store credit is issued when a refund is recorded with RefundMode = StoreCredit, and redeemed when a sale is paid with PaymentMode = StoreCredit. Both paths write to StoreCreditLedger through the account-locked handler pattern in D5.

**Issuance.** The refund path is: RecordRefund, SettleRefund, or ResolveUnknownRefund creates a RefundTransaction with RefundMode = StoreCredit. Today this row is the only record. In Phase D, the same handler also acquires the StoreCreditAccount lock and writes a StoreCreditLedger row with a positive AmountDelta, plus updates CurrentBalance. The RefundTransaction becomes the reference for the ledger row (ReferenceType = RefundTransaction, ReferenceId = the refund row Id). The RefundReservation state machine in Phase B is untouched - it governs the refund lifecycle, not the store-credit lifecycle.

**Redemption.** The sale path is: CompleteSale_Handler writes a PaymentSplit with PaymentMode = StoreCredit. Today this row is the only record. In Phase D, the same handler acquires the StoreCreditAccount lock and writes a StoreCreditLedger row with a negative AmountDelta, plus updates CurrentBalance, in the same transaction as the sale commit. If CurrentBalance is insufficient for the split amount, the sale fails.

**Guard rails.** The two seams from Section 1.4 must be closed so that no future code can write a RefundTransaction with StoreCredit or a PaymentSplit with StoreCredit without a corresponding ledger row. This is enforced in the handler layer (both paths go through the account-locked pattern), and documented in Section 6. No DB-level constraint is added, because the check requires application logic (balance sufficiency, ledger insert, account update).

### D7 - Collections

**Decision.** A collection is money received from a customer against their receivable. It is recorded as a CustomerCollection row plus a CustomerLedger row with a negative AmountDelta. Collections can be partial (less than outstanding) and can have unapplied amounts (more than outstanding, or not allocated to a specific sale).

**Shape.** CustomerCollection has Amount, AppliedAmount, UnappliedAmount, PaymentMode, ReferenceNumber, CollectedAt, CollectedByUserId, and TenantId. AppliedAmount and UnappliedAmount sum to Amount. When a collection is recorded, the handler allocates AppliedAmount to outstanding CustomerLedger rows (oldest-first, or explicit allocation - see open question below) and leaves UnappliedAmount as a CustomerLedger credit row with ReferenceType = Collection. Unapplied amount is available to be applied to future credit sales.

**Allocation strategy.** FIFO oldest-first is the default: the collection applies to the oldest outstanding CustomerLedger debit rows first. Explicit allocation is also supported (the request can specify which sales to apply to). Both are represented as CustomerCollectionAllocation rows linking a collection to specific ledger rows. The UnappliedAmount is the residual.

**Consequence.** A customer with an unapplied collection has a CustomerLedger credit row that reduces their exposure but does not eliminate any specific sale's receivable. When the next credit sale is posted, the handler may auto-apply unapplied collections to it (policy decision, see Section 7). Exposure computation includes both the debit rows and the credit rows, so unapplied collections reduce exposure immediately.

### D8 - Collection reversal

**Decision.** Reversing a collection is a new operation that creates a compensating CustomerLedger row, not an edit to the original. The reversal requires an ApprovalPurpose.CollectionReversal token (manager approval) and an audit log entry. The original CustomerCollection row is marked ReversedAt and ReversedByUserId; it is never deleted. The compensating ledger row has AmountDelta = +originalAmount and ReferenceType = CollectionReversal, referencing the original collection.

**Rationale.** Owner decision 7: manager approval + audit; exposure updates with reversal. A compensating row is consistent with the append-only ledger discipline (Section 5b.1). An edit to the original row would break the invariant that CustomerLedger is append-only and would make reconciliation against external statements impossible.

**Consequence.** After a reversal, exposure recomputes to include the reversal row, so the customer's outstanding increases by the reversed amount. If the collection had been allocated to specific sales, those allocations are also reversed (marked ReversedAt, not deleted), and the underlying ledger debit rows become outstanding again. A partially-allocated collection that is reversed reverses both the applied and unapplied portions; the unapplied portion is a separate ledger credit row that is itself reversed.

### D9 - Credit-limit change

**Decision.** Setting or changing a customer's credit limit is an approval-gated operation. It creates a CreditLimitApproval row with State = Approved after manager/owner approval. The approval token is ApprovalPurpose.CreditLimitChange. The prior approved limit, if any, is superseded (the new row has a later ApprovedAt, and the query for "current limit" selects the latest Approved row). No row is edited or deleted; history is preserved in the same table.

**Shape.** CreditLimitApproval has CustomerId, RequestedAmount, ApprovedAmount, State (Pending, Approved, Rejected, Expired), RequestedAt, RequestedByUserId, ApprovedAt, ApprovedByUserId, RejectionReason, ExpiresAt, and TenantId. A single table serves both the approval workflow (Pending) and the history (Approved, Rejected, Expired). See D14.

**Effective-from semantics.** The new limit takes effect immediately on approval. There is no scheduled-future-limit feature in Phase D. If the shop needs to schedule a limit change, that is a Phase F reporting concern (a future "limits timeline" report), not a Phase D schema concern.

**Consequence.** A customer can have at most one Approved row at any time whose ApprovedAt is the latest for that customer. The credit-enabled condition from D3 (State = Approved AND Amount > 0) resolves to the latest approved row. Removing a customer's credit entirely is done by approving a new row with Amount = 0, which fails the Amount > 0 test and disables credit sales for that customer without deleting history.

### D10 - No PaymentMode.Credit

**Decision.** Do not add a Credit value to the PaymentMode enum. A credit sale writes no payment_split row for the credit portion.

**Rationale.** PaymentMode is a tender - cash, card, UPI, store credit. Credit is not a tender: no money moved. Adding Credit to PaymentMode would pollute every report that aggregates by tender, because a "credit tender" would appear alongside cash/card/UPI in totals that are meant to represent money actually received. It would also require every existing PaymentValidator, refund handler, and report query to learn about a new mode. The ledger is the correct record for "money owed"; the payment split is the correct record for "money received."

**Mixed-tender handling.** A sale paid 50 cash + 200 credit writes one payment_split for the cash portion (PaymentMode = Cash, Amount = 50) and no split for the credit portion. The CustomerLedger row with AmountDelta = +200 is the record of money owed. The Payment.TotalAmount is 50, not 250 - it represents money received, not sale value. The Sale.GrandTotal remains 250. This distinction is exactly why the ledger and the payment split are separate concepts.

**Consequence.** Existing report queries that sum Payment.TotalAmount continue to represent money received. A new report query is needed to show "credit sales" - that query joins Sale to CustomerLedger, not Sale to Payment. Section 7 lists this as a new report requirement for Phase F.

### D11 - Approval token reuse and placement

**Decision.** Extend ApprovalPurpose with three values: CreditLimitChange, CollectionReversal, CreditLimitException. Reuse the existing ApprovalToken entity, with purpose-prefixed payload hashing (as established in Phase C). Store token references in three places: CreditLimitApproval.ApprovalTokenId (for CreditLimitChange), CustomerCollection.ReversalApprovalTokenId (for CollectionReversal), and Sale.CreditApprovalId (for CreditLimitException).

**Rationale.** Phase C's ApprovalToken generalization already provides Purpose, polymorphic ReferenceEntityType / ReferenceEntityId, and purpose-prefixed hash. Reusing it costs nothing. Purpose-prefixed hashing ensures a CreditLimitException token cannot be replayed as a CollectionReversal token or vice versa, because the hash is computed over (Purpose || payload), not just payload. This is the same anti-replay discipline Phase C introduced.

**Placement.** The token reference lives on the entity that consumes it: a limit change is consumed by CreditLimitApproval, a reversal by CustomerCollection, an over-limit exception by Sale. This mirrors Sale.ManagerApprovalId (C3) exactly. No new polymorphic reference table is added.

**Consequence.** Three small nullable FK columns are added (one per consuming entity). The ApprovalPurpose enum grows by three values. The approval handler pattern (issue token, validate on consume, mark consumed) is unchanged from Phase C.

### D12 - Store-credit expiry deferred to Phase E

**Decision.** No expiry, dormancy, or breakage logic in Phase D. The schema reserves a nullable ExpiresAt column on store_credit_ledgers for forward compatibility, but nothing reads it and nothing enforces it. Expiry is a named limitation in Section 7 and a named Phase E deliverable.

**Rationale.** DEC-06 Section 6 does not mention expiry. The Phase D scope in GitHub #5 Section 6 does not mention expiry. Expiry requires a background job (scan for expired balances, post breakage ledger rows, notify customers), and the Phase E workstream is where scheduled background work is introduced (shifts, cash close, daily sweep). Adding expiry in Phase D would introduce a background job in the wrong phase.

**Forward compatibility.** The ExpiresAt column means a future Phase E can add expiry logic without a schema migration that alters store_credit_ledgers. Existing rows will have ExpiresAt = NULL, which is defined as "never expires" - so adding expiry logic later is purely additive.

**Consequence.** A customer's store credit balance does not decrease over time. If the shop wants dormancy fees or expiry, that is a Phase E+ feature. Documented in Section 7 as a limitation, not an oversight.

### D13 - Naming conventions and multi-tenant isolation

**Decision.** All Phase D tables use snake_case names with explicit ToTable(...) overrides, matching the Phase B+ convention: customer_ledgers, store_credit_ledgers, store_credit_accounts, credit_limit_approvals, customer_collections, customer_collection_allocations. All new entities extend TenantAwareEntity. All queries are tenant-filtered by the existing IAppDbContext global filter.

**Rationale - naming.** Discovery (Q5 / seam 4) found a mixed convention in the existing schema: legacy tables are PascalCase (RefundTransactions, Customers, Suppliers), modern tables are snake_case (payment_splits, supplier_bills, supplier_ledgers). Phase D adds no new PascalCase tables. This does not fix the existing split - that is out of scope - but it does not worsen it.

**Rationale - tenancy.** All new entities extend TenantAwareEntity, which has a TenantId column and a global query filter. ApprovalToken already has TenantId and already participates in the filter. Therefore the cross-tenant risk question for approval tokens (originally listed as open question OQ-6 in the structure review) is resolved by Phase C precedent, not by new work in Phase D. A token issued in tenant A cannot be consumed in tenant B because the query filter makes it invisible. This is stated here explicitly so a reviewer does not look for a separate tenancy section.

**Consequence.** No new tenancy infrastructure. Six new tables, all snake_case, all TenantAwareEntity. The naming-convention split in the existing schema remains a known debt (documented in Section 7), not addressed by Phase D.

---

*[End of Section 2. Section 2 contains decisions D1-D13. See Section 3 for schema, Section 4 for handlers, Section 5 for concurrency, Section 5b for failure/compensation, Section 6 for seam closure, Section 7 for limitations.]*

---

## 3. Schema sketch

### 3.1 New entities

**CustomerLedger** (table: customer_ledgers) - append-only receivable ledger. Fields: Id, TenantId, CustomerId, AmountDelta (signed decimal, positive = customer owes more, negative = customer paid), State (Posted, AuthorizedPending), ReferenceType (Sale, Collection, CollectionReversal, Adjustment), ReferenceId (nullable Guid), PostedAt, CreatedAt, CreatedByUserId, Notes. Indexes: (TenantId, CustomerId, PostedAt); (ReferenceType, ReferenceId). No balance column - balance is SUM(AmountDelta).

**StoreCreditLedger** (table: store_credit_ledgers) - append-only store-credit ledger. Fields: Id, TenantId, CustomerId, AmountDelta (signed decimal, positive = credit issued, negative = credit redeemed), ReferenceType (RefundTransaction, Redemption, Reversal, Adjustment), ReferenceId (nullable Guid), PostedAt, ExpiresAt (nullable, reserved - see D12), CreatedAt, CreatedByUserId, Notes. Indexes: (TenantId, CustomerId, PostedAt); (ReferenceType, ReferenceId). No balance column.

**StoreCreditAccount** (table: store_credit_accounts) - per-customer store-credit header for locking. Fields: Id, TenantId, CustomerId (unique per tenant), CurrentBalance (decimal, cached from ledger), RowVersion (byte[] or long, optimistic read guard), CreatedAt, UpdatedAt. Index: unique (TenantId, CustomerId). The lock target for all store-credit writes. Invariant: CurrentBalance equals SUM(StoreCreditLedger.AmountDelta) for the same customer (verified by test + reconciliation job).

**CreditLimitApproval** (table: credit_limit_approvals) - single-table state machine for credit-limit requests and history. Fields: Id, TenantId, CustomerId, RequestedAmount, ApprovedAmount (nullable until approved), State (Pending, Approved, Rejected, Expired), RequestedAt, RequestedByUserId, ApprovedAt (nullable), ApprovedByUserId (nullable), RejectionReason (nullable), ApprovalTokenId (nullable FK to approval_tokens), ExpiresAt (nullable, for pending expiry), CreatedAt. Indexes: (TenantId, CustomerId, State); (TenantId, State, ExpiresAt) for the pending-expiry sweep. Current limit = latest Approved row per customer.

**CustomerCollection** (table: customer_collections) - a collection against a customer's receivable. Fields: Id, TenantId, CustomerId, Amount, AppliedAmount, UnappliedAmount, PaymentMode, IdempotencyKey (uuid, nullable, unique per tenant) (Cash, UPI, Card - not StoreCredit; store credit is not a collection tender), ReferenceNumber (nullable), CollectedAt, CollectedByUserId, ReversedAt (nullable), ReversedByUserId (nullable), ReversalApprovalTokenId (nullable FK to approval_tokens), CreatedAt. Indexes: (TenantId, CustomerId, CollectedAt); (TenantId, ReversedAt). Invariant: AppliedAmount + UnappliedAmount = Amount.

**CustomerCollectionAllocation** (table: customer_collection_allocations) - links a collection to specific ledger rows it was applied to. Fields: Id, TenantId, CustomerCollectionId, CustomerLedgerId (the debit row being paid down), AppliedAmount, ReversedAt (nullable), CreatedAt. Indexes: (TenantId, CustomerCollectionId); (TenantId, CustomerLedgerId). This is the sixth Phase D entity; it is what makes "explicit allocation" representable (owner decision 6) rather than forcing FIFO-only.

### 3.2 Modified entities

**Sale** - one new nullable column: CreditApprovalId (Guid?, FK to approval_tokens, nullable). Null unless the sale was a credit sale that required an over-limit exception (D4). No other changes. Sale has no PaymentStatus, AmountPaid, or AmountDue - by design (D2); exposure is ledger-derived.

**Customer** - no new columns. Credit enablement is derived from the existence of an approved CreditLimitApproval row (D3, D9). No Customer.CreditEnabled boolean is added. No balance column is added.

**ApprovalToken** - no new columns. The Purpose enum is extended (see 3.3). The existing polymorphic reference (ReferenceEntityType, ReferenceEntityId) and purpose-prefixed hash are reused unchanged (D11).

### 3.3 New enum values

**ApprovalPurpose** - three new values: CreditLimitChange, CollectionReversal, CreditLimitException. Existing eight values are unchanged (SaleDiscount, BillDiscrepancy, PurchaseReturn, DamagedStockWriteOff, DamagedStockReinstatement, Void, Reversal, Adjustment).

**CustomerLedgerState** - new enum: Posted, AuthorizedPending. Two values.

**CreditLimitApprovalState** - new enum: Pending, Approved, Rejected, Expired. Four values.

**No change to PaymentMode.** Cash, UPI, Card, StoreCredit - unchanged. Credit is deliberately not added (D10).

**No change to RefundReservationState.** Pending, Settled, Failed, Unknown, Cancelled - unchanged. Phase D wires to the Phase B refund path, it does not alter its state machine.

### 3.4 Indexes and constraints

- customer_ledgers: index (TenantId, CustomerId, PostedAt); index (ReferenceType, ReferenceId); no unique constraint on (ReferenceType, ReferenceId) because a single reference (e.g., one Sale) can produce multiple ledger rows across its lifetime (credit sale, collection application, reversal).
- store_credit_ledgers: index (TenantId, CustomerId, PostedAt); index (ReferenceType, ReferenceId).
- store_credit_accounts: unique index (TenantId, CustomerId) - one account per customer per tenant.
- credit_limit_approvals: index (TenantId, CustomerId, State); index (TenantId, State, ExpiresAt) for the pending-expiry sweep.
- customer_collections: index (TenantId, CustomerId, CollectedAt); index (TenantId, ReversedAt).
- customer_collection_allocations: index (TenantId, CustomerCollectionId); index (TenantId, CustomerLedgerId).
- sale: new nullable FK CreditApprovalId to approval_tokens.
- All new tables have Id (uuid primary key), TenantId (uuid, not null, FK to tenants), CreatedAt (timestamptz, not null), and where applicable UpdatedAt (timestamptz, nullable).

### 3.5 Migration sequence

The migration is hand-written, following the Phase C tooling constraints (Phase C Closure Section 7). EF will not be trusted to generate the migration, because the pattern of new tables + new columns + new indexes is exactly where EF produces destructive DROP-and-CREATE sequences when the entity names do not match the table names.

Sequence:
1. Create enum types (CustomerLedgerState, CreditLimitApprovalState) as PostgreSQL enum types, or as integer columns with CHECK constraints - decision deferred to implementation, both are acceptable. If enums, CREATE TYPE statements; if CHECK, inline in CREATE TABLE.
2. Create store_credit_accounts first (no FKs to other new tables).
3. Create customer_ledgers (FK to customers, tenants).
4. Create store_credit_ledgers (FK to customers, tenants).
5. Create credit_limit_approvals (FK to customers, tenants, approval_tokens).
6. Create customer_collections (FK to customers, tenants, approval_tokens).
7. Create customer_collection_allocations (FK to customer_collections, customer_ledgers, tenants).
8. Alter sale ADD COLUMN CreditApprovalId uuid NULL, then ADD CONSTRAINT FK to approval_tokens.
9. Alter ApprovalPurpose enum (ALTER TYPE ADD VALUE, three times) - if stored as PostgreSQL enum. If stored as integer, no schema change (C# enum ordinal shift is a code-only change, but must be applied carefully to avoid ordinal drift; see Phase C precedent for how the enum was extended safely).
10. Create all indexes listed in 3.4.

Clone-rehearse the migration: pg_dump boutiquepos_c1 to a test database, apply, verify all tables and indexes and FKs exist, run the existing 60-test suite against the test database, then apply to the real database.

No backfill step. No data migration. The database is empty of store-credit rows (Section 1.5).

---

## 4. Handler inventory

Four new handlers. Two existing handlers are modified (CompleteSale_Handler, and the refund handlers' store-credit branch) - those modifications are described in Section 6 because they are seam wiring, not new handlers.

### 4.1 SetCreditLimit

**Endpoint:** POST /api/credit-limits

**Responsibility.** Set or change a customer's credit limit. Requested by manager or owner. Creates a CreditLimitApproval row with State = Pending. Requires ApprovalPurpose.CreditLimitChange token to transition to Approved (a separate approve endpoint, or a request parameter that carries the token inline). Rejected changes record RejectionReason and State = Rejected. Expired pending requests transition to Expired via a sweep.

**Preconditions.** Customer exists and is active. Requested amount is non-negative. Requester is manager or owner (role check). Approval token is purpose-bound to CreditLimitChange and unexpired.

**Side effects.** One CreditLimitApproval row inserted (Pending or Approved). If approved: no other row edited, the latest Approved row becomes the current limit (D9).

**Read endpoints:** GET /api/credit-limits/{customerId} returns current approved limit plus history; GET /api/credit-limits/pending returns pending requests.

### 4.2 CheckCreditSale (and PostCreditSale)

**Endpoint:** POST /api/credit-sales/check (dry-run) and POST /api/sales (with creditSale = true)

**Responsibility.** CheckCreditSale verifies that a proposed credit sale would not exceed the customer's limit and returns an allow/block decision. PostCreditSale is not a separate handler - it is the credit branch inside CompleteSale_Handler (D3), invoked when the sale request has creditSale = true.

**Preconditions (check).** Customer is credit-enabled (approved CreditLimitApproval with Amount > 0). Exposure(customer) + proposedCredit <= approvedLimit OR a valid CreditLimitException token is supplied. All checked inside a FOR UPDATE block on the customer's account row (or customer-lock row) to serialize concurrent checks (D2, D5).

**Side effects (post).** In the same transaction as the sale commit: insert CustomerLedger row with AmountDelta = +creditPortion, State = Posted; if a CreditLimitException token was supplied, record it on Sale.CreditApprovalId and mark the token consumed.

**Failure modes.** Customer not credit-enabled: 422. Over limit and no exception token: 409. Exception token invalid or expired: 403. Concurrent over-limit race: serialized by the account lock, second request blocks then re-checks and fails if still over.

### 4.3 RecordCollection

**Endpoint:** POST /api/collections

**Responsibility.** Record money received against a customer's receivable. Creates a CustomerCollection row, allocates AppliedAmount to outstanding CustomerLedger debit rows (FIFO by default, explicit allocation supported), and creates CustomerCollectionAllocation rows for each applied debit. The unapplied portion becomes a CustomerLedger credit row with ReferenceType = Collection. Applied amounts create CustomerLedger credit rows that net against the debits they apply to.

**Preconditions.** Customer exists and is active. Amount > 0. PaymentMode in {Cash, UPI, Card} (not StoreCredit - store credit is not a collection tender, see D10 rationale extended). CollectedAt not in the future.

**Side effects.** One CustomerCollection row inserted; one or more CustomerCollectionAllocation rows; one or more CustomerLedger credit rows; exposure recomputes for the customer.

**Idempotency.** Request includes a client-supplied IdempotencyKey (uuid). If a CustomerCollection with the same key exists, returns the existing collection rather than creating a duplicate. This prevents double-entry from client retries.

### 4.4 ReverseCollection

**Endpoint:** POST /api/collections/{id}/reverse

**Responsibility.** Reverse a previously recorded collection. Requires ApprovalPurpose.CollectionReversal token. Creates a compensating CustomerLedger row with AmountDelta = +originalAmount and ReferenceType = CollectionReversal. Marks the original CustomerCollection ReversedAt and ReversedByUserId. Marks the CustomerCollectionAllocation rows ReversedAt. Does not delete or edit any row.

**Preconditions.** Collection exists, is not already reversed. Token is purpose-bound to CollectionReversal and unexpired. Requester is manager or owner.

**Side effects.** One CustomerLedger reversal row; original collection and allocations marked reversed (not deleted); exposure recomputes to include the reversal row (D8).

**Audit.** AuditLogService.LogAsync records (reversal-token-id, collection-id, amount, user, timestamp) in the same transaction as the ledger reversal.

---

## 5. Concurrency and correctness

### 5.1 Exposure race (concurrent credit sales)

Two credit sales for the same customer can both pass the exposure check before either commits, unless the check is serialized. Phase D serializes on the customer's store_credit_accounts row (or a customer-lock row if the customer has no store-credit account) via SELECT ... FOR UPDATE. The check and the ledger insert happen in the same transaction. The second request blocks at the FOR UPDATE until the first commits, then re-reads exposure and fails if the new sale would exceed the limit.

The lock target is the customer, not the ledger. Locking ledger rows would deadlock under concurrent inserts (two transactions inserting into the same ledger table, each waiting on the other's rows). Locking the account header serializes correctly.

### 5.2 Store-credit race (concurrent redemptions)

Two concurrent redemptions against the same store-credit balance are serialized by the same FOR UPDATE on store_credit_accounts. The first checks CurrentBalance, inserts a negative ledger row, updates CurrentBalance, commits. The second blocks until the first commits, then re-reads CurrentBalance and fails if insufficient. No lost updates. No sweep needed (D5 rationale).

### 5.3 Collection race

Two concurrent collections against the same customer are NOT serialized by the ledger append itself - both can insert CustomerLedger rows concurrently without conflict, because the rows are independent. But allocation is different: if both collections try to apply to the same outstanding debit row, the allocations can over-apply unless serialized. Phase D serializes allocation by locking the CustomerLedger debit rows being allocated via SELECT ... FOR UPDATE on the target rows. The lock order is by CustomerLedgerId ascending, to prevent deadlock.

If allocation is FIFO-default (no explicit target), the handler locks all outstanding debit rows for the customer in id order, applies the collection amount, and releases. Explicit allocation locks only the specified rows.

### 5.4 Deadlock analysis

The lock hierarchy is: store_credit_accounts (per customer) < customer_ledgers (per row, in id order) < customer_collections (per row). A credit-sale transaction locks the account row first, then inserts a ledger row. A collection transaction locks ledger rows (for allocation) then inserts a collection row. The account lock is always acquired before the ledger lock, and ledger rows are always locked in id order. This ordering is consistent across all handlers and prevents deadlock.

The Phase B interaction: a refund that issues store credit locks RefundReservation (Phase B) and store_credit_accounts (Phase D) in that order. The Phase B lock is acquired by ProcessReturn_Handler before the Phase D lock. This is the natural order and does not introduce a cross-phase deadlock risk.

### 5.5 Multi-tenant isolation

All new entities extend TenantAwareEntity. All queries are filtered by IAppDbContext's global tenant filter. ApprovalToken already has TenantId and participates in the filter (Phase C precedent). A token issued in tenant A cannot be consumed in tenant B because the query filter makes it invisible. No cross-tenant risk. No new tenancy infrastructure is added (D13).

### 5.6 Idempotency

RecordCollection takes a client-supplied IdempotencyKey. If a CustomerCollection with the same key exists, the handler returns the existing collection instead of creating a new one. This prevents double-entry from client retries. The idempotency key is unique per tenant (partial unique index on (TenantId, IdempotencyKey) WHERE IdempotencyKey IS NOT NULL).

SetCreditLimit does not take an idempotency key, because a duplicate limit change is harmless (the second request supersedes the first, and both are visible in history). ReverseCollection takes the collection id, which is the natural idempotency key (a second reversal of the same collection fails because the collection is already ReversedAt).

---

## 5b. Failure and compensation

### 5b.1 Reversal-as-new-row vs state-flip

**Decision.** A reversal in Phase D creates a new ledger row; it does not flip the state of the original row. This differs from Phase C, where a SupplierBill voids by setting Voided = true, and the ledger entry that recorded the bill is left in place with the void flag on the bill itself.

**Rationale.** Phase D's ledger rows are append-only by design (D1). The invariant that CustomerLedger.AmountDelta never changes and CustomerLedger rows are never deleted is what makes reconciliation against external statements possible. A state-flip on a ledger row would violate this - the row's meaning would depend on a mutable field. Instead, a reversal is represented as a compensating row: AmountDelta = +originalAmount, ReferenceType = CollectionReversal, referencing the original. The original row is untouched. The net effect (original + reversal) is zero, which is what "reversed" means arithmetically.

**Why Phase C could use state-flip and Phase D cannot.** Phase C's SupplierBill is a document, not a ledger row. Its Voided flag records the bill's status. The SupplierLedger rows that the bill produced are themselves append-only and are not flipped on void - a voided bill produces a compensating SupplierLedger entry, not an edit to the original entries. So Phase C is consistent with Phase D; the difference is which entity carries the state. In Phase C, the bill carries the state and the ledger is append-only. In Phase D, there is no separate collection document carrying state that would allow the ledger to be left alone - CustomerCollection is the closest analog, and it does carry ReversedAt, but the ledger reversal is still a new row, not a flip of the original ledger row. Both phases share the same principle: append-only ledger, state lives outside it.

### 5b.2 Reversing a reversal

**Decision.** Reversing a reversal is not allowed in Phase D. A collection that has been reversed cannot be un-reversed. If a reversal was itself made in error, the correction is a new collection (a fresh RecordCollection) - not a reversal-of-reversal.

**Rationale.** The alternative - allowing reversal-of-reversal - creates an unbounded chain of reversals with no clear semantic. A reviewer looking at three reversals cannot tell whether the net effect is "collection stands" or "collection reversed" without tracing the whole chain. Disallowing reversal-of-reversal keeps the semantic simple: any collection is either active or reversed, and corrections are new collections.

**Consequence.** The ReverseCollection handler refuses if the target collection is already ReversedAt. If a reversal was wrong, the shop records a fresh collection with a note explaining the correction. The audit trail shows: original collection (reversed), reversal row, new collection. Clear, three-step, traceable.

### 5b.3 Exposure recalculation after reversal

**Decision.** Exposure after a reversal is computed by the same formula as before (D2): SUM(CustomerLedger.AmountDelta) for the customer. The reversal row contributes its AmountDelta to that sum. No special-casing, no cached-value decrement.

**Rationale.** Because the ledger is append-only and the reversal is a new row, exposure naturally recomputes correctly. The SUM is authoritative, and a reversal increases the sum by the reversed amount (because the original collection decreased it and the reversal increases it back).

**Consequence.** There is no window between "reversal recorded" and "exposure updated" - they are the same transaction. A concurrent credit-sale check that runs after the reversal commits sees the higher exposure and fails correctly if over limit. A check that runs before the reversal commits sees the lower exposure and proceeds - which is correct, because the reversal has not yet happened from the database's point of view.

### 5b.4 Audit trail: token + ledger row + original transaction

**Decision.** Every reversal records three things: (a) the ApprovalToken row with Purpose = CollectionReversal and ReferenceEntityId pointing at the CustomerCollection; (b) the reversing CustomerLedger row with ReferenceType = CollectionReversal and ReferenceId pointing at the CustomerCollection; (c) an AuditLogService entry with the reversal details. All three are written in the same transaction.

**Rationale.** The three records serve different purposes. The token proves authorization (who approved). The ledger row is the accounting consequence. The audit log is the human-readable history. None of them alone is sufficient - the token without the ledger row proves approval but not action; the ledger row without the token proves action but not authorization; the audit log without either is a claim without backing.

**Consequence.** A query for "all reversals for customer X" joins customer_collections (ReversedAt is not null), customer_ledgers (ReferenceType = CollectionReversal), and approval_tokens (Purpose = CollectionReversal). The three-way join is the audit view. This is what a manager needs to answer "did this reversal have approval?" and what an auditor needs to answer "was the reversal correctly accounted?"

---

## 6. Seam closure

Section 1.4 documented two latent store-credit code paths with no ledger behind them. This section closes them: what code changes, and what guards prevent future unledgered writes.

### 6.1 Refund seam - RefundTransactions with StoreCredit

**Current state.** RecordRefund, SettleRefund, and ResolveUnknownRefund accept RefundMode = StoreCredit. RefundTransactions.RefundMode is a varchar(20) that stores the string. No store-credit ledger exists for these refunds to credit. Data check: zero store-credit refunds exist (all 11 are Cash).

**Wiring.** When a refund handler records a RefundTransaction with RefundMode = StoreCredit, the same transaction also: acquires the StoreCreditAccount lock for the customer (creating the account row if absent), inserts a StoreCreditLedger row with positive AmountDelta and ReferenceType = RefundTransaction, ReferenceId = the refund row Id, and updates StoreCreditAccount.CurrentBalance. The RefundReservation state machine in Phase B is not touched - it governs the refund lifecycle, not the store-credit lifecycle.

**Handler identification.** The customer for the refund is derived from SaleReturn.Sale.CustomerId. If the sale has no CustomerId (walk-in with CustomerReference only), a StoreCredit refund is refused at validation, because store credit requires an identified customer to hold the balance. This is a new validation rule added in Phase D.

### 6.2 Sale-split seam - payment_splits with StoreCredit

**Current state.** CompleteSale_Handler writes PaymentSplit rows with PaymentMode from the request. PaymentMode.StoreCredit exists as an enum value. No store-credit ledger exists to debit. Data check: zero store-credit splits exist (all 40 splits are Cash).

**Wiring.** When CompleteSale_Handler processes a PaymentSplit with PaymentMode = StoreCredit, the same transaction also: acquires the StoreCreditAccount lock for the customer, checks that CurrentBalance >= split amount, inserts a StoreCreditLedger row with negative AmountDelta and ReferenceType = Redemption, ReferenceId = the SaleItem or Sale Id, and updates StoreCreditAccount.CurrentBalance. If CurrentBalance is insufficient, the sale fails with a validation error before commit.

**Handler identification.** The customer is Sale.CustomerId. If the sale has no CustomerId (walk-in), a StoreCredit split is refused at validation, same rule as 6.1. A walk-in cannot redeem store credit because there is no balance to redeem from.

**Relationship to the credit-sale branch (D3).** These are two different branches of the same handler. The credit branch (creditSale = true) writes no split and a positive CustomerLedger row. The store-credit branch (PaymentMode = StoreCredit in the split) writes a negative StoreCreditLedger row. A sale could theoretically be both (customer pays partly with store credit and pays the rest on credit), in which case both branches execute: a negative StoreCreditLedger row for the redeemed portion and a positive CustomerLedger row for the credit portion. This is allowed and is the natural composition.

### 6.3 Guard rails

The two wiring paths in 6.1 and 6.2 are the only correct way to write store credit. Three guards ensure no future code bypasses them:

**Guard 1 - Handler-level validation.** Both the refund path and the sale path validate that a StoreCredit operation has an identified customer (Sale.CustomerId not null). Walk-in store credit is refused. This is application-layer, enforced in the handlers.

**Guard 2 - Service-layer invariant.** A new IStoreCreditService encapsulates the account-lock pattern. All store-credit writes go through it. The service exposes Issue (positive AmountDelta) and Redeem (negative AmountDelta), both of which acquire the account lock and update CurrentBalance. There is no public "insert ledger row" method. This is the same discipline Phase B applies to RefundReservation - the state machine has a service, not a free insert.

**Guard 3 - Reconciliation invariant.** A test (near term) and a background job (Phase E) verifies StoreCreditAccount.CurrentBalance equals SUM(StoreCreditLedger.AmountDelta) for every customer. If they diverge, the account is flagged. This catches any future bypass that slips past guards 1 and 2.

### 6.4 Why these seams exist - documentation requirement

A future contributor reading the codebase will find PaymentMode.StoreCredit in the enum, StoreCredit in the refund handlers, and store_credit_ledgers as a table. Without a note, the obvious question is "why two paths?" The answer, stated here so it does not have to be reconstructed from git blame:

Phase 5 (Returns) added PaymentMode.StoreCredit as a refund mode before any ledger existed. The intent was "the shop owes the customer, record it as store credit" - but the recording mechanism was deferred. Phase B (refund reservations) added the RefundReservation state machine for refund lifecycle but did not add the store-credit ledger, because Phase B's scope was refund correctness, not credit accounting. Phase D (this ADR) closes the loop by adding the ledger and wiring both existing paths to it.

This paragraph is not decoration. It is the answer to a question that will be asked. One paragraph in the ADR saves hours of archaeology.

### 6.5 Seam closure summary

| Seam | Current state | Phase D change | Guard |
|---|---|---|---|
| Refund seam (RefundTransactions.RefundMode = StoreCredit) | Code path exists, zero data | Wire to StoreCreditLedger via IStoreCreditService.Issue | Handler validation + service layer + reconciliation |
| Sale-split seam (payment_splits.PaymentMode = StoreCredit) | Code path exists, zero data | Wire to StoreCreditLedger via IStoreCreditService.Redeem | Handler validation + service layer + reconciliation |
| Credit-sale entry (no branch in CompleteSale) | No code path | Add credit branch (D3) writing CustomerLedger | Exposure check serialized on account lock |
| Naming convention split | Legacy PascalCase, modern snake_case | No change - new tables snake_case only | Documented in Section 7 |

Both store-credit seams close with zero data migration (Section 1.5) and one reconciliation invariant.

---

## 7. Known limitations

These are declared now, not discovered later. Each is non-blocking for Phase D.

**L1 - Store-credit expiry deferred to Phase E.** ExpiresAt column reserved on store_credit_ledgers, no logic reads it. A customer's store-credit balance does not decrease over time. Expiry, dormancy, and breakage are Phase E+ features (D12).

**L2 - PaymentSplit doc comment is stale.** The XML comment on PaymentSplit.cs says "Not yet registered in BoutiqueDbContext" - this is false. The table exists (snake_case payment_splits, explicitly registered). Fix as a one-line comment update if the change is trivial, or document as stale if the file is being touched for other reasons. Not a functional limitation.

**L3 - Naming convention split remains.** Legacy tables use PascalCase, modern tables use snake_case. Phase D adds only snake_case tables, does not fix the legacy tables. A future normalization migration is out of scope for C4.

**L4 - No scheduled-future limit changes.** A credit limit change takes effect immediately on approval. Scheduling a future effective date is a Phase F reporting concern, not Phase D.

**L5 - Unapplied-collection auto-application is a policy decision.** When a customer with unapplied collections makes a new credit sale, the handler may auto-apply the unapplied amounts to the new sale, or leave them unapplied for manual allocation. Phase D implements explicit allocation (the default is FIFO, auto-apply is configurable). The exact policy for auto-apply is deferred to the shop's operating procedure, not encoded in the ADR.

**L6 - No PaymentMode.Credit.** Credit sales write no split; reports that aggregate by tender need a new credit-sales report (Phase F) that joins Sale to CustomerLedger, not Sale to Payment. Documented in D10.

**L7 - No refund-of-credit-sale flow in Phase D.** A credit sale that is subsequently refunded creates a SaleReturn in the existing Phase B flow. If the refund is by StoreCredit, it issues new store credit (Section 6.1). If the refund is by cash, it credits the customer's ledger but may leave the original credit-sale debit outstanding - the customer has been refunded but still owes the shop for the original sale. Reconciling this is the collection flow's job (D7), not a special refund-of-credit flow. Phase D does not add a special flow.

## 8. Consequences

### 8.1 What this enables

- **Phase E (shifts, cash close):** store-credit and receivable balances are ledger-derived and reconcilable against daily totals. Cash close can include a "credit sales today" line and a "store-credit redeemed today" line, both derived from the ledgers.
- **Phase F (reports, exports):** customer statements (all ledger movements), credit-sales reports (Sale joined to CustomerLedger), aged receivables (CustomerLedger filtered by age), store-credit liability report (SUM(StoreCreditLedger.AmountDelta) across all customers), collection performance (CustomerCollection by period).
- **Phase G (full golden-day fixture):** the golden-day scenario can include a credit sale, a partial collection, a collection reversal, and a store-credit refund - all four Phase D flows in one scenario.

### 8.2 What this blocks or defers

- Expiry/dormancy (L1) blocks nothing in C4, defers to Phase E.
- Naming normalization (L3) blocks nothing, defers to post-C4.
- Scheduled-future limit changes (L4) block nothing, defers to Phase F.

### 8.3 Reversibility

The schema is additive: six new tables, one new nullable column on Sale, three new enum values. No existing column is altered, no existing row is touched. A rollback is a DROP of the new tables and the new column, with no data loss to existing tables. This is the cleanest possible reversibility profile - the same as Phase C.

## 9. References

- C4 ADR 002 - Refund Reservation Model (Phase B). The reservation pattern that D5 compares against and deliberately does not copy.
- C4 ADR 003 - Supplier Bills, 3-Way Match, AP Ledger (Phase C). The SupplierLedger pattern that D1 and D2 mirror, the ApprovalToken generalization that D11 reuses, and the hand-written migration discipline that 3.5 follows.
- DEC-06 Section 6 - store credit as a liability ledger, not a discount or revenue.
- GitHub #5 Section 6 - the ten locked owner decisions for Phase D.
- C4 Phase C Closure, Section 7 - tooling constraints for file writes, migrations, and test setup. Phase D follows them without deviation.
- C4 Phase C Closure, Section 9 - status snapshot confirming Phase C complete and Phase D next.

---

*[End of ADR 004. Phase D implementation begins with the schema foundation: the six new entities, the Sale.CreditApprovalId column, the three new ApprovalPurpose values, and the hand-written migration from Section 3.5. No handler code until the migration is applied and the existing 60 tests still pass.]*

