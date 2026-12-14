# C4 ADR 002 � Refund Reservation Model

- **Phase:** C4 (Complete Shop Operations and Reconciliation)
- **Status:** Accepted
- **Decision owner:** Owner (per DEC-06 approval on C4 GitHub #5)
- **Date:** 2026-11-11
- **Supersedes:** none
- **Related decisions:** DEC-06 (refund limits, 60s timeout), DEC-10 (return cost basis)

---

## Context
Phase A (ADR 001) established cost capture on every inventory mutation. When the sale handler creates a `SaleItem` and the return handler reverses it, cost basis flows through correctly. But Phase A left a significant concurrency gap:

**The current return flow (`ProcessReturn_Handler`) does not prevent two concurrent refund attempts against the same original sale line.** The handler:

1. Sums `SaleReturnItems` where `OriginalSaleItemId` matches (to compute already-returned quantity)
2. Validates `returnQty <= (originalQty - alreadyReturned)`
3. Creates a new `SaleReturnItem`

Between steps 2 and 3, another transaction can pass the same validation and create a second `SaleReturnItem`. Both succeed. Both refund. **The customer is paid twice.**

This is not theoretical - it's exactly the race described in VAL-TRADE-03 (concurrent last-eligible return) and VAL-TRADE-07 (concurrent store-credit spend). The C4 post explicitly requires:

> *"Returns must lock/recheck remaining eligibility and refund reservations."*

And DEC-06 requires:

> *"Enter Pending - reserve the eligible original-sale quantity/value immediately. Timeout - After 60 seconds without a definitive outcome, mark Unknown for investigation. Unknown refund - Keep reservation until reconciled."*

This ADR defines the `RefundReservation` entity, its state machine, its concurrency model, and its interaction with the existing return flow. It does not change Phase A behavior - Phase A's stock increment at return creation remains correct (see "Stock coupling" below).

---

## Decision

Introduce a `RefundReservation` entity that locks refundable entitlements during refund processing. Make double-refund races **structurally impossible at the database level**, not merely unlikely at the application level.

### 1. Entity

```
RefundReservation : TenantAwareEntity
    SaleReturnItemId       Guid (FK)
    ReservedQuantity       decimal(18,3)
    ReservedAmount         decimal(18,2)
    State                  RefundReservationState (enum, stored as string)
    ReservedAt             DateTime
    ResolvedAt             DateTime?
    ResolvedByUserId       Guid?
    ResolutionReason       string?  (max 500)
```

**No `ReferenceId`, no `IsEstimated`, no other cost fields.** This entity is about entitlement locking, not cost basis. Cost basis lives on `SaleReturnItem.UnitCostSnapshot` from Phase A.

### 2. Enum

```csharp
public enum RefundReservationState
{
    Pending,     // active reservation, refund not yet settled
    Settled,     // refund money has left the shop (or been issued as credit)
    Failed,      // refund attempt failed definitively
    Unknown,     // 60s elapsed with no definitive outcome
    Cancelled    // operator cancelled before attempting
}
```

### 3. State machine

**Allowed transitions:**

| From | To | Trigger |
|---|---|---|
| `Pending` | `Settled` | Refund succeeded (money issued) |
| `Pending` | `Failed` | Refund attempt failed definitively |
| `Pending` | `Cancelled` | Operator cancelled before any refund attempt |
| `Pending` | `Unknown` | 60 seconds elapsed with no outcome |
| `Unknown` | `Settled` | Manual resolution: confirmed refund was paid |
| `Unknown` | `Failed` | Manual resolution: confirmed refund was not paid |

**No other transitions allowed.** Terminal states (`Settled`, `Failed`, `Cancelled`) are immutable. `Unknown` is terminal-until-resolved, then immutable.

**No reopening of `Settled` or `Failed` rows.** If a correction is needed, the pattern is a new `SaleReturnItem` line (a fresh refundable event), not a state reversal on the existing reservation. This preserves audit history.

### 4. Schema assumptions

**`SaleReturnItemId` is globally unique.** The partial unique index depends on this. Currently `SaleReturnItem` inherits from `BaseEntity` with `Id = Guid.NewGuid()` - a global identity across all tenants. If tenant-scoped identity is ever introduced (e.g., composite PK of `(TenantId, Id)`), the index below must gain `TenantId` as an additional key column. **This is a documented assumption, not an accidental one.**

**Partial unique index - with partial predicate, not composite key:**

```sql
CREATE UNIQUE INDEX "IX_refund_reservations_SaleReturnItemId_Active"
ON refund_reservations ("SaleReturnItemId")
WHERE "State" IN ('Pending', 'Unknown');
```

The predicate is on the WHERE clause, **not** part of the key. This means:
- At most **one** row per `SaleReturnItemId` can be in `Pending` or `Unknown` state at any time
- Multiple `Settled` / `Failed` / `Cancelled` rows can coexist (historical audit trail)

If `State` were part of the key (`(SaleReturnItemId, State)`), one `Pending` and one `Unknown` row could coexist - which defeats the purpose. **The migration author must write the raw partial index, not a composite unique key.**

EF Core's `HasFilter` + `HasIndex` on `SaleReturnItemId` with a `.IsUnique()` and `.HasFilter(...)` produces the correct SQL. Document this in the migration.

---

### 5. Reservation granularity

**Whole-line reservations only. `ReservedAmount` is immutable after creation.**

Concretely:

- One `RefundReservation` row corresponds to **one** `SaleReturnItem` row (whole line)
- `ReservedQuantity = SaleReturnItem.ReturnQuantity` - the full line quantity, not partial
- `ReservedAmount = SaleReturnItem.LineTotal` - the full line refundable amount
- **No partial reservations.** Partial refunds are modelled as *multiple lines* on the `SaleReturn` (e.g., customer returns 3 units at two different times -> two `SaleReturnItem` rows -> two `RefundReservation` rows).
- **`ReservedQuantity` and `ReservedAmount` cannot change while `Pending`.** The only state-changing operation is the transition itself. This makes the audit story clean: the reservation either existed as recorded or it did not.

**Implication for `ProcessReturn_Handler`:** the existing handler already creates one `SaleReturnItem` per requested return line - perfect fit. No handler changes needed to reservation granularity.

**Implication for VAL-TRADE-07 (partial store-credit spend):** the reservation is whole-line; a partial store-credit redemption within a single line is out of scope for Phase B. Phase D (store-credit ledger) handles partial spends via the ledger's own transaction model, not via this reservation.

### 5.5 Top-level return race - what the partial unique index does *not* close

The partial unique index prevents two simultaneous `Pending`/`Unknown` **reservations for the same `SaleReturnItemId`**. It does **not** prevent the following race, which is the headline risk Phase B exists to close:

1. Two concurrent `ProcessReturn_Handler` calls, both for the **same original sale line** (`OriginalSaleItemId`).
2. Each call validates `returnQty <= originalQty - alreadyReturned` and passes.
3. Each call creates its **own new `SaleReturnItem` row** (distinct `Id`).
4. Each call creates a `RefundReservation` pointing at its **own** `SaleReturnItemId`.
5. The partial unique index **does not fire** - the two reservations point at different `SaleReturnItemId`s.

Result: two valid-looking returns against one original line. Over-refund.

**Decision: `ProcessReturn_Handler` must acquire a row lock on the original `SaleItem` for the duration of the return transaction** - `SELECT ... FROM sale_items WHERE Id = @originalSaleItemId FOR UPDATE` before the eligibility sum, held until commit. This serializes concurrent return attempts on the same original line; the second waits, re-reads `alreadyReturned` including the first's committed line, and its validation then correctly fails. This is the actual fix for VAL-TRADE-03.

The partial unique index remains valuable as a **second line of defense** at the reservation layer (e.g., against a bug in a future handler that creates two reservations for one `SaleReturnItemId`), but it is not the primary race fix and must not be described as such.

**Scope note:** the `FOR UPDATE` lock is on `sale_items`, not `sale_return_items`, because the invariant is "sum of returns <= original quantity," and the original row is the natural lock target.

---

### 6. Timeout mechanism - lazy sweep, single-transaction determinism

> **Amendment 1 (2026-11-11) - settlement is per reservation.**
> **Amendment 1 (2026-11-11) - settlement is per reservation.**
> `RecordRefund_Command` gains an **optional** `RefundReservationId` field.
> When absent, the handler retains its Phase 5 whole-return behavior (one
> `RefundTransaction` per `SaleReturn`, "already refunded" guard keyed on
> `SaleReturnId`); this path exists only for backward compatibility and for
> returns created before C4. When present, the guard becomes "one refund per
> `RefundReservation`": the handler creates one `RefundTransaction` row keyed
> to the reservation, and `RefundTransaction.RefundReservationId` (nullable FK,
> unique when non-null) is populated. The `SettleRefund_Handler` added in
> Step 4 always passes `RefundReservationId`: it sweeps stale reservations,
> transitions the target `Pending -> Settled` (or `Unknown -> Settled`),
> checks `rowsAffected == 1`, and then dispatches `RecordRefund_Command`.
> A multi-line return therefore produces one `RefundTransaction` per settled
> line, not one per return. This amendment closes the gap between section 5
> (one reservation per `SaleReturnItem`) and the Phase 5 whole-return model.

> **Amendment 2 (2026-11-12) - resolution records a refund.**
> A manual resolution of an `Unknown` reservation follows the same
> money-movement invariant as `SettleRefund`:
> - `Unknown -> Settled` MUST record a `RefundTransaction` via
>   `RecordRefund_Handler` (with `RefundReservationId` set). `Settled`
>   therefore always implies a refund row exists for the reservation.
> - `Unknown -> Failed` MUST NOT record a `RefundTransaction`. `Failed`
>   therefore always implies no refund was paid.
> - `Unknown -> Cancelled` (cancellation, not resolution) MUST NOT record
>   a `RefundTransaction`.
> This makes `RefundReservation.State = Settled` auditable against
> `RefundTransaction.RefundReservationId`: every `Settled` row has exactly
> one refund, every `Failed`/`Cancelled` row has none. Operators who want
> to mark a reservation as "decided but unpaid" use `Failed`, not `Settled`.
> This amendment closes a gap between §6 (which described the transition
> without specifying money movement) and §8 (which requires reports to
> read refund-out totals from `RefundReservation.State = Settled`).



**No background job. No scheduler dependency.** Timeout transitions happen at access points, inside the transaction that accesses the reservation.

**Sweep helper** (called at the start of any reservation-touching handler):

```csharp
// EF Core ExecuteUpdateAsync - single SQL statement, atomic
await _context.RefundReservations
    .Where(r => r.State == RefundReservationState.Pending
                && r.ReservedAt < DateTime.UtcNow.AddSeconds(-60))
    .ExecuteUpdateAsync(s => s
        .SetProperty(r => r.State, RefundReservationState.Unknown));
        // NOTE: ResolvedAt is intentionally NOT set here.
        // Unknown is unresolved, not resolved. See invariant below.
```

**`ResolvedAt` invariant:** `ResolvedAt IS NOT NULL` **iff** `State IN ('Settled', 'Failed', 'Cancelled')`. The sweep (`Pending -> Unknown`) leaves `ResolvedAt = NULL` because `Unknown` is *unresolved pending manual resolution*, not a resolution. Only terminal transitions and `Unknown -> Settled/Failed` set `ResolvedAt`. Reconciliation queries may rely on this invariant (e.g., `WHERE ResolvedAt IS NOT NULL` must not include `Unknown` rows).

**Called at the beginning of:**
- `SettleRefund_Handler`
- `ResolveUnknownRefund_Handler`
- Any refund reconciliation read
- Any report that classifies refund state

**Consistency guarantees - precise claim, not overstated:**

> **Within any single transaction, after the sweep has been called, all reservation reads in that transaction see a consistent classification.** Two reads in the same transaction will not disagree.

> **Two transactions may see different classifications of the same reservation during a 60-second boundary window (up to 60s + max transaction duration).** Example: Transaction A starts at `T+59.9s`, sweeps nothing, reads `Pending`. Transaction B starts at `T+60.1s`, sweeps, reads `Unknown`. Both are correct as of their access time.

This is **acceptable** because:
- No automated financial action depends on the boundary being sharp
- Manual resolution flows check the state at their own access time
- Reports that require as-of-now precision must call the sweep first in their own transaction (documented as a rule, not left implicit)

**Settle-vs-sweep race - how it is actually resolved.** This is a **row-lock + predicate-re-evaluation race**, *not* a unique-index race. Under PostgreSQL `READ COMMITTED`, a `SettleRefund_Handler` transition (`UPDATE ... SET State='Settled' WHERE Id=@id AND State='Pending'`) and a sweep transition (`UPDATE ... SET State='Unknown' WHERE ... State='Pending' AND ReservedAt < now-60s`) may both observe the row as `Pending` when they begin. The first to acquire the row lock wins; the loser blocks, then re-evaluates its `WHERE State='Pending'` predicate against the committed state, and its UPDATE affects **0 rows** - a clean no-op, not a constraint violation.

**Handler contract (mandatory):** every state-transition handler must check `rowsAffected == 1`. A result of `0` means another transaction already transitioned the row; the handler must **re-read the row and act on its current state**, not silently proceed as if it won. Without this check, a "loser" handler could perform a side effect (e.g., issue a refund payment) on a reservation it no longer owns.

The partial unique index is a **separate** defense: it prevents two *new* `Pending`/`Unknown` rows from existing simultaneously for the same `SaleReturnItemId`. It does **not** fire on state transitions within a row.

**Why not a background job:**
- Single-instance standalone POS (per C4 post: "not a distributed service")
- Scheduler adds config, secrets, monitoring, deployment surface
- Test setup complexity (must start scheduler or fake time)
- **Failure-mode comparison, stated honestly:** *both* approaches leave `Pending` rows un-transitioned if the trigger never runs (scheduler: job stopped; lazy sweep: row never accessed). The real difference is not reliability - it's that a `Pending` row nobody accesses is, by definition, a row nobody is waiting on. The only reason to care about a `Pending` row's classification is to access it, and access triggers the sweep. A scheduler's advantage is *proactive* transition of unaccessed rows; for a single-instance POS, that advantage is not worth the dependency.
- Deferred to a future phase if multi-instance deployment ever requires it - the schema supports adding a scheduler later without changing the state machine

---

### 7. Stock coupling - no change to Phase A behavior

**The Phase A return handler's stock increment at `Pending` is correct.** Phase B does not change it.

**The invariant, stated explicitly:** *A refund failure must never roll back the stock increment.* The physical return happened at the moment the customer handed the item over. If the refund subsequently fails, the item is still physically back in the shop. The inventory accounting is correct; the customer-account issue is a separate concern resolved via `Unknown -> Failed` and a new refund attempt (or store credit, or manual resolution).

**What Phase B does NOT change:**
- `InventoryStock.QuantityOnHand` still increments at `SaleReturn` creation
- `AverageCost` still merges via weighted average (Phase A behavior)
- `InventoryLedger` row still written at return creation
- No new condition like "only increment stock if refund settles" - that would be a **behavioral regression** relative to Phase A, and physically incorrect

**What Phase B DOES add:**
- Reservation creation in the same transaction as the return
- Settlement flow (new handler) that transitions reservation state
- Resolution flow for `Unknown`
- Damaged/quarantine disposition is **not** part of Phase B. *(Note: the Phase A session handover lists damaged-disposition as "Owning phase: Phase B." This ADR supersedes that placement - disposition is a distinct concern from refund reservation and belongs with the Phase C/D inventory work. The handover should be amended to point here. Flagged so the two documents do not contradict.)*

**Implication for `ProcessReturn_Handler`:** minimal change. After creating each `SaleReturnItem`, also create one `RefundReservation` in `Pending` state. Same transaction. Same handler. Same stock increment. Plus the `FOR UPDATE` lock from section 5.5.

### 8. Interaction with `SaleReturn.Status`

> **Amendment 1 (2026-11-11) - `ReturnStatus.Completed` added.**
> The `ReturnStatus` enum gains a `Completed` member. `Completed` is set
> when every reservation on a `SaleReturn` has reached a terminal state
> (`Settled`, `Failed`, or `Cancelled`), and supersedes the Phase 5
> `Refunded` value for the meaning "this return is finished being processed".
> `Refunded` remains in the enum for backward compatibility with pre-C4
> rows and is not assigned by any C4 code path. A `Completed` return may
> still contain `Failed` reservations; reports must read refund-out totals
> from `RefundReservation.State = Settled`, not from `SaleReturn.Status`.
> No migration is required - `Status` is stored as `varchar(20)` and accepts
> the new string value. The `ReturnStatus` enum is not switch-exhausted
> anywhere (verified before adding: only direct assignments and equality
> comparisons exist).


**Two independent state fields, not one.**

| Field | Values | Meaning |
|---|---|---|
| `SaleReturn.Status` | `Pending`, `Completed`, `Cancelled` | Whole-return workflow state |
| `RefundReservation.State` | `Pending`, `Settled`, `Failed`, `Unknown`, `Cancelled` | Per-line refund resolution state |

**Transition rule:** when *all* reservations on a `SaleReturn` reach a terminal state (`Settled`, `Failed`, `Cancelled`), the `SaleReturn.Status` transitions to `Completed` (or `Cancelled` if all reservations were `Cancelled`). This is a computed projection, not a manual state change - it should be evaluated by the settlement handler after its own transition.

**`Completed` semantics:** `SaleReturn.Status = Completed` means *all lines have reached a terminal reservation state* - **not** *all refunds were paid*. A `Completed` return may contain `Failed` reservations. Reports must not treat `Completed` as "money out the door"; refund-out totals come from `RefundReservation.State = Settled` rows, not from `SaleReturn.Status`.

**Why two fields, not one:**
- A `SaleReturn` can have multiple `SaleReturnItem` lines
- Each line's refund can settle independently (line 1 settles, line 2 still `Pending`)
- Whole-return `Status` aggregates per-line outcomes
- Existing API contracts referencing `SaleReturn.Status` remain valid - no client changes needed

**Existing `ReturnStatus` enum** (`Pending`, `Completed`, `Cancelled` - from Phase 5) is unchanged. `RefundReservationState` is a **new** enum.

### 9. Forward compatibility - permission gate

`ResolvedByUserId` is captured on every `Unknown -> Settled` or `Unknown -> Failed` transition now, in Phase B. No permission check is enforced in this phase (per C4 post, permission gates are DEC-06 territory, but "credit limits" and "shifts" are later phases that add the actual role infrastructure).

**The field is captured now precisely so a permission gate can be added later without a schema change.** When Phase D or later adds role-based access for refund resolution, the check reads `ResolvedByUserId` for audit and enforces role at the handler entry. No migration needed at that point.

Documented here so a future reviewer doesn't ask "why is `ResolvedByUserId` unused?" - it's forward-compatible capture.

---

## Consequences

**Positive:**

- Double-refund races prevented at the database level (partial unique index, not app-level check)
- Concurrent refunds serialized by constraint violation, not application locking
- Top-level return race serialized by `FOR UPDATE` on the original `SaleItem`
- 60s timeout without scheduler dependency
- Manual resolution path for `Unknown` documented
- Stock increment semantics preserved from Phase A - no behavioral regression
- Audit trail complete: every reservation transition is timestamped and user-attributed (`ResolvedByUserId`)
- `Unknown` state distinguishes "we don't know" from "refund failed" - critical for honest reconciliation

**Negative / accepted risks:**

- Lazy sweep means `Unknown` transition lags by access time. Reports that need as-of-now precision must trigger sweep explicitly. Documented as a rule.
- No background scheduler means `Pending` rows can persist beyond 60s without ever becoming `Unknown` if no access occurs. Acceptable for POS (operator will access the return when reconciling); a future scheduler can be added.
- Partial refunds require multiple `SaleReturnItem` rows. Slightly more data than one-row-per-line-with-partial-reservations, but vastly simpler and safer.
- `ResolvedByUserId` unused in Phase B - forward-compat field, documented.

**Out of scope for this ADR:**

- Damaged/quarantine stock disposition (separate `SaleReturnItem` field, Phase C/D)
- Store credit as refund method (Phase D - the reservation model supports it via `ReservedAmount` regardless of refund tender)
- Exchange flow (Phase B may touch it, but as a separate ADR 003)
- Permission gates on resolution (Phase D+)
- Background scheduler (deferred indefinitely for single-instance POS)

---

## Schema changes (single additive migration)

**New table `refund_reservations`:**

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid | PK, from `TenantAwareEntity` |
| `TenantId` | uuid | from `TenantAwareEntity` |
| `CreatedAt` | timestamptz | from `BaseEntity` |
| `UpdatedAt` | timestamptz | from `BaseEntity` |
| `SaleReturnItemId` | uuid | FK to `SaleReturnItems.Id`, ON DELETE RESTRICT |
| `ReservedQuantity` | numeric(18,3) | full line quantity |
| `ReservedAmount` | numeric(18,2) | full line refundable |
| `State` | varchar(20) | enum as string |
| `ReservedAt` | timestamptz | UTC, immutable |
| `ResolvedAt` | timestamptz | nullable |
| `ResolvedByUserId` | uuid | nullable, forward-compat |
| `ResolutionReason` | varchar(500) | nullable |

**Partial unique index:**

```sql
CREATE UNIQUE INDEX "IX_refund_reservations_SaleReturnItemId_Active"
ON refund_reservations ("SaleReturnItemId")
WHERE "State" IN ('Pending', 'Unknown');
```

**Other indexes:**

- `(TenantId, State)` - reconciliation queries
- `(TenantId, ReservedAt)` - timeout sweep

**No changes to existing tables.**

---

## Implementation plan (Phase B, ~5-6 days)

### Step 1 - ADR 002 (this document)
Commit. No code.

### Step 2 - Schema foundation
- `RefundReservation` entity + `RefundReservationState` enum
- `RefundReservationConfiguration` (with the partial unique index - using EF `HasFilter`)
- `DbSet<RefundReservation>` on `IAppDbContext`
- `ApplyConfiguration` in `BoutiqueDbContext`
- Migration `C4_RefundReservationFoundation`
- Verify `Up()` is additive-only, apply, `has-pending-model-changes` clean

### Step 3 - `ProcessReturn_Handler` integration
- Add `SELECT ... FOR UPDATE` on the original `SaleItem` before the eligibility sum (section 5.5)
- After creating `SaleReturnItem`, create `RefundReservation` in `Pending` state in the same transaction
- Stock increment behavior unchanged
- No state transitions in this handler (reservation stays `Pending` after creation)

### Step 4 - Settlement handler (`SettleRefund_Handler` or similar)
- Input: `RefundReservationId`, refund tender details
- Sweep stale `Pending -> Unknown` first
- Load reservation (must be in `Pending` or `Unknown` - `Settled`/`Failed`/`Cancelled` are terminal)
- Transition `Pending -> Settled` (or `Unknown -> Settled` with `ResolvedByUserId`)
- **Check `rowsAffected == 1`** - if `0`, re-read and act on current state (section 6 handler contract)
- Call existing refund payment logic (or record refund transaction directly)
- Update `SaleReturn.Status` to `Completed` if all reservations on the return are terminal

### Step 5 - Manual resolution handler (`ResolveUnknownRefund_Handler`)
- Input: `RefundReservationId`, target state (`Settled` or `Failed`), reason, `ResolvedByUserId`
- Verify current state is `Unknown`
- Transition to target state with reason, set `ResolvedAt`
- Update `SaleReturn.Status` accordingly

### Step 6 - Sweep helper
- `ExpireStaleRefundReservationsAsync(IAppDbContext, CancellationToken)` - one `ExecuteUpdateAsync`
- Called at the beginning of settlement, resolution, and reconciliation handlers

### Step 7 - Tests (8 integration tests + 1 secondary)

1. **Happy path** - return creates reservation in `Pending`; settle transitions to `Settled`; stock increment and `SaleReturn.Status = Completed`
2. **Top-level concurrent return prevention** - two parallel `ProcessReturn_Handler` calls for the **same original sale line** (`OriginalSaleItemId`) -> serialized by `FOR UPDATE` on `sale_items`; exactly **one** `SaleReturnItem` is created; the second call's validation fails with "return quantity exceeds remaining eligible." *(This replaces the earlier draft test, which tested the trivial "two `Pending` reservations on one `SaleReturnItemId`" case and did not exercise the real race.)*

2b. **Reservation-layer defense (secondary)** - direct insertion of two `Pending` `RefundReservation` rows for the same `SaleReturnItemId` -> second insert fails with unique constraint on the partial index.

3. **Timeout transition** - seed reservation at `ReservedAt = now-61s`, call sweep, state becomes `Unknown`, `ResolvedAt` remains NULL
4. **No premature transition** - seed at `now-59s`, call sweep, state stays `Pending`
5. **Unknown resolution - success** - `Unknown -> Settled` with reason, `ResolvedByUserId` captured, `ResolvedAt` set
6. **Unknown resolution - failure** - `Unknown -> Failed`; new reservation can be created for the same `SaleReturnItemId` (partial index only blocks `Pending`/`Unknown`)
7. **Cancellation** - `Pending -> Cancelled`; new reservation can be created for same `SaleReturnItemId`
8. **`SaleReturn.Status` aggregation** - 2-line return; settle one line, `SaleReturn.Status` still `Pending`; settle second line, `SaleReturn.Status = Completed`

**Total Phase B estimate:** ~5-6 days.

---

## References

- C4 GitHub #5 (owner decisions approved 2026-11-10): DEC-06 refund rules and 60s timeout
- `docs/c4/C4_ADR_001_Costing_Model.md` (Phase A costing model)
- `docs/c4/C4_PHASE_A_CLOSURE.md` (Phase A closure, current state)
- C4 post section 7 (Returns, exchange and refund)
- C4 post section 10 (Architecture - returns must lock/recheck eligibility)
- C4 post section 14 VAL-TRADE-03, VAL-TRADE-07

---

## Addendum — 2026-12-04: A03 ProcessExchange Settlement Exception (Owner-Approved)

**Status:** Approved by owner, per maintainer direction dated 2026-12-04 confirming the A03 settlement rule `ExchangeCreditApplied = min(ReturnValue, ReplacementGrandTotal)` and directing the implementation below. See `docs/c4/C4_A03_Settlement_Owner_Decision.md` for the full decision record.

**Scope:** This addendum applies only to `ProcessExchange_Handler`. It does not alter `ProcessReturn`, `SettleRefund`, `ResolveUnknownRefund`, or any other consumer of `RefundReservation` described elsewhere in this ADR.

**Exception:** `ProcessExchange` may create **two** `RefundReservation` rows against the same `SaleReturnItemId`, both constructed directly in the `Settled` state within `ProcessExchange`'s single atomic transaction, when a return line's value must be divided between exchange credit and an actual customer refund. Both rows are written in the same `SaveChangesAsync`/transaction as the rest of the exchange; neither is ever left in `Pending` or `Unknown`.

**Why this does not weaken the model above:**
- The partial unique index (`IX_refund_reservations_SaleReturnItemId_Active`, `WHERE "State" IN ('Pending','Unknown')`) is unaffected: it does not restrict `Settled` rows, so no schema or index change is required.
- The race this ADR's "one reservation per line" model protects against (two independent requests settling the same still-open obligation) cannot occur here: both rows are created and resolved together, inside one transaction, with nothing left outstanding for a second request to race against.
- `SaleReturnItem.ReturnQuantity` (and the inventory restock it drives) is never split. Only the *financial* allocation (`ReservedAmount`) is divided across the two rows; physical stock movement remains whole-unit, exactly as today.

**New field:** `RefundReservation.AllocationKind` (`ExchangeCredit | Refund`) distinguishes the two rows' purpose, mirroring the same distinction already present on `RefundTransaction.RefundMode`. See `docs/c4/C4_A03_Settlement_Owner_Decision.md` §3 for the additive migration.

**Convention for the split companion row:** when a line is split, the first (primary) `RefundReservation` row retains the line's full `ReservedQuantity`; the second (companion) row records `ReservedQuantity = 0`. This avoids double-counting the physical return quantity in any report that sums `ReservedQuantity` across reservations, while `ReservedAmount` still sums correctly across both rows to the line's full value.

---

## Addendum - 2026-12-04: P1-E Refund Confirmation Distinction

**Status:** Documents an existing, already-implemented distinction. No behavior changes as a result of this addendum - it closes a documentation gap flagged in `C4_REVIEW_AND_CLOSURE.md` (outstanding item P1-E), where `RefundTransaction.ConfirmationStatus` and its doc comments point here ("P1-E note") but no such note previously existed in this file.

**The reviewer's concern:** `RefundReservation.State` transitioning to `Settled` was being read by some consumers as "money has left the shop," but for UPI refunds a reference number recorded at that moment is not proof the customer actually received the money - it conflates "recorded" with "confirmed."

**The three states, and what each one means for real money movement** (`RefundConfirmationStatus`, on `RefundTransaction`, independent of `RefundReservation.State`):

| State | Meaning | Set by | When |
|---|---|---|---|
| `Confirmed` | Money (or store credit) has actually left the shop / been issued. | `RecordRefund_Handler` | Immediately, for Cash and StoreCredit - cash is counted into the customer's hand and store-credit issuance is this system's own atomic ledger write; both are fully within the system's own control, so there is nothing further to verify. |
| `PendingConfirmation` | A refund attempt has been recorded, but whether the money actually reached the customer has not yet been independently verified. | `RecordRefund_Handler` | Immediately, for UPI only - a reference number alone does not prove the transfer succeeded on the customer's side. |
| `FailedConfirmation` | The UPI transfer was checked and did not go through; no money left the shop for this attempt. | `ConfirmUpiRefund_Handler` | When a manager independently verifies the external UPI payment and finds it did not succeed. |

A manager moves a `PendingConfirmation` row to `Confirmed` or `FailedConfirmation` via `ConfirmUpiRefund_Handler`, after checking the UPI transaction outside this system (bank statement, UPI app, etc.), recording a mandatory `ConfirmationNote` either way as the audit trail for that check.

**What this does *not* change:** `RefundReservation.State` still transitions to `Settled` at the moment the refund is recorded, for all three payment modes, exactly as the rest of this ADR describes - this was an explicit owner decision (Option A, 2026-11-23) to keep the reservation state machine unchanged. `ConfirmationStatus` is an orthogonal, additional fact recorded on the `RefundTransaction` row itself, not a new reservation state.

**The rule this creates for every consumer:** any report, dashboard, or reconciliation figure claiming to show money that has *actually* left the shop (`RefundedAmount` in return history, cash-drawer reconciliation, etc.) must read `ConfirmationStatus`, not merely the existence of a `RefundTransaction` row or `RefundReservation.State == Settled`. A `PendingConfirmation` UPI refund is a recorded intent, not yet a confirmed outflow.
