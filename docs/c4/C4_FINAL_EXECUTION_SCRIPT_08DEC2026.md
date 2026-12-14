# C4 Final Execution Script — runbook Steps 0 and 2–7

Prepared 08 Dec 2026 against *StandalonePOS_C4_Final_Test_and_Closure_Runbook_08Dec2026*
for Aliya to run on the development machine (backend + PostgreSQL + browser).
It is a test script, not evidence: nothing below has been executed unless a
line says so. Results go into `C4_EVIDENCE_INDEX.md` using the runbook
Section 6 row format during Step 9 — this file is not a second reporting
framework.

**How to record results.** For every numbered check write one line in your
run log: `ID | PASS / FAIL / NOT_RUN | what you saw | evidence (screenshot /
query output / log path)`. If a step cannot be run, write NOT_RUN and why —
never PASS. A FAIL follows runbook Section 5 (capture → classify → root-cause
→ minimal fix → prove → log); add the item to `C4_GAP_ANALYSIS_REGISTER.md`
if it is not already there.

**Already known before you start** (all in `C4_GAP_ANALYSIS_REGISTER.md`):
G-01 opening dues have no UI, G-02/G-03 credit sale and credit limits have no
UI, G-04 purchase return has no UI, G-05 five financial controllers accept
any signed-in role, G-08 disputed bills cannot be found again, G-11 supplier
payment has no duplicate-request protection, G-14 shop config has no UI.
Checks that hit these are marked **[G-xx]** and should be recorded as they
behave — the purpose is to confirm or refute the source reading, not to
work around it.

---

## Setup

### S.1 Tools and connection

From `backend`, set up psql the same way as the existing walkthrough:

```powershell
$psql = (Get-ChildItem "C:\Program Files\PostgreSQL" -Recurse -Filter psql.exe | Select-Object -First 1).FullName
# Writes the SQL to a BOM-free temp file and runs it with -f. Passing it with
# -c breaks in Windows PowerShell 5.1, which strips the embedded double quotes
# around identifiers like "Name" when calling a native exe.
function Q($sql) {
  $f = [IO.Path]::GetTempFileName()
  [IO.File]::WriteAllText($f, $sql)
  & $psql -h localhost -p 5432 -U postgres -d boutiquepos_c1 -f $f
  Remove-Item $f
}
```
Inside a PowerShell double-quoted string, `""` is a literal `"`, so
`Q "SELECT ""Name"" FROM ""Products"";"` sends `SELECT "Name" FROM "Products";`.
Queries shown in plain SQL (tables in Part C) can be pasted into psql or
pgAdmin directly.

API helper (works in Windows PowerShell 5.1 and PowerShell 7). Every call
prints `<HTTP status> <body>` so you can paste it straight into the log:

```powershell
$api = "http://localhost:5210/api"
function Login($email, $slug) {
  $b = @{ email = $email; password = 'Walkthrough!2026'; tenantSlug = $slug } | ConvertTo-Json
  (Invoke-RestMethod -Method Post -Uri "$api/auth/login" -ContentType 'application/json' -Body $b).token
}
function Call($method, $path, $token, $slug, $body = $null, $extra = @{}) {
  $h = @{ Authorization = "Bearer $token"; 'X-Tenant-Slug' = $slug }
  foreach ($k in $extra.Keys) { $h[$k] = $extra[$k] }
  $p = @{ Method = $method; Uri = "$api$path"; Headers = $h; ContentType = 'application/json'; UseBasicParsing = $true }
  if ($null -ne $body) { $p.Body = ($body | ConvertTo-Json -Depth 10) }
  try { $r = Invoke-WebRequest @p; "$([int]$r.StatusCode) $($r.Content)" }
  catch {
    $code = if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { 'NO-RESPONSE' }
    "$code $($_.ErrorDetails.Message)"
  }
}
```

### S.2 Test tenants (runbook Step 0.3)

Run `docs/c4/c4_final_acceptance_seed.sql` once. It adds two new tenants and
touches nothing else (the retained `c4-walkthrough` tenant stays unchanged):

| Store ID | Users (password `Walkthrough!2026`) | PIN |
|---|---|---|
| `c4-final` | owner@c4final.test, manager@c4final.test, cashier@c4final.test | owner + manager: 1234 |
| `c4-final-b` | owner@c4finalb.test, manager@c4finalb.test, cashier@c4finalb.test | owner + manager: 1234 |

```powershell
& $psql -h localhost -p 5432 -U postgres -d boutiquepos_c1 -f ..\docs\c4\c4_final_acceptance_seed.sql
Q "SELECT ""Slug"", ""Id"" FROM ""Tenants"" WHERE ""Slug"" LIKE 'c4-final%';"
$T = 'c4-final'; $TB = 'c4-final-b'
```

---

## Part 0 — Step 0: lock inputs and baseline

| ID | Do | Expect / record |
|---|---|---|
| 0.1 | `git rev-parse HEAD`; `git status --porcelain > $env:TEMP\c4_status.txt`; `git diff --stat` | Record HEAD (`a5d7767…` unless you have committed since) and the list of modified files. The working tree includes the uncommitted Step 2 changes (see Part A header) — the baseline is HEAD **plus** these changes until Step 8 freezes a commit. |
| 0.2 | `dotnet --version`; `node --version`; `npm --version`; `& $psql --version` | Record versions. |
| 0.3 | `Q "SELECT ""MigrationId"" FROM ""__EFMigrationsHistory"" ORDER BY ""MigrationId"" DESC LIMIT 3;"` and `Q "SELECT current_database(), inet_server_port(), version();"` | Record migration head and DB identity. |
| 0.4 | In `backend`: `dotnet build` | 0 errors. **This is the first compile of the two DTO changes (G-07)** — a failure here is a fix-first item. |
| 0.5 | In `backend`: `$env:ConnectionStrings__DefaultConnection = "<your boutiquepos_c1 connection string>"; dotnet test --logger "trx;LogFileName=c4_final_baseline.trx"` | Record passed / failed / **skipped**. Skipped > 0 usually means the connection string was not set (`PostgreSqlC1Fact` self-skips). Compare with the reported 453/453; the count may differ because tests were added since. |
| 0.6 | In `frontend/boutiquepos-web`: `npx tsc -b`; `npm run build`; `npm test` | tsc 0 errors; build succeeds; record vitest totals (the previous report was 111/111; this run adds 5 new exchange-idempotency tests). |

| 0.7 | SEC-3 (Step 1.4). Find the historical value yourself: `git log -p -S "Password=" -- backend/BoutiquePOS.Tests | Select-String "Password=" | Select-Object -First 3`. Then try it: `& $psql "host=localhost port=5432 user=postgres dbname=boutiquepos_c1 password=<old value>" -c "select 1"` (also against any other PostgreSQL the value was used on). | **Do not copy the value into any log or document.** Record only "old credential rejected" or "old credential accepted". If accepted → rotate (see `C4_STEP1_DECISIONS_09DEC2026.md` §1.4) and repeat. |
| 0.8 | Step 1.2 named tests. From the 0.5 `.trx`, confirm each of these by name as Passed: `Void_WhenNoActiveGstConfigurationExists_StillReversesCorrectly`, `Void_AfterActiveGstConfigurationReplaced_UsesSaleSnapshot_NotNewConfig`, `Close_ByDifferentCashier_IsForbiddenAndLeavesShiftUnchanged`, `Close_ByManager_ForAnotherCashiersShift_Succeeds`, `Close_AuditInsertFails_RollsBackTheWholeCloseAtomically`, `Close_Success_PersistsAuditRowWithCorrectActorAndEntityDetails`, `Concurrent_TwoExchanges_OneUnitReplacementStock_LoserRollsBackReturnLegEntirely`, `StaleAttempt_SweptToUnknown_ThenManagerResolvesToFailed_NoRefund_AuditRecorded_TerminalState`, `ResolveUnknown_ToSettled_PersistsAuditLogRowInPostgres`, and the two `PhaseE_GoldenDay_Tests` (`SupplySide_StockBillAndPayment_MatchFixture`, `GoldenDay_ConnectedWorkflows_ReconcileToExpectedBalances`). Quick filter: `Select-String -Path .\TestResults\c4_final_baseline.trx -Pattern 'testName="[^"]*(GstConfiguration|Close_By|AuditInsert|Concurrent_TwoExchanges|SweptToUnknown|ResolveUnknown_ToSettled|GoldenDay)[^"]*"[^>]*outcome="[A-Za-z]+"' -AllMatches | % { $_.Matches.Value }` | Each listed as `outcome="Passed"`. Feeds `C4_STEP1_DECISIONS_09DEC2026.md` §1.1–1.2. |

PASS for Step 0: 0.1–0.6 recorded; any tool you could not run is NOT_RUN.
0.7–0.8 are the Step 1 evidence.

---

## Part A — Step 2: the three financial operator paths

Code under test (uncommitted, 08 Dec): Customer → **Collect Payment** /
**Reverse**; Supplier → **Record Payment**; Goods Receipt → **Post Supplier
Bill** (route `/goods-receipts/:id/post-supplier-bill`). All three buttons are
shown to Owner/Manager only.

**Fixture for Part A** (log in as Owner, `c4-final`):
1. Catalog: category `Final Apparel`; product `Final Tee` (HSN `6109`, GST 18,
   *Tax inclusive* unticked); variant SKU `FINAL-TEE`, cost 60, selling 100.
2. Suppliers: add `Final Supplier`.
3. Purchase Orders → New: `Final Supplier`, `FINAL-TEE` × 10 @ 66 → Submit for
   Approval → Approve.
4. Receive Goods: 5 units @ 66 (partial receipt).

```powershell
Q "SELECT ""Id"", ""ReceiptNumber"" FROM goods_receipts WHERE ""TenantId""='4306a33c-2a86-44ae-87cf-30b4ca911063' ORDER BY ""CreatedAt"" DESC LIMIT 1;"
Q "SELECT ""MovementType"", ""QuantityChange"", ""QuantityAfter"" FROM inventory_ledger WHERE ""ProductVariantId""=(SELECT ""Id"" FROM ""ProductVariants"" WHERE ""Sku""='FINAL-TEE') ORDER BY ""CreatedAt"";"
```
Expect one receipt; stock movement +5 posted once.

### A.1 Supplier bill — clean match (VAL-TRADE-05)

| ID | Do | Expect |
|---|---|---|
| A.1.1 | Open the goods receipt → **Post Supplier Bill**. | Page shows `Final Supplier · Against <PO>`; one line, Received 5, Billed Qty 5, GRN Cost ₹66, Billed Cost 66, Tax 0, Line Total ₹330. |
| A.1.2 | Bill number `FS-001`, today's date → **Post Bill**. | Result `Posted`, grand total ₹330, line `Matched`. |
| A.1.3 | DB | see query below: one `supplier_bills` row `State` = Posted, `GrandTotal` 330; one `supplier_ledgers` row `MovementType` BillPosted, `AmountDelta` 330. Stock unchanged by the bill (no second +5). |
| A.1.4 | Post the same bill again: back → Post Supplier Bill → `FS-001` → Post Bill. | Error "A bill with number 'FS-001' already exists for this supplier."; DB still one bill, one ledger row. |
| A.1.5 | Reports → Supplier Payables. | Final Supplier payable ₹330; unbilled receipt value ₹0. |

```powershell
Q "SELECT b.""BillNumber"", b.""State"", b.""GrandTotal"", l.""MatchState"", l.""MatchedGoodsReceiptLineItemId"" IS NOT NULL AS matched FROM supplier_bills b JOIN supplier_bill_line_items l ON l.""SupplierBillId""=b.""Id"" WHERE b.""TenantId""='4306a33c-2a86-44ae-87cf-30b4ca911063';"
Q "SELECT ""MovementType"", ""AmountDelta"", ""BalanceAfter"", ""OccurredAt"" FROM supplier_ledgers WHERE ""TenantId""='4306a33c-2a86-44ae-87cf-30b4ca911063' ORDER BY ""OccurredAt"";"
```
(`BalanceAfter` reads 0 on BillPosted rows — known, G-06; judge balances by `SUM(""AmountDelta"")`.)

### A.2 Supplier bill — discrepancy and approval (VAL-TRADE-05, VAL-SEC-02)

Receive 3 more units @ 66 on the same PO (second GRN).

| ID | Do | Expect |
|---|---|---|
| A.2.1 | Post Supplier Bill from the second receipt; set Billed Cost **70**; bill `FS-002`. | Row highlights before posting. Result `Disputed`; line `DiscrepancyPendingApproval`, variance cost −4.00 (66 − 70). DB: bill `State` Disputed; **no** new supplier ledger row. |
| A.2.2 | Reports → Supplier Payables (do not resolve yet). | Record exactly what the report shows for this supplier (payable and unbilled) — this is the G-10 check. |
| A.2.3 | Click **Resolve** → manager@c4final.test, PIN **0000**. | "Invalid PIN."; line still pending. |
| A.2.4 | Resolve → cashier@c4final.test, PIN 1234. | Refused ("cannot approve" or "has not set a PIN"); no token issued. |
| A.2.5 | Resolve → manager@c4final.test / 1234. | Line `DiscrepancyApproved`; bill `Posted`; one new BillPosted ledger row of ₹210 (3 × 70). Supplier balance ₹540. |
| A.2.6 | DB: `Q "SELECT ""Purpose"", ""ConsumedAt"" IS NOT NULL AS consumed, ""ReferenceEntityType"" FROM approval_tokens WHERE ""TenantId""='4306a33c-2a86-44ae-87cf-30b4ca911063' ORDER BY ""IssuedAt"" DESC LIMIT 3;"` | Latest token Purpose BillDiscrepancy, consumed, ReferenceEntityType SupplierBillLineItem. |
| A.2.7 **[G-08]** | Post a third bill with a discrepancy, close the tab at the Disputed result, then look for a way back to it in the app. | Expected per source: none. Record what you find. |

### A.3 Supplier payment (Step 2.2)

| ID | Do | Expect |
|---|---|---|
| A.3.1 | As Owner, **without an open shift**: Supplier → Record Payment → ₹100, Cash. | Refused with the no-open-shift message (cash supplier payments are attributed to the poster's shift). Record the exact text. |
| A.3.2 | Same, mode **UPI**, ₹100, reference `UPI-TEST-1`. | Banner "Payment of ₹100.00 recorded. Supplier balance after: ₹440.00". |
| A.3.3 | As Owner: My Shift → open with float 500. Record Payment ₹50 Cash. | Recorded; balance after ₹390. |
| A.3.4 | DB | `supplier_payments`: two rows (UPI with `ShiftId` null, Cash with the owner's shift id). `supplier_ledgers`: two PaymentPosted rows −100 and −50. |
| A.3.5 | My Shift (owner) | Expected cash = 500 − 50 = ₹450. |
| A.3.6 | Amount 0, and amount −5. | Submit disabled / validation message; no rows written. |

```powershell
Q "SELECT ""Amount"", ""PaymentMode"", ""ShiftId"", ""Reference"" FROM supplier_payments WHERE ""TenantId""='4306a33c-2a86-44ae-87cf-30b4ca911063' ORDER BY ""CreatedAt"";"
Q "SELECT SUM(""AmountDelta"") AS supplier_balance FROM supplier_ledgers WHERE ""TenantId""='4306a33c-2a86-44ae-87cf-30b4ca911063';"
```

### A.4 Customer collection and reversal (Step 2.3, VAL-TRADE-06)

**[G-01/G-02]** There is no UI to create a receivable, so seed one opening due
for the test customer exactly the way `PhaseE_GoldenDay_Tests` does. First
create the customer in the UI (Customers → add `Final Customer`, mobile
`9000000001`), then:

```powershell
Q "INSERT INTO customer_ledgers (""Id"",""TenantId"",""CustomerId"",""AmountDelta"",""BalanceAfter"",""State"",""ReferenceType"",""PostedAt"",""CreatedByUserId"",""Notes"",""CreatedAt"") SELECT gen_random_uuid(), ""TenantId"", ""Id"", 50, 50, 0, 'OpeningBalance', now() - interval '1 day', '0662d2e5-110f-4372-8008-364737d4d068', 'C4 final run opening due (seeded, G-01)', now() FROM customers WHERE ""MobileNumber""='9000000001' AND ""TenantId""='4306a33c-2a86-44ae-87cf-30b4ca911063';"
```
(`State` 0 = Posted. Check with `Q "SELECT ""State"", ""ReferenceType"", ""AmountDelta"" FROM customer_ledgers WHERE ""Notes"" LIKE 'C4 final run%';"` before continuing.)

| ID | Do | Expect |
|---|---|---|
| A.4.1 | As Owner (shift open from A.3.3): Customer → Collect Payment ₹30 Cash. | Current exposure ₹20.00; history row ₹30 Cash. |
| A.4.2 | DB | `customer_collections`: Amount 30, AppliedAmount 30, UnappliedAmount 0, ShiftId = owner's shift, IdempotencyKey set. One `customer_collection_allocations` row (AppliedAmount 30) pointing at the opening-due ledger row. One `customer_ledgers` row −30. |
| A.4.3 | Collect ₹40 Cash (more than the ₹20 owed). | Applied 20, unapplied 20 (residual becomes an unapplied credit row per the controller comment); exposure ₹−20 or as the API reports — record exactly. |
| A.4.4 | Reverse the ₹40 collection with manager/0000, then with manager/1234. | Wrong PIN refused; correct PIN → row greyed "Reversed <date>", exposure back to ₹20. DB: `ReversedAt` set, allocations `ReversedAt` set, compensating ledger row `ReferenceType` CollectionReversal +40; audit_logs row CollectionReversed. |
| A.4.5 | Try to reverse the same collection again via API (UI hides the button): `Call POST "/collections/<id>/issue-reversal-token" $owner $T @{ managerEmail='manager@c4final.test'; pin='1234' }` | 400 "Collection has already been reversed." |
| A.4.6 | My Shift (owner) | Expected cash = 500 − 50 + 30 = ₹480 (reversed ₹40 excluded). |

```powershell
Q "SELECT ""Amount"", ""AppliedAmount"", ""UnappliedAmount"", ""ShiftId"" IS NOT NULL AS has_shift, ""IdempotencyKey"" IS NOT NULL AS has_key, ""ReversedAt"" FROM customer_collections WHERE ""TenantId""='4306a33c-2a86-44ae-87cf-30b4ca911063' ORDER BY ""CollectedAt"";"
Q "SELECT ""ReferenceType"", ""AmountDelta"", ""State"" FROM customer_ledgers WHERE ""TenantId""='4306a33c-2a86-44ae-87cf-30b4ca911063' ORDER BY ""CreatedAt"";"
Q "SELECT SUM(""AmountDelta"") FROM customer_ledgers WHERE ""TenantId""='4306a33c-2a86-44ae-87cf-30b4ca911063' AND ""State""=0;"
```

### A.5 Duplicate and failed requests (Step 2.4)

```powershell
$owner = Login 'owner@c4final.test' $T
Q "SELECT ""Id"" FROM customers WHERE ""MobileNumber""='9000000001';"
Q "SELECT ""Id"" FROM ""Suppliers"" WHERE ""Name""='Final Supplier';"
Q "SELECT ""Id"" FROM ""ProductVariants"" WHERE ""Sku""='FINAL-TEE';"
$custId = '<customer id from above>'; $sup = '<supplier id>'; $var = '<variant id>'
```

| ID | Do | Expect |
|---|---|---|
| A.5.1 | Collection replay: `$k=[guid]::NewGuid(); $b=@{customerId=$custId; amount=5; paymentMode='Cash'; idempotencyKey=$k}`; run `Call POST "/collections" $owner $T $b` **twice**. | Both 2xx; second returns the same `collectionId`; DB gains exactly one ₹5 collection. |
| A.5.2 **[G-11]** | Supplier payment replay: `$b=@{supplierId=$sup; paymentDate=(Get-Date -Format yyyy-MM-dd); amount=7; paymentMode='UPI'; reference='DUP-TEST'}`; run `Call POST "/supplier-payments" $owner $T $b` twice. | Source reading predicts **two** ₹7 payments (no duplicate protection). Record the DB count. If 2 → FAIL, confirms G-11. |
| A.5.3 | Failed request leaves nothing: `Call POST "/supplier-payments" $owner $T @{supplierId=[guid]::NewGuid(); paymentDate='2026-12-08'; amount=10; paymentMode='UPI'}` | 400 "Supplier not found."; no row. |
| A.5.4 | Stop the API mid-way: start a Record Payment in the UI, stop the backend before clicking, click. Restart the backend. | UI shows an error, no row; after restart the supplier page loads and balance is unchanged. |

PASS for Step 2: A.1–A.4 pass; A.5.2 recorded either way (FAIL is expected
until G-11 is fixed); cashier access is checked in Part F.

---

## Part B — Step 3: one complete shop-day journey

Use `c4-final`. Fresh business day if possible. Keep one running log with
before/after values. Where a sub-step repeats something already proven in
Part A, cite the Part A ID instead of repeating it (runbook Section 2).

| ID | Role | Do | Expect / record |
|---|---|---|---|
| B.1 | Owner | GST settings / HSN as needed; Inventory → Stock Entry: opening stock for a second variant (any qty/cost). **[G-14]** no shop-config screen — confirm defaults with `Call GET "/shop-config" $owner $T`. | Stock entry posts once (inventory_ledger StockEntry). Cutoff 04:00, return limit 1000, variance limit 100. |
| B.2 | Owner | PO → approve → partial GRN → supplier bill → part payment → Reports → Supplier Payables. | Cite A.1–A.3, or repeat on the second variant. Outstanding balance shown equals `SUM(AmountDelta)`. |
| B.3 | Cashier | My Shift → open with float ₹500. | `shifts` row Status 0 (Open), OpeningFloat 500, StoreId set. |
| B.4 | Cashier | POS: type the SKU and press Enter (keyboard-scanner simulation). Sell 1 unit Cash; sell 1 unit recorded UPI. | Two sales; `payment_splits` Cash and UPI; stock −2. |
| B.5 | Cashier | Open the invoice / print preview for one sale. | Invoice renders with GST lines; no browser error. |
| B.6 | Cashier | Returns → Process Return: return 1 unit from the cash sale; settle the refund in cash. | `SaleReturns` + `RefundTransactions` (Cash, Confirmed); stock +1; refund ≤ ₹1,000 so no approval needed. |
| B.7 **[G-02]** | Manager | Record a credit sale. | Expected: not possible in the POS. Record NOT_RUN / FAIL with screenshot. Collection side is covered by A.4. |
| B.8 | Manager | Inventory → Damaged Stock: move 1 unit to damaged / dispose with manager PIN. | `stock_adjustments` row; `inventory_stocks.DamagedQuantity` changes; approval token consumed. Cashier attempting the same is refused. |
| B.9 | Cashier | My Shift → Cash movement: Paid-in ₹20 (Misc deposit); Paid-out ₹10 (Petty expense). | Two `cash_movements` rows with the cashier's ShiftId; expected cash updates. **[G-13]** note the "Supplier payment" reason here does not touch the supplier payable — confirm by checking `supplier_ledgers` is unchanged if you try it. |
| B.10 | Cashier | Close shift counting **₹100 more** than expected. | Variance > ₹100 → manager approval required; close succeeds only with manager PIN; `shift_closes` row with Variance and VarianceApprovalTokenId. |
| B.11 | Manager | Reopen this shift (manager PIN, reason). Close again with exact count. | `shifts.ReopenedAt` set; second `shift_closes` row with `SupersedesCloseId` pointing at the first, `Version` 2. Cashier cannot reopen. |
| B.12 | Owner | Open the six NEW-8 screens: Margin, Tax/HSN, Customer Balances, Supplier Payables, Daily Reconciliation, Damaged Stock. | Each loads; figures agree with the DB queries in this part; record one number per screen and the query that matches it. |
| B.13 | Cashier / Manager | Open the six screens by typing the URL. | Record which load and which show a denial. Compare with the `C4_Step2_HttpWorkflow_Tests` "Reports_RequireOwner…" result (reports are Owner-only at the API). |
| B.14 | Owner | Zero-data view: log in to `c4-final-b` as owner and open the six screens. | Empty-state, no error, no `c4-final` data. |
| B.15 | Cashier | Recovery: add items in POS, refresh the browser before paying; then pay, kill the network (DevTools → Offline) at the moment of submit, go back online and retry. | After refresh, no posted sale exists for the draft. After the retry, exactly one sale (`posted_operations` has one row for the key); the POS shows the recovery message rather than a duplicate. |

PASS for Step 3: every row PASS or carries a gap ID; cashier blocked from
B.8 approval, B.11 reopen and owner-only reports.

---

## Part C — Step 4: Golden Shop-Day fixture, unchanged

Two parts: the automated fixture (the existing test) and one manual run in a
clean tenant so the same figures are visible in the UI and reports.

**C.1 Automated.** From Part 0.5 output, record the two
`PhaseE_GoldenDay_Tests` results by name. They run inside the full suite
when the connection string is set (`PostgreSqlC1Fact`). This is the primary
evidence for VAL-REPORT-01 provided 0.5 ran on the current tree.

**C.2 Manual run.** Use a tenant with no other activity: either run the seed
again with new slug/GUIDs, or use `c4-final-b` (only used for empty-state
reads so far). Do **all** money steps as the Manager in **one** shift, so the
drawer arithmetic is a single shift (cash supplier payments and collections
go to the poster's own shift).

| ID | Do (as Manager, `c4-final-b`) |
|---|---|
| C.2.1 | Product HSN 6109, GST 18, not tax-inclusive; variant cost 60, selling 100. Supplier; customer (mobile 9000000002). |
| C.2.2 | Stock Entry: 10 units @ ₹60. |
| C.2.3 | PO 5 @ 66 → approve → receive 5 @ 66. |
| C.2.4 | Post Supplier Bill ₹330 (tax 0) — expect Posted. |
| C.2.5 | Seed the ₹50 opening due (A.4 SQL, with tenant `9ee6150c-…` and mobile 9000000002, created-by `689ac634-…`). |
| C.2.6 | Open shift, float ₹500. |
| C.2.7 | Supplier → Record Payment ₹100 **Cash**. |
| C.2.8 | POS: 3 units → total ₹354 (₹300 + ₹54 GST); tender ₹154 Cash + ₹200 UPI. |
| C.2.9 | Return 1 unit (resellable) → refund ₹118 Cash. |
| C.2.10 | Customer → Collect Payment ₹30 Cash. |

Compare every published value:

| Measure | Required | Where to read it | Query |
|---|---|---|---|
| Closing stock | 13 units | Inventory → Current Stock | `SELECT "QuantityOnHand","AverageCost","TotalCostValue" FROM inventory_stocks WHERE "TenantId"='9ee6150c-4aa9-49f7-a23a-048b5a82e02e';` |
| Weighted-average cost | ₹62.00 | same | same |
| Stock valuation | ₹806.00 | Inventory → Valuation | same (`TotalCostValue`) |
| Net revenue excl. GST | ₹200.00 | Reports → Sales / Daily Reconciliation | sales `TaxableTotal` 300 minus returned taxable 100 |
| GST after return | ₹36.00 | Tax/HSN report | 54 − 18 |
| Net trade incl. GST | ₹236.00 | Sales report | 354 − 118 |
| Expected cash close | ₹466.00 | My Shift → Expected cash | 500 + 154 − 118 + 30 − 100 |
| Customer due | ₹20.00 | Customer Balances | `SELECT SUM("AmountDelta") FROM customer_ledgers WHERE "TenantId"='9ee6150c-4aa9-49f7-a23a-048b5a82e02e' AND "State"=0;` |
| Supplier due | ₹230.00 | Supplier Payables | `SELECT SUM("AmountDelta") FROM supplier_ledgers WHERE "TenantId"='9ee6150c-4aa9-49f7-a23a-048b5a82e02e';` |
| Margin estimate | ₹76.00 | Margin report | 200 − 2 × 62 |

Also check no duplicate stock posting:
`SELECT "MovementType", COUNT(*), SUM("QuantityChange") FROM inventory_ledger WHERE "TenantId"='9ee6150c-4aa9-49f7-a23a-048b5a82e02e' GROUP BY 1;`
(expect StockEntry +10, GoodsReceipt +5, Sale −3, Return +1 — names as stored).

PASS for Step 4: all ten values match in the UI **and** the DB. Any
mismatch → trace to the first wrong posting (runbook Step 4 "If FAIL"); do
not adjust a report figure. Afterwards `c4-final-b` holds data, so for Part F
cross-tenant probes that is fine (it is meant to be a different tenant), but
Part B.14's empty-state check must be done before C.2.

---

## Part D — Step 5: returns, refunds, exchanges, retry safety

Existing automated evidence to cite first (from 0.5): `C4_P0_ReturnRefund_Tests`
(19), `C4_P0C_RefundRecoveryTests` (23), `ProcessExchange_SettlementTests`
(22), `SettleRefund_CostLayerTests` (12), `StoreCreditService_Tests` (7).
Record their pass counts; run the manual checks below for what those do not
cover from the UI.

| ID | Scenario | Do (`c4-final`) | Expect |
|---|---|---|---|
| D.1 | VAL-TRADE-03 | Sale of 3 units with a 10% line discount; return 1, then return 1 more. | Each refund = the posted per-unit allocation (discount and tax as originally posted); remaining returnable = 1. |
| D.2 | VAL-TRADE-03 | API duplicate-line request: same `saleItemId` twice in one return body. | Rejected or merged without exceeding the remaining quantity — record which. |
| D.3 | VAL-TRADE-03 | Concurrent last unit: two browser windows, both return the last unit, click together. | Exactly one succeeds. |
| D.4 | VAL-TRADE-03 | Return with "damaged" disposition. | Stock goes to damaged, not sellable. |
| D.5 | VAL-TRADE-03 | UPI refund left unconfirmed / Unknown, then manager resolution. | Not counted as cash; resolution needs manager; cite 24 Nov P0-C evidence if identical code (Step 1 decision). |
| D.6 | VAL-TRADE-04 | Exchange G > R (replacement dearer): customer pays the difference. | One SaleReturn + one replacement sale linked through `ExchangeTransactions`; difference collected; stock: returned +, replacement −. |
| D.7 | VAL-TRADE-04 | Exchange G = R. | No tender, no refund; difference 0. |
| D.8 | VAL-TRADE-04 | Exchange R > G. | Customer owed R − G (refund or store credit, per ADR-007 / owner decision); refund history shows exchange credit separately from cash refund and store credit. |
| D.9 | VAL-TRADE-04 | Fractional quantity variant (e.g. 1.5 m fabric) exchange. | Quantities not duplicated or split by money allocation. |
| D.10 | VAL-TRADE-04 retry (UI) **[G-12 fix]** | On the exchange page, DevTools → Network → Offline → submit → error. Online → submit again. Check the Network tab request headers of both attempts. | Both attempts carry the **same** `Idempotency-Key`; DB has one exchange. |
| D.11 | VAL-TRADE-04 retry (API) | Send the same exchange body twice with the same `Idempotency-Key` header via `Call POST "/returns/exchange" $cashier $T $body @{ 'Idempotency-Key' = $k }`. | Second response has header `Idempotent-Replayed: true` (use `Invoke-WebRequest` and look at `.Headers`); DB unchanged by the second call. Same key + different body → 409 operation_key_conflict. |
| D.12 | VAL-TRADE-04 rollback | Exchange where the replacement variant has 0 stock. | Fails; no SaleReturn, no sale, no stock or refund rows from the attempt (compare row counts before/after). |
| D.13 | VAL-TRADE-07 | Store credit: issue, then spend the full balance from two windows at once. | One spend succeeds; `store_credit_accounts.CurrentBalance` = `SUM(store_credit_ledgers.AmountDelta)`. |

---

## Part E — Step 6: report meaning, export security, cutoff

Automated evidence to cite: `DailyReconciliation_Tests` (22),
`BusinessDayResolver_Tests` (7), `CsvEscaperTests` (12), `CsvSanitizer_Tests`
(5), `CsvExporter_Tests` (7), `MarginReport_Tests` (6), `TaxHsnReport_Tests`
(4), `SupplierPayablesReport_Tests` (3), `CustomerBalancesReport_Tests` (5).

| ID | Scenario | Do | Expect |
|---|---|---|---|
| E.1 | VAL-REPORT-01..04 basis | For one day in `c4-final`, write down sales, returns, tax, cash/UPI tender, drawer cash, receivables, payables, stock value, margin from the reports, and the matching `SUM` query for each. | Every report figure equals its ledger query; any difference is a FAIL with both numbers. |
| E.2 | Cutoff | Post a sale between 00:00 and 04:00 local (or temporarily set the cutoff with `Call PUT "/shop-config" …` — restore it afterwards). | Business date = previous day; posting timestamp = actual time; Daily Reconciliation labels per-day movement totals separately from the physical drawer balance. |
| E.3 | VAL-REPORT-02 | Return today an item sold on a previous business day; export that previous day before and after. | Previous day's posted figures unchanged; the return appears on today; report states its period basis. |
| E.4 | VAL-REPORT-03 | Create a customer named `=1+1`, one `+SUM(A1)`, one `-2`, one `@cmd`, one with a comma and a line break, and an HSN with a leading zero (e.g. `0401`). Export Tax/HSN and party (customer balances / supplier payables) CSVs. | Formula-like cells neutralised (prefixed so Excel shows text); commas/newlines quoted; leading zero kept; no "GST filing" certification wording. |
| E.5 | VAL-REPORT-03 denial | Export as Cashier and Manager (URL / API). | 403 for non-owner (reports are Owner-only at the API — confirm). |
| E.6 | VAL-REPORT-04 | After a sale, change the variant cost price, then return the item. | Return uses the original cost snapshot; historical margin unchanged; any exchange margin exclusion is labelled, not silently added. |
| E.7 **[G-10]** | Payables during a dispute | Repeat A.2.2 with a bill that has one Matched and one disputed line. | Record payable and unbilled values; classify G-10 from what you see. |

---

## Part F — Step 7: adverse authorization and recovery

Automated evidence to cite: `C4_ValSec_HttpAuthorizationAndTenantIsolation_Tests`
(20), `TenantIsolationTests` (4), `Dsec7AuthBoundaryTests` (4),
`ShiftApprovalTokens_Tests` (6), `C4_P0_5_PriceOverride_Tests` (8),
`CompleteSaleManagerApprovalTests` (6), `CollectionReversal_Tests` (6),
`SupplierBillDiscrepancy_Tests` (3), `C4_Step2_HttpWorkflow_Tests` (6).

```powershell
$owner   = Login 'owner@c4final.test'   $T
$manager = Login 'manager@c4final.test' $T
$cashier = Login 'cashier@c4final.test' $T
$ownerB  = Login 'owner@c4finalb.test'  $TB
```

### F.1 Role on posts — **[G-05]** (VAL-SEC-01)

Run each as `$cashier`, then repeat once as `$owner` as the positive control.
Use small amounts; note the cashier must have an open shift for the Cash
variants.

| ID | Call | Source predicts for cashier |
|---|---|---|
| F.1.1 | `Call POST "/supplier-payments" $cashier $T @{supplierId=$sup; paymentDate='2026-12-08'; amount=1; paymentMode='UPI'}` | 200 (accepted) |
| F.1.2 | `Call POST "/supplier-bills" $cashier $T @{supplierId=$sup; billNumber='CASHIER-1'; billDate='2026-12-08'; lines=@(@{lineNumber=1; productVariantId=$var; billedQuantity=1; billedUnitCost=1; lineTaxRate=0; lineTaxAmount=0})}` | 200 |
| F.1.3 | `Call POST "/collections" $cashier $T @{customerId=$custId; amount=1; paymentMode='UPI'}` | 201 |
| F.1.4 | `Call POST "/credit-limits/…"` (request a limit change; see `CreditLimitsController` for the route) | Refused by the handler's role check (manager or above) |
| F.1.5 | `Call POST "/purchase-returns" …` (body per `PostPurchaseReturn_Command`) | 200 |
| F.1.6 | `Call POST "/purchase-orders" …` (positive comparison) | 403 (RequireManager) |

Record actual results. F.1.1–F.1.3 and F.1.5 returning 2xx confirms G-05;
it stays a candidate blocker until the owner decides which roles may post.

### F.2 Cross-tenant and header manipulation (VAL-SEC-01)

| ID | Do | Expect |
|---|---|---|
| F.2.1 | `Call GET "/collections/$custId" $ownerB $TB` (tenant B reading tenant A's customer) | 404 / 400, no data |
| F.2.2 | `Call GET "/collections/$custId" $ownerB $T` (B's token, A's slug header) | Denied; no data |
| F.2.3 | `Call POST "/supplier-payments" $ownerB $TB @{supplierId=$sup; …}` (A's supplier) | "Supplier not found."; no row in either tenant |
| F.2.4 | `Call GET "/goods-receipts/<A's GRN id>" $ownerB $TB` | Not found |
| F.2.5 | Issue a discrepancy / reversal token in A with **B's** manager email | "Manager not found." (C4 NEW-5) |
| F.2.6 | DB after F.2: row counts in `supplier_payments`, `customer_collections`, `supplier_bills` for both tenants unchanged by F.2 | Zero side effects |

### F.3 Approval limits and tokens (VAL-SEC-02)

| ID | Do | Expect |
|---|---|---|
| F.3.1 | Cashier return > ₹1,000 | Manager approval required |
| F.3.2 | Discount above 10% | Manager approval required |
| F.3.3 | Price override | Manager only |
| F.3.4 | Close variance > ₹100 | Manager approval (B.10) |
| F.3.5 | Expiry: issue a collection-reversal token via API, wait 65 s, then call `/reverse` with it | "Approval token has expired…" ; collection not reversed |
| F.3.6 | Replay: reuse the token consumed in A.4.4 on a different collection | "does not match" / "already been used"; no change |
| F.3.7 | Payload binding: issue a bill-discrepancy token, then try to approve a **different** pending line with it | "Approval token does not match this bill line." |
| F.3.8 | Two tokens at once: request a second reversal token for the same collection inside 60 s | Readable "approval pending" refusal (C4 NEW-4), not a 500 |

### F.4 Duplicate effects (Step 7.3)

| ID | Do | Expect |
|---|---|---|
| F.4.1 | Duplicate GRN: submit Receive Goods twice quickly / re-send the request | Stock posted once per receipt; second rejected or replayed |
| F.4.2 | Duplicate supplier bill | Cite A.1.4 |
| F.4.3 **[G-11]** | Double supplier settlement | Cite A.5.2 |
| F.4.4 | Repeated customer collection | Cite A.5.1 |
| F.4.5 | Two simultaneous store-credit spends | Cite D.13 |
| F.4.6 | Duplicate exchange | Cite D.10 / D.11 |

### F.5 Invalid input and restart

| ID | Do | Expect |
|---|---|---|
| F.5.1 | Negative / zero amounts on supplier payment, collection, bill line | 400 with a readable message; no rows |
| F.5.2 | Unconfirmed UPI refund at shift close | Not counted as drawer cash |
| F.5.3 | Restart the API during an open shift and a POS draft; restart PostgreSQL | Shift still open with the same expected cash; draft recoverable or clearly discarded; no half-posted sale |
| F.5.4 | Migration recovery target: run `dotnet ef database update` against an **empty scratch database only** (never `boutiquepos_c1`) | All migrations apply from zero; record the result |

PASS for Step 7: every denial in F.2/F.3 has zero DB side effect and a
positive control that succeeds; F.1 and F.4.3 recorded as found.

---

## Scenario coverage map (runbook Section 4)

| Scenario | Covered by | Known gaps |
|---|---|---|
| VAL-TRADE-03 | D.1–D.5 + cited tests | — |
| VAL-TRADE-04 | D.6–D.12 | G-12 fixed (needs D.10/D.11) |
| VAL-TRADE-05 | A.1, A.2, B.2 | G-04 purchase return UI, G-08 |
| VAL-TRADE-06 | A.4, A.5.1 | G-01, G-02, G-03 |
| VAL-TRADE-07 | D.13, F.4.5 | — |
| VAL-TRADE-08 | A.3.5, A.4.6, B.3, B.9–B.11, C.2 expected cash | G-13 wording |
| VAL-REPORT-01 | C.1, C.2 | — |
| VAL-REPORT-02 | E.2, E.3 | — |
| VAL-REPORT-03 | E.4, E.5 | — |
| VAL-REPORT-04 | E.6 | — |
| VAL-SEC-01 | F.1, F.2, B.13 | G-05 |
| VAL-SEC-02 | A.2.3–A.2.6, A.4.4–A.4.5, F.3 | — |
