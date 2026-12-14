# C4 Manual UI Walkthrough — screen -> API -> DB -> report

Purpose: exercise every new/changed C4 screen through the real running app
(not just automated tests), and confirm each one all the way down to the
database and the daily report. Do each part in order; don't skip the DB
checks, they're the actual evidence. All table/column names below were
pulled from the actual EF model (`BoutiqueDbContextModelSnapshot.cs`), not
guessed — they should match exactly.

Prereqs (should already be done):
- `docs/c4/c4_walkthrough_seed.sql` run against `boutiquepos_c1`
- Backend running (`dotnet run --launch-profile https` in `backend/BoutiquePOS.API`)
- Frontend running (`npm run dev` in `frontend/boutiquepos-web`, usually `http://localhost:5173`)

Login for all parts: Store ID `c4-walkthrough`
- Owner:    owner@c4walkthrough.test   / Walkthrough!2026
- Manager:  manager@c4walkthrough.test / Walkthrough!2026   (PIN: 1234)
- Cashier:  cashier@c4walkthrough.test / Walkthrough!2026

For every "Check the DB" step below, run from `backend`:
```powershell
$psql = (Get-ChildItem "C:\Program Files\PostgreSQL" -Recurse -Filter psql.exe | Select-Object -First 1).FullName
& $psql -h localhost -p 5432 -U postgres -d boutiquepos_c1 -c "<query>"
```
(It'll prompt for the postgres password each time — that's expected.)

---

## Part 0 — Catalog setup (as Owner)

The walkthrough tenant starts with zero products, so this creates one real
product to sell. Log in as the **Owner**.

1. **Catalog > Categories** — add a category named `Walkthrough Apparel`.
2. **Catalog > Products** — add a product:
   - Name: `Walkthrough Kurti`
   - Category: `Walkthrough Apparel`
   - HSN code: `6204` (anything valid is fine)
   - GST rate: `12`
3. Open that product's **Variants** page, add a variant:
   - SKU: `WALK-KURTI-M`
   - Size: `M`
   - Cost price: `800`
   - Selling price: `1500`
   - MRP: `1800`
4. **Inventory > Stock Entry** — add opening stock for `WALK-KURTI-M`: quantity `20`, at cost price `800`.

**Check the DB:**
```sql
SELECT "Name", "ProductCode" FROM "Products" WHERE "Name" = 'Walkthrough Kurti';
SELECT "Sku", "SellingPrice", "CostPrice" FROM "ProductVariants" WHERE "Sku" = 'WALK-KURTI-M';
SELECT "MovementType", "QuantityChange", "QuantityAfter" FROM inventory_ledger
WHERE "ProductVariantId" = (SELECT "Id" FROM "ProductVariants" WHERE "Sku"='WALK-KURTI-M');
```
Expect: the product/variant exist with the values above, and one
`inventory_ledger` row with `MovementType` = `StockEntry`, `QuantityChange` =
20.

---

## Part 1 — My Shift (open), as Cashier

Log out, log in as **Cashier**.

1. Go to **My Shift**. It should show no open shift and a form to open one
   (opening float — enter `500`).
2. Open the shift.

**Check the DB:**
```sql
SELECT "Id", "CashierUserId", "Status", "OpeningFloat", "StoreId", "OpenedAt"
FROM shifts ORDER BY "OpenedAt" DESC LIMIT 1;
```
Expect: one new row, `Status` = 0 (Open), `OpeningFloat` = 500.00, `StoreId`
populated (this is the "pin the store on first shift" P0-6 behavior).

Also confirm the banner: **Billing > POS** page should now show the shift as
open instead of refusing to let you sell (no `no_open_shift` banner).

---

## Part 2 — Price override on a sale (P0-5), as Cashier + Manager PIN

Still logged in as **Cashier**, on **Billing > POS**.

1. Search/add `WALK-KURTI-M` to the cart (catalogue price should show ₹1500).
2. Use the "Sell at ₹" override control on that line — change it to `1200`.
   You should see the catalogue price struck through and a note that the
   price change needs manager approval.
3. Complete the sale with **Cash** payment, amount tendered `1200` (or more,
   to test change).
4. When prompted for manager approval, enter manager email
   `manager@c4walkthrough.test` and PIN `1234`.
5. Confirm the sale completes and the receipt shows ₹1200 as the line
   price with GST calculated on 1200 (not 1500).

**Check the DB:**
```sql
SELECT "Id", "GrandTotal", "ShiftId" FROM sales ORDER BY "CreatedAt" DESC LIMIT 1;
SELECT "UnitPrice", "ListUnitPriceSnapshot", "Quantity" FROM sale_items
WHERE "SaleId" = (SELECT "Id" FROM sales ORDER BY "CreatedAt" DESC LIMIT 1);
SELECT "Action", "Description" FROM audit_logs WHERE "Action" = 100 ORDER BY "OccurredAt" DESC LIMIT 1; -- SalePriceOverridden
```
Expect: `UnitPrice` = 1200.00, `ListUnitPriceSnapshot` = 1500.00, the sale's
`ShiftId` matches the shift from Part 1, and an audit row for the override.
GrandTotal should reflect 1200 + 12% GST = 1344 (for qty 1), not 1680.

**Note the sale's Id (or just remember "the sale from Part 2") — Part 3 voids
this exact sale.**

---

## Part 3 — Void that sale (P0-5), as Cashier + Manager PIN

Still on the cashier's session, open the sale from Part 2 (via **Sales
Report**, **Billing > POS** history, or `/invoices/{saleId}`).

1. Find the **Void** action on the invoice/sale detail screen.
2. You'll need a manager void token first — enter manager email/PIN
   (`manager@c4walkthrough.test` / `1234`) and a reason, e.g. "wrong item,
   testing void flow".
3. Confirm the void.
4. The screen should now show a VOID / cancelled banner and the invoice
   should visually mark the sale as voided.

**Check the DB:**
```sql
SELECT "SaleId", "Reason", "CashReturned", "VoidedByUserId" FROM sale_voids ORDER BY "VoidedAt" DESC LIMIT 1;
SELECT "VoidedAt" FROM sales WHERE "Id" = (SELECT "SaleId" FROM sale_voids ORDER BY "VoidedAt" DESC LIMIT 1);
SELECT "MovementType", "QuantityChange" FROM inventory_ledger WHERE "MovementType" = 'SaleVoid' ORDER BY "CreatedAt" DESC LIMIT 1;
```
Expect: one `sale_voids` row for that sale, `sales."VoidedAt"` is now set, and
a `SaleVoid` inventory ledger row putting the `WALK-KURTI-M` unit back
(qty 20 again — check **Inventory > Current Stock**).

**Check the report:** go to **Reports > Sales Report** for today's date. The
voided sale's amount must NOT be included in the gross sales total.

---

## Part 4 — A second sale to return later, as Cashier (no override)

Still logged in as Cashier, on **Billing > POS**:

1. Add `WALK-KURTI-M` at its normal catalogue price (₹1500), no override.
2. Complete with Cash, exact amount.

This sale stays active — it's what Part 5 returns.

**Check the DB:**
```sql
SELECT "Id", "GrandTotal" FROM sales ORDER BY "CreatedAt" DESC LIMIT 1;
```
Expect GrandTotal = 1500 + 12% GST = 1680.00.

---

## Part 5 — Return requiring manager approval (P0-5 return limit), as Cashier + Manager PIN

The refundable amount on a full return of this sale's line is above the
default cashier return limit of ₹1000 (`ShopConfiguration.CashierReturnApprovalLimit`),
so this should force a manager-approval step — the exact path
`return_approval_required` covers.

1. Go to **Returns > Process Return**.
2. Look up the sale from Part 4 (by invoice number or customer/date).
3. Select the `WALK-KURTI-M` line, full quantity, to return.
4. Submit. You should be told manager approval is required (refund exceeds
   ₹1000).
5. Enter manager email/PIN (`manager@c4walkthrough.test` / `1234`) when
   prompted, and resubmit.
6. Choose **Cash** as the refund mode and complete it fully (don't leave it
   pending; Part 6 covers the pending/settle case on a separate, smaller
   return — skip Part 6 if you'd rather stop here, it's lower priority).

**Check the DB:**
```sql
SELECT "Id", "OriginalSaleId", "Status", "ReturnApprovalTokenId", "TotalRefundableAmount" FROM "SaleReturns" ORDER BY "CreatedAt" DESC LIMIT 1;
SELECT "RefundMode", "RefundAmount" FROM "RefundTransactions" WHERE "SaleReturnId" = (SELECT "Id" FROM "SaleReturns" ORDER BY "CreatedAt" DESC LIMIT 1);
SELECT "MovementType", "QuantityChange" FROM inventory_ledger WHERE "MovementType" = 'SaleReturn' ORDER BY "CreatedAt" DESC LIMIT 1;
```
Expect: the `SaleReturns` row has a non-null `ReturnApprovalTokenId`, a
`RefundTransactions` row with `RefundMode` = `Cash` for the right amount, and
a `SaleReturn` inventory ledger row putting stock for `WALK-KURTI-M` back.

---

## Part 6 — Refund settlement screen (optional, if you have time)

This exercises the "reserved, pay out later" path (`RefundReservations` /
`ReturnDetailPage`'s inline settle action / `POST /returns/{id}/settle`),
which today has zero coverage.

1. Process another small return (any item, under ₹1000 so no manager
   approval needed) via **Returns > Process Return**.
2. If the UI lets a return item sit as a reservation without an immediate
   refund choice, let it. If it forces you to pick a refund mode immediately
   with no way to defer, this path may not be reachable from the UI today —
   that's itself worth knowing; tell me what you saw instead of forcing it.
3. If you do land on a reserved/pending item, open **Returns > Return
   History**, find it, open its detail page, and use the settle action to
   pay it out (Cash).

**Check the DB:**
```sql
SELECT "SaleReturnItemId", "State", "ReservedAmount" FROM "RefundReservations" ORDER BY "ReservedAt" DESC LIMIT 1;
SELECT "RefundMode", "RefundAmount", "RefundReservationId" FROM "RefundTransactions" ORDER BY "RefundedAt" DESC LIMIT 1;
```
Expect a `RefundReservations` row with `State` = `Pending` before you settle,
and a `RefundTransactions` row referencing it (via `RefundReservationId`)
only after you do.

---

## Part 7 — Close the shift, as Cashier

Back on **My Shift**:

1. Close the shift (blind close — enter counted cash).
2. If there's a variance beyond the ₹100 limit
   (`ShopConfiguration.CashierCashVarianceLimit`), you'll be asked for a
   reason and then a manager PIN approval — try entering a counted amount
   that's off by more than ₹100 from what you'd expect, to exercise that
   path too.

**Check the DB:**
```sql
SELECT "ExpectedCash", "CountedCash", "Variance", "VarianceReason", "VarianceApprovalTokenId"
FROM shift_closes WHERE "ShiftId" = (SELECT "Id" FROM shifts ORDER BY "OpenedAt" DESC LIMIT 1);
```
Expect `ExpectedCash` reflects only the non-voided cash movement(s) from
this shift: the Part 2 sale should NOT count towards it (voided), the Part 4
sale should count, and the Part 5 cash refund should reduce it.

---

## Part 8 — Final report check

**Reports > Sales Report**, filtered to today:
- The voided sale (Part 2) must be excluded from totals.
- The Part 4 sale and its Part 5 return/refund should net out correctly.

Take a screenshot or copy the numbers shown here — that's the final piece of
evidence for the handover pack.

---

## When you're done

Send me:
1. Which parts worked as described vs. didn't (and how, if not).
2. Anything from Part 6 — in particular whether the UI even has a path to a
   deferred/pending refund, since that's an open question.
3. Screenshots of anything that looked wrong, or the final Sales Report
   numbers from Part 8.

I'll fold all of this into the evidence index and defect register as part of
the handover pack. I'd also like your call on whether to leave the
`c4-walkthrough` tenant data in `boutiquepos_c1` as part of the evidence
trail, or to clean it up — let me know which, since by then it'll have real
shift/sale/return rows with foreign keys pointing at it, not just the two
rows the seed script added.


---

## Execution record - 2026-11-25

Status: Browser walkthrough completed for the exercised sales, returns,
refund, shift-close, and Sales Report sequence. This does NOT constitute
formal C4 acceptance or closure.

### Actual results

| Part | Result | Evidence / qualification |
|---|---|---|
| 0 - Catalog | Existing data inspected | Actual SKU is `WALK-KURTHI-M`, not the checklist SKU `WALK-KURTI-M`. Do not create a duplicate or rename it as part of this walkthrough. |
| 1 - Cashier shift | Completed | Cashier shift opened with Rs. 500 float. |
| 2 - Price override sale | Completed | Rs. 1,200 taxable price plus Rs. 144 GST; total Rs. 1,344. Invoice `INV/26-27/0007`. |
| 3 - Void sale | Completed and DB verified | Invoice voided; Rs. 1,344 cash return recorded in the void audit; stock ledger contains the SaleVoid reversal. Voided sale excluded from the Sales Report. |
| 4 - Second sale | Completed | Invoice `INV/26-27/0008`; Rs. 1,500 plus Rs. 180 GST; total Rs. 1,680. This sale was associated with a separate Owner shift, not the earlier Cashier shift. |
| 5 - Return | Completed | Full return of invoice `INV/26-27/0008`, refundable amount Rs. 1,680; return inventory movement verified. |
| 6 - Immediate refund | Completed and DB verified | Cash refund of Rs. 1,680 recorded and confirmed. This was an immediate refund, not the separate deferred-reservation settlement scenario below. |
| 7 - Cashier shift close | Completed with qualification | Cashier shift closed with expected cash Rs. 500 and simulated counted cash Rs. 500; zero variance. This was not a physical cash count. The separate Owner shift remains open. |
| 8 - Sales Report | Completed and DB reconciled | Report totals matched the tenant-scoped invoice and return records described below. |

### Sales Report evidence

For the displayed report period:

- Invoices: 3
- Gross sales: Rs. 3,778.95
- Tax: Rs. 379.95
- Returns: Rs. 2,098.95 across 2 returns
- Net sales: Rs. 1,680.00
- Payment mode split: Cash Rs. 3,778.95 across 3 transactions

The voided invoice `INV/26-27/0007` (Rs. 1,344) was excluded.

The report included a Pending return of Rs. 418.95 in its returns deduction.
This requires maintainer review to confirm whether a pending return should
reduce net sales before refund completion.

The Cash payment split appears to represent gross cash sale transactions;
it should not be interpreted as net cash retained after refunds without
clarifying the report definition.

### Not validated by this walkthrough

- The separate deferred refund reservation and settlement UI path was not
  exercised. Today's confirmed immediate cash refund is not evidence for it.
- The pre-existing Unknown refund remains unresolved and must be handled
  through an authorized, auditable manager workflow. Do not resolve it by
  directly changing database records.
- Purchasing, goods receipt/bills, customer credit/collections, damaged-stock
  workflows, cash paid-in/paid-out, Owner shift close/reopen, and the remaining
  full permission, invalid-input, refresh/restart, and failure-recovery
  scenarios were not all validated here.
- The suspected shift ownership authorization gap remains a maintainer
  review item; no cross-user close attempt was performed.
- The exchange accounting issue remains open.

### Evidence handling

The `c4-walkthrough` tenant data in `boutiquepos_c1` is retained as the
walkthrough evidence trail. Do not clean it up as part of this documentation
step.

This execution record documents the observed browser and database results.
It does not replace the outstanding C4 validation matrix, defect register,
handover evidence, maintainer decisions, or formal C4 acceptance.