# ADR 007 - C4: Exchange = Return + New Sale

**Status:** Proposed (direction approved by owner 18 Nov 2026: "Return + new sale"; settlement details in Section 5 need owner sign-off)
**Date:** 2026-11-18
**Related:** ADR 002 (Refund Reservation Model), ADR 004 (Store Credit), ADR 005 (Shifts), DEC-06 (limits/approvals), C4 P0 corrections (P0-1..P0-6), C4 review of 2026-11 (exchange findings)

---

## 1. Context

`ProcessExchange_Handler` returns items from a posted sale and issues a replacement variant in one step. It writes a `SaleReturn` + items, restocks the returned items, decrements the replacement's stock, and stores `ExchangeTransaction.DifferenceAmount = qty x SellingPrice - returnedValue`. It does not post a sale for the replacement.

Defects in the current model (from the review plus code inspection on 18 Nov):

| # | Defect | Effect |
|---|---|---|
| X1 | Replacement priced at `SellingPrice` with no GST calculation | Tax on the outgoing goods is never charged or reported |
| X2 | Positive `DifferenceAmount` is recorded but never tendered | Customer can leave without paying; no payment, no cash in any shift |
| X3 | Negative difference has no settlement path (legacy refund on exchanges is blocked to prevent double payment) | Customer is owed money the system cannot pay |
| X4 | No sale / invoice / cost snapshot for the replacement | Revenue understated (the return side reduces ReturnsGross, the issue side adds nothing to SalesGross); no COGS; no GST invoice for the goods handed over |
| X5 | Return side bypasses the P0-5 cashier return limit and creates no refund reservations | Above-limit value can leave via exchange without approval; exchange returns use a different state model from every other return |
| X6 | `ReplacementQuantity` cast to `int` | Fractional quantities (metres of fabric) truncated |
| X7 | Not shift-aware (P0-6) | Any cash portion of the difference is unattributed |

All seven defects come from the same root cause: an exchange is modelled as its own kind of transaction, so it skips the rules and records that returns and sales already go through.

## 2. Decision

An exchange is **a normal return plus a normal posted sale, committed atomically and linked**. It is not its own kind of financial transaction.

1. **Return leg** - exactly `ProcessReturn` semantics: `ReturnQuoteBuilder` amounts (P0-1/P0-2), refund reservations per line (ADR 002), the cashier return limit and manager token (P0-5), cost-layer restock.
2. **Sale leg** - exactly `CompleteSale` semantics for the replacement line(s): `SaleCalculator` (GST, discounts, discount-approval threshold), invoice number, cost snapshot, stock decrement, payment splits, shift attribution (P0-6).
3. **Link** - the return value is applied to the new sale as a tender of a new non-cash payment mode **`ExchangeCredit`**, and the return's reservations are settled with the same mode. `ExchangeTransaction` becomes a link row: `SaleReturnId`, `ReplacementSaleId`, `ExchangeCreditApplied`; the replacement fields are kept for history but no longer drive any figure.
4. **Atomicity** - one database transaction; the return and the sale either both post or neither does. The sale leg reuses the CompleteSale posting code (extracted into a service the handler and the exchange both call), not a re-implementation.

## 3. Consequences

- X1/X4: replacement GST, invoice, revenue and COGS come from the normal sale path; daily SalesGross and ReturnsGross both move, so NetTrade = difference actually transacted.
- X2: if the new sale exceeds the exchange credit, the remainder must be tendered like any sale (cash needs an open shift).
- X3: if the credit exceeds the new sale, the leftover reservations are settled as normal refunds (cash/UPI/store credit) - see 5.2.
- X5: the return leg enforces the cashier limit; the token payload covers the return lines and total exactly as for `ProcessReturn`.
- X6: quantities use `decimal` end to end.
- X7: shift attribution comes free from both legs.
- Reports: no special exchange line is needed; an exchange appears as one return and one sale. `ExchangeCredit` tenders are excluded from cash lines and shown as a non-cash tender.
- Existing exchange rows (pre-ADR) are left as they are (forward-only). They keep `DifferenceAmount` for history and are labelled "legacy exchange" in return detail.

## 4. Data model (proposed, forward-only migration)

- `PaymentMode.ExchangeCredit` (enum stored as int/string as today - no column change).
- `payment_splits.ExchangeSaleReturnId` (nullable FK) on an ExchangeCredit split.
- `refund_transactions` rows with `RefundMode = ExchangeCredit` settle the return's reservations; they reference the replacement sale via `ExchangeTransaction`.
- `exchange_transactions`: add `ReplacementSaleId` (nullable for legacy rows), `ExchangeCreditApplied decimal(18,2)`; `ReplacementQuantity` int -> decimal(18,3).
- Invariant (checked in code, asserted in tests): `ExchangeCreditApplied = SUM(ExchangeCredit refund rows for the return) = ExchangeCredit split amount on the replacement sale`.

## 5. Settlement rules - need owner sign-off

5.1 **Credit applied** = min(return value R, replacement sale grand total G).

5.2 **R > G (customer is owed R - G).** Reservations are settled in line order with ExchangeCredit until G is used. Because P0-4 requires a reservation to be settled for exactly its `ReservedAmount`, a reservation that straddles the boundary is created as two reservations at return time (one for the exchange-credit part, one for the remainder). The remainder reservations are then settled by the cashier as a normal refund, in the same screen, in the mode the customer chooses. *Recommended.* Alternative: force the remainder to store credit (simpler, but walk-in customers cannot hold store credit).

5.3 **G > R (customer pays G - R).** Normal tenders on the replacement sale; the sale is not posted until fully tendered, or posted as a credit sale for an identified customer within limits (ADR 004).

5.4 **Approvals.** The return-limit check uses the return value R (not the net difference), matching DEC-06 "return value"; replacement-line discounts above 10% need the usual discount approval. One manager PIN entry can issue both tokens in the UI, but they remain two tokens bound to two payloads.

5.5 **Even exchange (R = G).** No cash moves; no shift is needed unless another tender is used.

## 6. Alternatives considered

- **Keep a separate exchange transaction and add GST + tender to it.** Rejected: repeats SaleCalculator, invoice, cost and shift logic in a second place; the review's findings are what that second place produces.
- **Return to store credit, then a sale redeeming store credit.** Close, but excludes walk-in customers and leaves a visible store-credit balance movement for what the customer sees as one swap.

## 7. Implementation outline (after sign-off)

1. Extract the CompleteSale posting core into `SalePostingService` (no behaviour change; the existing CompleteSale tests must stay green).
2. Add `ExchangeCredit` mode, migration (Section 4).
3. Rewrite `ProcessExchange` on top of `ProcessReturn` core + `SalePostingService` inside one transaction; settlement per Section 5.
4. Disable the legacy exchange code path; keep read support for legacy rows.
5. UI: exchange screen = return lines (with live quote + approval, as ProcessReturn) + replacement cart (as POS) + settlement summary showing R, G, credit applied, amount to pay / refund.
6. Tests: R < G with cash (needs shift), R > G with straddling reservation, R = G, above-limit return needs token, GST on replacement in the daily report, atomic rollback when the sale leg fails, fractional quantity.
