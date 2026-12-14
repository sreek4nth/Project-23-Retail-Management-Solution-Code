# C4 Phase B Closure - Refund Reservations

**Status:** Complete
**Branch:** `phase-c4-costing`
**Closure commit:** (this document)
**Preceding HEAD:** `12998d6`

---

## 1. Summary

Phase B introduces the `RefundReservation` entity that locks refundable
entitlements per `SaleReturnItem` line, making double-refund races
structurally impossible at the database level. The design is documented in
`C4_ADR_002_Refund_Reservation_Model.md` (with two amendments).

All seven steps from ADR 002 §6 are implemented and tested. Nine integration
tests pass against the real `boutiquepos_c1` Postgres database.

---

## 2. Step-by-step delivery

| Step | Delivered | Commit(s) |
|---|---|---|
| 1 - ADR 002 | Design document + 2 amendments | `4621365`, `21d065b`, `dcbd40b`, `2a43f7b` |
| 2 - Schema foundation | `RefundReservation`, enum, config, migration | `59dcdf6` |
| 3 - `ProcessReturn` integration + tests 1, 2, 2b | `FOR UPDATE` lock + `Pending` reservation per line | `7c4771a`, `4a30e24` |
| 4 - `SettleRefund` + tests 4, 5, 9 | Sweep, `rowsAffected == 1`, `RecordRefund` dispatch, atomic transaction | `226393d`, `109e7bd`, `6f0a4a0`, `d388668` |
| 5 - `ResolveUnknownRefund` + tests 6, 7, 8 | `Unknown -> Settled` records refund; `Unknown -> Failed` does not | `00a0138` |
| 6 - Sweep helper | `RefundReservationSweeper.SweepAsync`, called in both handlers | `109e7bd`, `12998d6` |
| 7 - Tests | 9 total (3 + 6) | distributed |

---

## 3. New types and endpoints

### Entities and enums

- `RefundReservation : TenantAwareEntity` - per-line refund lock, whole-line, immutable `ReservedAmount`.
- `RefundReservationState` - `Pending, Settled, Failed, Unknown, Cancelled`. Terminal states (`Settled`, `Failed`, `Cancelled`) are immutable; `Unknown` is terminal-until-resolved.
- `ReturnStatus.Completed` - all reservations terminal, distinct from `Refunded` (Phase 5 legacy).
- `RefundTransaction.RefundReservationId` - nullable FK, unique when non-null, links a refund to the reservation it settles.

### Handlers

- `SettleRefund_Handler` (new) - sweeps stale, transitions `Pending/Unknown -> Settled` with `rowsAffected == 1` check, dispatches `RecordRefund_Command`.
- `ResolveUnknownRefund_Handler` (new) - sweeps stale, transitions `Unknown -> Settled` (records refund) or `Unknown -> Failed` (no refund).
- `RefundReservationSweeper` (new) - static `SweepAsync`, lazy 60s sweep `Pending -> Unknown`, no `ResolvedAt` set.
- `ProcessReturn_Handler` (modified) - `FOR UPDATE` lock on `sale_items`, `Pending` reservation per `SaleReturnItem`.
- `RecordRefund_Handler` (modified) - dual-mode: per-reservation when `RefundReservationId` set, legacy whole-return when null.

### Endpoints

- `POST /api/returns/settle-refund` - `SettleRefund_Command`
- `POST /api/returns/resolve-refund` - `ResolveUnknownRefund_Command`

### Migrations

- `20261111085014_C4_RefundReservationFoundation` - `RefundReservations` table + partial unique index.
- `20261111092625_C4_RefundTransaction_ReservationLink` - `RefundTransaction.RefundReservationId` FK + filtered unique index.

Both migrations are additive-only. No drops, renames, or nullability tightening.

---

## 4. Tests delivered (9 of 9)

### `ProcessReturn_CostLayerTests` (3 tests) - `4a30e24`

1. `Return_CreatesPendingReservation_AndIncrementsStock` - happy path.
2. `Concurrent_Returns_OnSameSaleItem_Serialize_AndSecondFails` - top-level race, `FOR UPDATE` primary defense.
2b. `TwoPendingReservations_ForSameSaleReturnItem_ViolatePartialUniqueIndex` - secondary defense.

### `SettleRefund_CostLayerTests` (6 tests) - `6f0a4a0`, `d388668`, `00a0138`

4. `Sweep_TransitionsStalePending_ToUnknown_WithoutResolvedAt` - timeout transition.
5. `Sweep_DoesNotTransition_YoungPending` - no premature transition.
6. `ResolveUnknown_ToSettled_RecordsRefundTransaction` - resolution success records `RefundTransaction`.
7. `ResolveUnknown_ToFailed_NoRefundRecorded_AndNewReservationAllowed` - failure records no refund; new reservation permitted.
8. `ResolveUnknown_RejectsNonUnknownState` - only `Unknown` can be resolved.
9. `SettleBothReservations_TransitionsStatus_PendingThenCompleted` - `SaleReturn.Status` aggregation.

All nine run against `boutiquepos_c1` using `[PostgreSqlC1Fact]`; they skip when `ConnectionStrings__DefaultConnection` is unset.

---

## 5. ADR amendments

### Amendment 1 - per-reservation settlement (`21d065b`, corrected `dcbd40b`)

- `RecordRefund_Command` gains an **optional** `RefundReservationId`.
- When set, the guard is one-refund-per-reservation and the refund row carries the FK.
- When absent, Phase 5 whole-return behavior is preserved (backward-compatible).
- `ReturnStatus.Completed` added - "all reservations terminal", distinct from `Refunded`.

### Amendment 2 - resolution records refund (`2a43f7b`)

- `Unknown -> Settled` MUST record a `RefundTransaction`.
- `Unknown -> Failed` MUST NOT record a `RefundTransaction`.
- `Unknown -> Cancelled` MUST NOT record a `RefundTransaction`.
- Makes `Settled` auditable against `RefundTransaction.RefundReservationId`.

---

## 6. Deliberate deviations from ADR 002

| ADR text | Implementation | Reason |
|---|---|---|
| `ExpireStaleRefundReservationsAsync` | `RefundReservationSweeper.SweepAsync` | Shorter; behavior identical. |
| (no transaction specified) | Explicit `BeginTransactionAsync` in settle and resolution handlers | Ensures state transition and refund record commit atomically. Correctness improvement, not contradiction. |
| (no table name for `FromSqlRaw`) | `sale_items` resolved from EF model via `IAppDbContext.Model` | Avoids hardcoded snake_case table name drift. |

---

## 7. Known limitations / deferred

| Limitation | Owning phase | Note |
|---|---|---|
| Exchange flow's `ReturnLedger`/`InventoryLedger` alignment | Phase B (exchange flow) | Separate ADR 003 likely. |
| Damaged-stock disposition | Phase C/D | Per ADR 002 §7. |
| `EF1003` warning on `FromSqlRaw` | — | Intentional; table name from EF metadata, not user input. |
| Legacy `RecordRefund` whole-return path | — | Retained for pre-C4 returns; no new callers should use it without `RefundReservationId`. |

---

## 8. C4 progress after Phase B

| Workstream | Status |
|---|---|
| Phase A - Costing | Complete (100%) |
| Phase B - Refund reservations | Complete (100%) |
| Phase C - Supplier bills & 3-way match | Not started |
| Phase D - Store credit & credit limits | Not started |
| Phase E - Shifts & cash close | Not started |
| Phase F - Reports & exports | Blocked on A-E |
| Phase G - Golden-day fixture & validation | Blocked on A-E |
| Phase H - Review, corrections, closure | Not started |

**Overall C4: ~60%**

---

## 9. Next workstream

**Phase C - Supplier bills & 3-way match.** Depends on Phase A costing (complete) and Phase B returns (complete). Likely requires its own ADR. See `docs/c4/` for the Phase A and Phase B design documents as templates.
