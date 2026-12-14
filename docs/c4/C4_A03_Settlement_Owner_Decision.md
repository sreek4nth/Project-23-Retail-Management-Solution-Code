# A03 Settlement — Owner Decision Document (Final, Draft — Pending Owner Decision)

**Proposed filename:** `docs/c4/C4_A03_Settlement_Owner_Decision.md`

---

## Recommended decision and exact approval request

**Recommendation:** Adopt `ExchangeCreditApplied = min(R, G)` as a literal, exception-free rule, achieved by allowing **two monetary allocations against one unsplit `SaleReturnItem`, both created already-`Settled`, only within `ProcessExchange`'s single atomic transaction** (never for the deferred `ProcessReturn`/`SettleRefund` path). This design is **verified to be supported by the existing schema and EF relationship**, subject to three concrete, mechanical code changes identified below — it requires no migration to the existing reservation uniqueness constraint.

**Exact approval request to put to the owner:**
> "Approve ExchangeCreditApplied = min(R,G) as the final A03 settlement rule, implemented via two immediately-Settled monetary allocations against one unsplit SaleReturnItem, atomic to ProcessExchange only. Approve the accompanying ADR 002 (C4 Refund Reservation Model) addendum describing this narrow exception, to be adopted into its text only upon this approval — that ADR remains unchanged until then. Approve adding `AllocationKind` to `refund_reservations` as a subsequent, additive migration. Approve including ProcessExchange idempotency-key protection in this implementation's scope, extending the existing `PostedOperation` mechanism."

This is a request for the owner to make — **nothing above has been approved**. ADR 002 (C4 Refund Reservation Model) remains `Accepted`, as currently written, unchanged; ADR 007 §5 remains `Proposed... settlement details need owner sign-off` (per its own status line) — this document is what completes that sign-off, if approved.

---

## 1. Recommended financial rule

- **Rule:** `ExchangeCreditApplied = min(R, G)`, with no residual case, for every return/replacement combination — including discrete-quantity lines.
- **Mutually exclusive cases:** when `G > R`, only `customerOwes = G − min(R,G)` is nonzero (additional payment); when `R > G`, only `leftoverOwed = R − min(R,G)` is nonzero (refund). Under this rule both can never be simultaneously positive — the current code's defect (verified: confined to `R > G`, discrete lines, budget misaligned at a unit boundary) is eliminated at the source, not netted around after the fact.
- **How the discrete-unit problem is addressed:** today, `RefundReservation` is one row per `SaleReturnItem`, so a line's value can only be split by splitting its `ReturnQuantity` — impossible for a single indivisible unit. The fix lets the line's *value* split into two reservation rows while its `ReturnQuantity` (and the inventory restock built from it) stays whole and unsplit.

## 2. Reservation policy — verified feasible, subject to listed code changes

- **Verified — schema level:** `IX_refund_reservations_SaleReturnItemId_Active` (checked against the ADR 002 text, the live EF configuration, and the migration) restricts only `State IN ('Pending','Unknown')`. Two `Settled` rows against the same `SaleReturnItemId` do not violate it. **No migration to this constraint is required.**
- **Verified — EF model level:** the `RefundReservation` → `SaleReturnItem` relationship is already configured `HasOne(...).WithMany()` — one-to-many at the model level, with no reverse singular navigation on `SaleReturnItem` to contradict. The two-allocation design fits the existing model as-is.
- **Verified — downstream reads:** every handler that filters `RefundReservation` by `State` (`RecordRefund_Handler`, `SettleRefund_Handler`, `ResolveUnknownRefund_Handler`, `SettleReturnRefunds_Handler`, the sweeper) keys on `Pending`/`Unknown`; rows created directly as `Settled` never enter those states and are structurally unaffected. `GetReturnById_Handler`'s reservation query already returns a list, not a single row.
- **Required code change #1 (confirmed necessary):** `ProcessExchange_Handler.cs`'s reservation lookup (`refundReservations.ToDictionary(r => r.SaleReturnItemId)`) throws on a duplicate key today. It must become a **multi-value lookup** (e.g. `Dictionary<Guid, List<RefundReservation>>` or `ILookup<Guid, RefundReservation>`) before two rows per line can be processed.
- **Proposed exception, precisely scoped:** `ProcessExchange` may create two `RefundReservation` rows against one `SaleReturnItem`, both constructed directly in the `Settled` state within the same atomic transaction (never passing through `Pending`/`Unknown`). Because neither row is ever left unresolved, the existing double-refund race defense (built for cross-request deferred settlement) is never engaged for these rows.
- **`ProcessReturn`/`SettleRefund` unchanged:** the deferred, single-reservation, `Pending`-then-settled-later flow is untouched. This exception is additive and `ProcessExchange`-only.
- **Quantity vs. allocation:** `ReturnQuantity` on `SaleReturnItem` (and the inventory restock it drives) stays exactly as today — whole, unsplit. The split applies only to monetary allocation (`ReservedAmount` across two rows).

## 3. Engineering consequences

*(Labeled: **[V]** = verified by direct inspection, **[P]** = proposed design, not yet built)*

- **[P] `AllocationKind`:** add a nullable/defaulted column to `refund_reservations` (`ExchangeCredit | Refund`) — an additive migration, no backfill required. A separate, later engineering artifact from the ADR 002 addendum text — see §4.

- **[V — required code change #1]** `ProcessExchange_Handler.cs` reservation-lookup fix, as above.

- **[V — required code change #2] Exclude `ExchangeCredit` from customer `RefundedAmount`, and display it separately.** `GetReturnById_Handler.cs`'s current computation —
  ```
  RefundedAmount = refunds
      .Where(rf => rf.ConfirmationStatus == RefundConfirmationStatus.Confirmed)
      .Sum(rf => rf.RefundAmount),
  ```
  sums **every** `Confirmed` `RefundTransaction` with no filter on `RefundMode`. Since the already-committed A03 code creates `ExchangeCredit` transactions with `ConfirmationStatus = Confirmed`, **`RefundedAmount` in return history today already overstates actual money refunded by including exchange-credit amounts** — a pre-existing defect, confirmed present regardless of whether this document is approved. Required fix: exclude rows where `RefundMode == ExchangeCredit` from `RefundedAmount`, and surface the excluded amount as its own field (e.g. `ExchangeCreditAppliedAmount`) so return history shows "Refunded to customer" and "Applied as exchange credit" as two distinct, correctly-labeled figures — never combined.

- **[V — required code change #3] Extend `PostedOperation` idempotency to `ProcessExchange`.** Verified: the mechanism (`posted_operations` table, keyed `(TenantId, OperationKey)`, with an `OperationType` discriminator already designed for reuse across operation kinds) is generic, not `CompleteSale`-specific; the claim is an atomic `INSERT ... ON CONFLICT DO NOTHING` inside the ambient transaction, confirmed race-safe under concurrent identical requests; `PostedOperation`'s own doc comment confirms the row persists only if the posting transaction committed, preserving atomicity; `ProcessExchange_Handler.cs`'s transaction setup is structurally identical to `CompleteSale_Handler.cs`'s, so the claim/replay block fits at the equivalent point with no conflict. Four concrete additions are required, with no redesign of the mechanism itself:
  1. Add `OperationKey` property + validation to `ProcessExchange_Command`.
  2. Add an exchange-specific `ComputeFingerprint(ProcessExchange_Command)` (the existing one is private and typed to `CompleteSale_Command`).
  3. Wire an `Idempotency-Key` header into `ReturnsController.cs`'s `ProcessExchange` action (currently absent — confirmed, unlike `SalesController.cs`).
  4. Use a distinct `OperationType` value (e.g. `"ProcessExchange"`) so replay lookups never collide with `CompleteSale` rows.

  **Recommendation (reasoning unchanged from prior verification): include this in the A03 implementation scope, not deferred.** `CompleteSale` already requires idempotency protection for a single financial posting; `ProcessExchange` performs two (return + sale) atomically, a strictly greater exposure, and has no such protection today. This requires owner approval to include in scope — see the approval request above.

- **[Unresolved — unverified, not assumed] Margin/COGS reporting:** believed to key off `SaleReturnItem`'s cost-layer restock, not `RefundReservation`, so unaffected by the split — not independently confirmed across every margin-report query. Needs confirmation from whoever owns those reports before implementation.

- **Regression tests:** equal-value, `G>R`, `R>G` (including the defect-reproducing discrete-unit-straddling case), GST-inclusive/exclusive, a concurrent-exchange test confirming the two new rows never collide with the `Pending`/`Unknown` race defense, a return-history display test confirming `RefundedAmount` excludes exchange credit, and — if idempotency is approved — a duplicate-request replay test for `ProcessExchange`.

## 4. Approval boundary

Decisions requiring explicit owner sign-off, **and only these**:
1. Adopt `ExchangeCreditApplied = min(R,G)` with no exception, via the two-allocation mechanism above.
2. Approve an addendum to **ADR 002 (C4 Refund Reservation Model)** — not to be confused with the unrelated, earlier-phase "C1 ADR-002" referenced in `PostedOperation.cs`'s doc comment, a different document entirely. Until this approval, ADR 002's text is unchanged. This is a documentation action, distinct from and prior to the engineering action of adding `AllocationKind` in a later migration (§5) — the two are sequenced separately, not simultaneous.
3. Approve `AllocationKind` as an additive migration.
4. Approve including `ProcessExchange` idempotency-key protection in this implementation's scope (the four changes in §3).

Not bundled into this request: Decisions 2 (Product discrete/continuous classification) and 4 (general tender-method/net-settlement policy) from the earlier decision record — unrelated C4 decisions, not reopened here.

## 5. Implementation and closure sequence

1. Owner approval of §4's four items.
2. ADR 002 (C4 Refund Reservation Model) addendum text drafted and recorded — documentation only, no schema or code change yet.
3. Implementation: `AllocationKind` migration; `ProcessExchange_Handler` dual-allocation logic and multi-value reservation lookup; `GetReturnById_Handler` `RefundedAmount` exclusion and separate exchange-credit display; idempotency-key support (four changes); frontend/refund-history display update.
4. Targeted tests: the matrix in §3.
5. Full backend + frontend regression (the maintainer's outstanding request from the 3 December review).
6. Evidence/handover reconciliation closing out A03 against this final rule.

---

**Document used:** confirmed source findings from this engagement's A03 investigation and the final technical verification just completed (partial unique index predicate, EF one-to-many relationship, downstream reservation-query behavior, the `RefundedAmount` exclusion gap in `GetReturnById_Handler.cs`, the `PostedOperation` idempotency mechanism's generic design and transactional atomicity, the confirmed absence of idempotency wiring in `ReturnsController.cs`, and the distinct C1-phase vs. C4 ADR-002 naming clarification). No source code, tests, ADRs, database, or Git state were modified — this message is the document content only.
