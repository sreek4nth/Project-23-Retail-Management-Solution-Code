# C4 P0 Corrections — Changeset (working note)

Source: branch `phase-c4-costing`, base HEAD `f0f65f6` + uncommitted changes (18 Nov 2026).
Review driving this: @me2unni C4 progress review, section A (P0) and D (disclosed gaps).

**Status of everything below: Implemented-Unverified.** Frontend `tsc -p tsconfig.app.json --noEmit` passed (exit 0).
Nothing on the backend has been compiled or run yet. Results go in `C4_VALIDATION_RESULTS.md` only from actual runs.

## Defect dispositions

| ID | Item | Root cause (direct evidence) | Change |
|---|---|---|---|
| P0-1 | Refund from qty x UnitPrice | `ProcessReturn_Handler` step 5/6: `ReturnQuantity * saleItem.UnitPrice`; tax snapshots unrounded proportions | New `ReturnAllocator` (cumulative-target 2dp, residual on final units) + `ReturnQuoteBuilder` (shared eligibility/amounts). LineTotal, ReservedAmount, Taxable/GST snapshots, header total all from the posted line (`TaxableAmount`+`GstAmount`, which already carry line + allocated invoice discount). Same fix applied to `ProcessExchange` returned side and `GetReturnableSaleItems.MaxRefundableAmount`. Historic SaleItem/SaleReturn rows untouched. |
| P0-2 | Duplicate SaleItemId rows validated per row | Step 4 loop compared each row to returnable qty in isolation | Rows consolidated by SaleItemId before validation; one SaleReturnItem + one reservation per original line. FOR UPDATE lock retained (and added to `ProcessExchange`, which previously had no transaction). |
| P0-3 | Unique `SaleReturnId` on RefundTransactions vs per-reservation refunds | `RefundTransactionConfiguration`: `HasIndex(SaleReturnId).IsUnique()`; second line's settlement violates it | Index replaced by partial unique `ux_refund_transactions_legacy_one_per_return` (`WHERE RefundReservationId IS NULL`) + non-unique `(TenantId, SaleReturnId)`; `SaleReturn.RefundTransaction` -> `RefundTransactions` (1:N); readers updated. New `POST /api/returns/{id}/settle` settles all Pending reservations atomically. |
| P0-4 | Caller-supplied refund amount | `SettleRefund`/`ResolveUnknownRefund` passed `request.RefundAmount ?? ReservedAmount` | Amount must equal ReservedAmount (checked before any state change); RecordRefund re-checks reservation ownership, Settled state, exact amount, aggregate <= TotalRefundableAmount. Legacy whole-return refund refused when reservations exist (`use_reservation_settlement`) or for exchanges. HTTP body can no longer set `RefundReservationId`. |
| P0-5 | ₹1,000 cashier return limit not enforced | No limit in code; no approval purpose | `ShopConfiguration.CashierReturnApprovalLimit` (default 1000.00), `ApprovalPurpose.ReturnLimitException`, payload hash over sale + consolidated lines + server total, `POST /api/returns/approval-token` (manager PIN, 60 s, single use, bound to cashier), atomic consumption in ProcessReturn, `SaleReturn.ReturnApprovalTokenId`. `resolve-refund` now RequireManager. **Price-override and posted-sale void/reversal workflows: not started.** |
| P0-6 | Shift/store attribution inferred | `ComputeExpectedCashAsync`: sales by CashierUserId over 30 days; refunds by ProcessedByUserId; no ShiftId/StoreId on money documents; invoice StoreId hard-coded `Guid.Empty` | **Blocked on owner decision** (see below). |
| NEW-1 | Credit-limit request/reject denied every real manager | Compared role to `"Owner"`/`"Manager"`; tokens carry `BoutiqueOwner`/`StoreManager`. Test fakes used the same wrong strings. | `RoleNames.IsManagerOrAbove`; 13 test fakes corrected to real role names. |
| NEW-2 | Exchange accounting incomplete | Replacement carries no GST; difference amount never tendered or in cash; replacement stock cost not consumed | Returned side corrected (P0-1/2 above). Rest needs a bounded ADR (exchange = return + new sale is the recommended model). |
| NEW-3 | UI showed generic axios errors; refund UI used legacy whole-return refund and offered refunds on exchanges | No response-error handling in `apiClient`; `ReturnDetailPage` called `recordRefund` | `api/apiError.ts`; ReturnDetail settles reservations (amount locked), lists all refunds, flags Unknown lines, never offers a refund on an exchange; ProcessReturn shows the server quote and the manager-approval step. |
| EVID-1 | Reported 294/294 includes `SettleBothReservations_TransitionsStatus_PendingThenCompleted` | That test settles two reservations of one return, which the unique SaleReturnId index (present in migrations + snapshot) forbids | Either the test fails today or `boutiquepos_c1` has drifted from migrations. Must be checked before the new migration is applied. |

## Schema change (to be generated, not hand-written)

Expected content of `C4_P0_ReturnRefundCorrections` migration:
- drop unique index `IX_RefundTransactions_SaleReturnId`; create filtered unique `ux_refund_transactions_legacy_one_per_return` and `IX_RefundTransactions_TenantId_SaleReturnId`
- add `SaleReturns.ReturnApprovalTokenId uuid NULL` + index + FK to `approval_tokens` (Restrict)
- add `shop_configurations.CashierReturnApprovalLimit numeric(18,2) NOT NULL DEFAULT 1000.00`
Forward-only, no data rewrite. Anything else in the generated file is drift and must be investigated, not committed.

## Known expected test changes
- `PhaseE_GoldenDay_Tests` (untracked) asserts the ₹100 refund / ₹484 close; under P0-1 the refund is ₹118 and close ₹466 (the published value). The fixture's ₹180 UPI + ₹20 credit sale still differs from the published ₹200 UPI — realignment is the next step.

## Open decision (P0-6)
Single-store is already the de-facto model. Proposed: enforce single store per tenant, persist `ShiftId` on Sale/Payment, RefundTransaction, CustomerCollection and cash SupplierPayment at posting time (resolved server-side from the poster's open shift), and compute shift cash by ShiftId only. Needs the owner to choose whether cash-affecting postings **require** an open shift.

## Run log

### Run 1 — 18 Nov 2026 ~12:00 IST (Aliya's machine, logs: `c4p0_build.log`, `c4p0_tests.log`, `c4_full_tests.log`)
- `dotnet build BoutiquePOS.sln`: **Build succeeded, 0 errors, 25 warnings.** No warning in any file added by this changeset (warnings are pre-existing nullability in tests/handlers + known CS0108 `CreditLimitsController.Request`).
- `dotnet ef migrations add C4_P0_ReturnRefundCorrections` -> `20261118062949_C4_P0_ReturnRefundCorrections`. Up() reviewed: exactly the expected drop/create of indexes, two added columns, one FK. No drift, no data rewrite.
- Tests: **INVALID RUN — not evidence.** `ConnectionStrings__DefaultConnection` was not a valid connection string (Npgsql: "Format of the initialization string does not conform to specification starting at index 0"). Full suite: Failed 152 / Passed 77 / Skipped 82 / Total 311 — 147 failures are that parse error; `PostgreSqlC1Fact` tests skipped as "connection string is invalid". P0 filter: 5 pure allocator tests passed, 12 DB tests skipped.
- `database update` therefore not applied; the pre-migration `SettleBothReservations` check (EVID-1) still to be run.
- One genuine failure: `RequestCreditLimitChange_Tests.Unknown_Customer_Fails` — role passed positionally as `"Manager"` (missed by the NEW-1 rename). Fixed: 7 `NewHandler(...)` calls now use `StoreManager`/`BoutiqueOwner`.
- Frontend `npm run build`: **succeeded** (tsc -b + vite build; only the pre-existing >500 kB chunk warning). `npm run lint`: no such script in package.json — lint not run.

### Run 2 — 18 Nov 2026 ~12:09 IST (connection string from API user-secrets, Database=boutiquepos_c1)
- Pre-migration `SettleBothReservations` check: **inconclusive** — the build already contained the new model, so seeding failed on the missing `SaleReturns.ReturnApprovalTokenId` column (42703) before reaching the settle path.
  EVID-1 derived evidence instead: `dotnet ef database update` executed `DROP INDEX "IX_RefundTransactions_SaleReturnId"` successfully, so the unique index existed in boutiquepos_c1. Under the pre-correction code the second RefundTransaction of one return violates it, so that test could not have passed against this database. (Derived conclusion, not a direct observation of the old run.)
- `dotnet ef database update`: **applied** `20261118062949_C4_P0_ReturnRefundCorrections` (log: `c4p0_migrate.log`). SQL matched the reviewed Up().
- P0 tests: 16/17 passed. Full suite: **309/311 passed, 0 skipped.** Failures:
  1. `P0_5_Cashier_TokenForDifferentPayload_OrExpired_OrOtherCashier_Denied` — 23505 on `IX_approval_tokens_ReferenceEntityType_ReferenceEntityId` (one UNCONSUMED token per reference entity). **Production defect in the new handler**, not only the test: an expired, never-consumed return approval would block every later approval for the same sale. Fixed: `RequestReturnLimitToken` no longer sets a reference entity at issuance (sale/lines/total are bound by the payload hash; ProcessReturn links it to the SaleReturn on consumption). Test helper mirrors this; new regression test `P0_5_RequestToken_TwiceForSameSale_AfterExpiry_BothIssued_SecondOneUsable`.
  2. `PhaseE_GoldenDay_Tests` — expected 100, actual 118: the expected P0-1 change. Fixture realigned (below).
- `SettleBothReservations_TransitionsStatus_PendingThenCompleted` now **passes** (included in the 309).

### Changes after run 2
- **Golden Day realigned to the published C4 fixture:** opening customer due ₹50 (synthetic opening-balance ledger row; no credit sale), sale ₹154 cash + ₹200 UPI, return 1 unit -> ₹118 cash refund, ₹30 collection. Asserts: stock 13 / ₹806, supplier due ₹230, customer due ₹20, cash close ₹466, net revenue ₹200, tax ₹36, net trade ₹236, margin ₹76 (COGS ₹124). Hard-coded fallback DB password removed from this file; both tests now `[PostgreSqlC1Fact]`.
- **Daily reconciliation:** `ReturnsNet` was `SUM(TotalRefundableAmount)` (tax-inclusive after P0-1, not comparable to `SalesNet`). Now ReturnsNet = gross - GST snapshots; added ReturnsTax, ReturnsGross, NetRevenue, NetTax, NetTrade (20 -> 25 lines). Legacy returns without snapshots keep net = gross (unchanged values).

## Further findings (not fixed — need a decision)
| ID | Finding | Evidence | Proposed disposition |
|---|---|---|---|
| NEW-4 | Expired, unconsumed approval tokens block re-issue for the same entity (DB unique violation -> HTTP 500) for ShiftReopen, CashVariance, CollectionReversal, CreditLimitChange, SupplierBillDiscrepancy | Filtered unique index `ConsumedAt IS NULL` on (ReferenceEntityType, ReferenceEntityId); none of the 5 issuers handles prior expired tokens | Add `SupersededAt` column; issuer marks expired unconsumed tokens for the entity superseded in the same transaction; index filter adds `SupersededAt IS NULL`. Forward-only migration + regression test per issuer. |
| SEC-3 | Development DB password hard-coded as fallback connection string in 29 test files (28 tracked; in git history since `056c26d`, C2) | `grep "Password=" BoutiquePOS.Tests` | If it equals the current password, C1 D-SEC-2 rotation is undone: rotate again, remove all fallbacks (tests skip via `PostgreSqlC1Fact` when unset). History rewrite only with owner approval. |

### Run 3 — 18 Nov 2026 ~12:14 IST (same connection, after run-2 fixes)
- `dotnet build BoutiquePOS.sln`: Build succeeded, 0 errors, 25 warnings (unchanged set).
- `dotnet test BoutiquePOS.Tests --no-build`: **Passed 312 / Failed 0 / Skipped 0** (test DLL built 12:14 IST, after the run-2 edits). Includes the realigned published Golden Day fixture and all 18 `C4_P0_ReturnRefund_Tests`.
- Status: P0-1, P0-2, P0-3, P0-4 and the return-limit part of P0-5 move from Implemented-Unverified to **Implemented, handler/DB-level tested**. Not yet: HTTP-level authorization tests, authenticated UI walkthrough, price-override and posted-sale void workflows, P0-6.

### Run 4 — 18 Nov 2026 ~12:22 IST (owner decisions of 12:16 applied)
Owner decisions: P0-6 require an open shift for cash postings (cashiers may open their own); exchanges = return + new sale (ADR first); strip committed DB-password fallbacks now; fix NEW-4 now.
- SEC-3: fallback connection strings removed from 28 test files (now `?? throw`); password redacted in `docs/c4/C4_PHASE_C_CLOSURE.md`; `appsettings.json` password (not the live one — checked by Aliya, result False) replaced with `SET_VIA_USER_SECRETS_OR_ENV`, matching the Jwt:Secret convention. Values remain in git history; rotation/history rewrite not done (owner's call).
- NEW-4: `ApprovalToken.SupersededAt` + `ApprovalTokenIssuance.PrepareForIssueAsync` used by ShiftReopen, CollectionReversal, CreditLimitChange, SupplierBillDiscrepancy issuers. Migration `20261118065029_C4_ApprovalTokenSupersede` reviewed (drop/re-create filtered unique index with `SupersededAt IS NULL`, add nullable column) and **applied**. Regression test `RequestShiftReopenToken_AfterPreviousExpiredUnused_IssuesNew_AndSupersedesOld`.
- Build: 0 errors, 25 warnings (EF1003 on the ProcessExchange row lock is the same metadata-derived table-name pattern as ProcessReturn).
- Tests: **Passed 313 / Failed 0 / Skipped 0.**

## P0-6 — Shift / store attribution (owner decision 18 Nov 2026: "require open shift")
Status: **Implemented, handler/DB-level tested** (Run 5). UI (My Shift page, POS banner) type-checked only; not yet walked through in a browser.

Defect: shift and daily expected cash attributed sales, cash refunds, cash collections and cash supplier payments by inference (same actor + business date in the shift's range, last 30 days); only cash movements carried ShiftId. A second shift by the same cashier on the same business date re-counted the first shift's cash; two cashiers could not be separated if one acted for another; StoreId was any client-supplied Guid.

Fix:
- `ShiftId` (nullable, FK Restrict, indexed with TenantId) on `sales`, `refund_transactions`, `customer_collections`, `supplier_payments`.
- `ShiftGuard` (Application/Common/Shifts): cash postings require the acting user's open shift (`no_open_shift`); non-cash postings are stamped when a shift is open. Applied in CompleteSale (any cash tender), RecordRefund (single funnel for all refund paths; Cash mode), RecordCollection (Cash), RecordSupplierPayment (Cash).
- Concurrency: postings read the shift row `FOR SHARE` inside their transaction; CloseShift now runs in a transaction and reads it `FOR UPDATE`. A posting cannot attach to a shift after its expected cash was computed.
- Expected cash (shift) and drawer lines of the daily report (CashSales, RefundCash, CollectionCash, SupplierPaymentCash, PaidIn, PaidOut) are computed by ShiftId; daily uses the store's shifts for the business date, the same population as OpeningFloat/CountedCash, so daily ExpectedCash = sum of shift expected cash. Rows with null ShiftId (pre-migration only) keep the old inference, labelled as a transition fallback. CollectionNonCash / CollectionsOfOldDues stay on received-on-date basis.
- One store per shop: `shop_configurations.StoreId` pinned by the first OpenShift; a different StoreId is refused (`single_store`). `uq_shifts_open_per_cashier` becomes (TenantId, CashierUserId) WHERE Status = Open. ReopenShift refuses while the cashier has another open shift (`shift_already_open`).
- Cashiers open their own shift: `POST /api/shifts` policy RequireManager -> RequireCashier; handler limits a cashier to CashierUserId = self (`shift_open_forbidden`); managers may open for any cashier. StoreId and CashierUserId are optional.
- `GET /api/shifts/current` (204 when none; no expected cash, so the close stays blind). CloseShift failures now carry `variance_reason_required` / `variance_approval_required`. Collections/Sales/Shifts controllers now return `{ error, code }`.
- UI: new My Shift page (`/shifts/mine`: open with float; blind close with reason and manager-PIN variance approval); POS billing shows a banner when no shift is open and handles `no_open_shift` as a definite failure. `tsc --noEmit` clean.

Tests: new `C4_P0_6_ShiftAttribution_Tests` (8): cash sale refused without shift and nothing posted; non-cash sale posts with null ShiftId; cash sale stamps ShiftId; **second shift same day excludes first shift's cash** (shift and daily); cash sale refused after close; cash collection and cash supplier payment require and stamp the shift; reopen refused while another shift is open. OpenShift_Tests: `Open_EmptyStore_Fails` replaced (behaviour intentionally changed) by store-pinning, single-store, cashier self-open and cashier-cannot-open-for-another tests. Test helper `TestShifts.EnsureOpenAsync` added to existing cash-posting tests; two tests that seeded two open shifts for one cashier adjusted.

Known limits: a collection reversed after its shift closed changes a recomputed expected cash for that shift (close snapshots are unaffected); first-ever OpenShift for a brand-new tenant racing another first open can hit the shop_configurations unique index (500, retry succeeds); ProcessExchange is not yet shift-aware (covered by the exchange ADR).

Test-database data fix (18 Nov ~12:43 IST, `boutiquepos_c1` only): 24 (tenant, cashier) groups had two open shifts - all residue from the old `StoreFilter_OnlyIncludesShiftsMatchingStoreId` test (same cashier, two stores), none in a real tenant (`"Tenants"` row check, guarded to abort otherwise). The newer shift of each pair was marked Closed (no deletes); 0 duplicate groups remain, so `uq_shifts_open_per_cashier` (TenantId, CashierUserId) can be created. The main `boutiquepos` database has not been checked.

### Run 5 — 18 Nov 2026 ~12:48 IST (P0-6)
- Build: 0 errors, 25 warnings (unchanged set).
- Migration `20261118071521_C4_P0_6_ShiftAttribution` reviewed and **applied** to `boutiquepos_c1`: nullable `ShiftId` + FK (Restrict) + (TenantId, ShiftId) index on sales, RefundTransactions, customer_collections, supplier_payments; nullable `shop_configurations.StoreId`; `uq_shifts_open_per_cashier` recreated as (TenantId, CashierUserId) WHERE Status = 0. No existing rows rewritten.
- Tests: **Passed 324 / Failed 0 / Skipped 0** (= 313 + 8 P0-6 + 4 OpenShift - 1 replaced).

## P0-5 (remaining) — Manual price override (DEC-06 #2)
Status: **Implemented, handler/DB-level tested** (Run 6). POS UI type-checked, unit-tested and production-built; not yet walked through in a browser.

Before: `CompleteSale` always priced a line at the variant's catalogue `SellingPrice`; there was no way to sell at another price, so a shopkeeper either could not, or did it with a discount (which mislabels the reason and is limited by the 10% rule).

Fix:
- `CompleteSaleLineInput.OverrideUnitPrice` (nullable). Any non-null value is an override: > 0, at most 2 decimals, at most 10,000,000 (validator and, authoritatively, the handler: `price_override_invalid`).
- Any override requires manager approval regardless of the caller's role (an owner approves their own by PIN, DEC-06 #5). One sale-approval token (Purpose `SaleDiscount`, issued by `/manager-approval/verify-pin`) covers both an above-limit discount and overrides; its payload hash now binds each overridden line's price (`|ovr|<price>` appended to the line only when present, so every existing hash is unchanged). A token approved for a different price, or for no override, fails with `manager_approval_payload_mismatch`.
- `SaleCalculator` runs on the approved price, so discounts, GST and totals are on what was actually charged. `sale_items.UnitPrice` = sold price; new nullable `sale_items.ListUnitPriceSnapshot` = catalogue price at sale time (null when no override). `Sale.ManagerApprovalId` points at the consuming token. One `SalePriceOverridden` audit row per overridden line (SKU, sold and catalogue price, quantity, token). The idempotency fingerprint includes the override (only when present).
- Returns need no change: refunds are allocated from the posted line value (P0-1), which is the overridden price.
- UI: POS cart line has a "Sell at ₹" box (blank = catalogue price); an overridden line shows the catalogue price struck through and "needs manager approval"; the approval dialog lists each changed price and sends them in the approval payload; GST summary and totals use the sold price.

Tests: `C4_P0_5_PriceOverride_Tests` (8): override without approval refused and nothing posted; with a bound token posts at the approved price, keeps the catalogue price, consumes the token and writes the audit row; token for a different price refused; token without override cannot authorise one; GST charged on the approved price (200 + 12% = 224); invalid prices refused; hash without override unchanged / override changes it; validator rules. Frontend `priceOverride.test.ts` (parser and helpers).

Known limits: a held draft does not keep an override (resume re-prices from the catalogue, so the cashier re-enters it and gets fresh approval). Reprint/GetSaleById does not yet show the catalogue price next to the sold price.

### Run 6 — 18 Nov 2026 ~12:59 IST (P0-5 price override)
- Backend build: 0 errors, 25 warnings (unchanged set). Frontend: `vitest run` 79/79 (11 files, incl. `priceOverride.test.ts`); `npm run build` (tsc -b + vite build) succeeded (chunk-size advisory only).
- Migration `20261118072701_C4_P0_5_PriceOverride` reviewed (adds nullable `sale_items.ListUnitPriceSnapshot numeric(18,2)` only) and applied to `boutiquepos_c1`.
- Tests: **Passed 332 / Failed 0 / Skipped 0** (= 324 + 8 price-override).

## P0-5 (remaining) — Void of a posted sale (DEC-06 #7)
Status: **Implemented, handler/DB-level tested** (Run 7). Void UI type-checked and production-built; not yet walked through in a browser.

Owner decision (18 Nov 2026): a sale can be voided **only while the shift that took it is open**; a sale with no shift (non-cash, no shift open) only on its own business day. After that, mistakes are corrected with a return.

Before: `ApprovalPurpose.Void` existed but nothing used it; a posted sale could not be reversed except by a return (which has a different authority limit and leaves the sale in sales/tax totals).

Design (engineering calls, recorded): whole-sale only; refused once any return/exchange exists against the sale (`sale_has_returns`) or once a collection has been applied to its credit portion (`credit_already_collected`); manager approval always required, including for a manager voiding their own sale (re-authentication by PIN, DEC-06 #5); nothing is deleted or edited away.

Implementation:
- `POST /api/sales/{id}/void-token` (`RequestSaleVoidToken`): manager email + PIN -> 60 s single-use token, Purpose `Void`, hash `Void|v1|sale|total|reason` (bound to the sale, its grand total and the exact reason). Eligibility is checked before asking the manager.
- `POST /api/sales/{id}/void` (`VoidSale`), one transaction: locks the sale row (FOR UPDATE), its shift (FOR SHARE, so it cannot close mid-void) and its item rows (FOR UPDATE, the same rows ProcessReturn/ProcessExchange lock, so a return and a void serialise); re-checks eligibility; validates and atomically consumes the token; then:
  - stock back at the cost it left (`UnitCostSnapshot`, weighted-average merge as in ProcessReturn), `InventoryLedger` rows with new `MovementType.SaleVoid`;
  - cash: `SaleVoid.CashReturned`; the sale's cash is excluded from shift expected cash and the daily drawer lines, so the drawer nets to zero;
  - UPI/card recorded as `NonCashReturned` (reversed outside the till);
  - credit portion reversed with a `SaleVoid` customer-ledger row; redeemed store credit re-issued;
  - `sales.VoidedAt` set; new `sale_voids` row (unique per sale; reason, approver token, shift, amounts); `SaleVoided` audit row.
- Returns/exchanges: `ReturnQuoteBuilder` re-reads `VoidedAt` from the database after the item-row lock and refuses a voided sale.
- Reports exclude voided sales: daily reconciliation (sales and cash lines; CreditSalesToday includes the `SaleVoid` reversal) plus 2 new lines `VoidedSalesCount` / `VoidedSalesGross` (27 lines), sales report, margin, tax/HSN, product analytics, customer analytics, customer spending summary / list totals / purchase history. GetSaleById returns `VoidedAt` + `VoidReason`; GST invoice returns `CancelledAt` (number kept, never reused).
- UI: GST invoice page has "Void sale…" (reason + manager email/PIN) and a VOID / cancelled banner showing what to hand back. `tsc --noEmit` clean.

Tests: `C4_P0_5_SaleVoid_Tests` (7): cash sale void restores stock and average cost, writes the SaleVoid ledger row, consumes and links the token, audits, expected cash nets to zero, daily shows SalesGross 0 / VoidedSalesCount 1 / VoidedSalesGross 100; refused without a token, with a token for a different reason, or a token issued to another user (nothing changes); refused after the shift closed (token left unconsumed); refused after a return; a voided sale cannot be voided again or returned; credit portion reversed on the customer ledger; token issued by manager PIN works end to end and a manager from another shop is "not found".

Known limits: store-credit re-issue path is implemented but not covered by a test; the collected-credit refusal is implemented but not covered by a test; customer purchase history hides voided sales rather than listing them marked VOID; the thermal receipt reprint does not yet print "VOID".

## NEW-5 — Manager PIN approvals were not scoped to the shop (found 18 Nov while building the void)
Emails are unique per tenant (`users (TenantId, Email)`), and `users` has no tenant query filter, but all 7 manager-PIN issuers looked the manager up by email only: VerifyManagerPin (sale discount/override), RequestCashVarianceToken, RequestReturnLimitToken, RequestShiftReopenToken, IssueCollectionReversalToken, IssueCreditLimitChangeToken, IssueSupplierBillDiscrepancyToken. Effect: a manager account in **another shop** (with its PIN) could issue approvals here where the token was stamped with the current tenant (the three issuers with a tenant context), and a manager whose email exists in two shops could be matched to the wrong account. Login was already tenant-scoped. The existing VerifyManagerPin tests reuse `mgr@test.example` in every test tenant and passed only because each test rolls back.
Fix: all 7 lookups filter `u.TenantId == <caller's tenant>`; the 4 issuers without a tenant context now take `ITenantContext` and stamp tokens with the caller's tenant (not the manager row's). Tests: `Verify_ManagerFromAnotherShop_IsNotFound_NoTokenIssued`, and the void-token cross-shop case above; 11 test call sites updated for the new constructor parameter.

### Run 7 — 18 Nov 2026 ~15:31 IST (P0-5 void + NEW-5)
- Backend build: 0 errors, 25 warnings (unchanged set). Frontend `npm run build` succeeded.
- First generated migration (`20261118074157_C4_P0_5_SaleVoid`) was wrong: `SaleVoidConfiguration` had not been registered in `BoutiqueDbContext.OnModelCreating` (configurations are registered explicitly, not assembly-scanned), so EF produced a `SaleVoids` table with a cascading FK and no unique index/precision. Caught at review, **never applied**, removed with `ef migrations remove`; configuration registered; regenerated as `20261118095641_C4_P0_5_SaleVoid` (`sale_voids`, Restrict FKs to sales/shifts/approval_tokens, `ux_sale_voids_sale` unique, numeric(18,2), reason varchar(500); nullable `sales.VoidedAt`), reviewed and **applied** to `boutiquepos_c1`.
- Tests: **Passed 340 / Failed 0 / Skipped 0** (= 332 + 7 void + 1 NEW-5).

## VAL-SEC-01 / VAL-SEC-02 — HTTP-level authorization and tenant isolation tests
Status: **Implemented, HTTP-level tested** (Run 8): all 10 probes pass against the hosted API and `boutiquepos_c1`. No new defect found beyond NEW-5 (already fixed).

The review disclosed that authorization and tenant isolation were only tested at handler level, which bypasses the pipeline that enforces them. New `C4_ValSec_HttpAuthorizationAndTenantIsolation_Tests` host the real API in-process (`WebApplicationFactory<Program>`, new test package `Microsoft.AspNetCore.Mvc.Testing` 10.0.0; `public partial class Program {}` added to Program.cs, no runtime effect) and send real HTTP requests through JWT bearer validation, `TenantResolverMiddleware`, role policies, controllers and PostgreSQL. Tokens are minted by the app's own `IJwtService` with a test-only signing key for tenants/users seeded fresh in `boutiquepos_c1`.

VAL-SEC-01 (authentication / roles): no token -> 401; token signed with another key (claiming BoutiqueOwner) -> 401; cashier -> 403 on manager/owner endpoints (inventory ledger, valuation, adjustments, resolve-refund, set-pin, gst-config); manager -> 403 on owner endpoint, allowed on manager endpoint; cashier opens own shift over HTTP but is refused opening one for another cashier (`shift_open_forbidden`).
VAL-SEC-02 (tenant isolation): token for unknown or inactive tenant -> 403; `X-Tenant-Slug` not matching the token -> 403; shop A cannot read shop B's customer by id, summary, or list search (control: shop B can); shop A's manager cannot close shop B's shift (and nothing is written); shop A's cashier cannot obtain an approval from shop B's manager PIN (NEW-5 over HTTP; control: shop B's own cashier can).

Scope note: a representative probe set, not an exhaustive endpoint matrix; every probe has a positive control where a negative result alone could be a false pass.

### Run 8 — 18 Nov 2026 ~15:40 IST (VAL-SEC)
- `dotnet restore` (adds Microsoft.AspNetCore.Mvc.Testing 10.0.0), build, full test run.
- Tests: **Passed 350 / Failed 0 / Skipped 0** (= 340 + 10 VAL-SEC). Skipped = 0 confirms every `[PostgreSqlC1Fact]` ran against the database rather than being skipped.
