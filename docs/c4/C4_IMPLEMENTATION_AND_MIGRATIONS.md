# C4 Implementation & Migrations

Branch `phase-c4-costing`. This is the implementation-facing companion to
`C4_DEFECT_REGISTER.md` (what was wrong) and `C4_VALIDATION_RESULTS.md`
(what was run) Ã¢â‚¬â€ it's the "what changed and where" reference.

## Migrations applied, in order, to `boutiquepos_c1`

| Migration | Adds | Reviewed before apply? |
|---|---|---|
| `20261118062949_C4_P0_ReturnRefundCorrections` | Drops unique `IX_RefundTransactions_SaleReturnId`; adds filtered unique `ux_refund_transactions_legacy_one_per_return` (`WHERE RefundReservationId IS NULL`) + `(TenantId, SaleReturnId)` index; `SaleReturns.ReturnApprovalTokenId uuid NULL` + FK to `approval_tokens`; `shop_configurations.CashierReturnApprovalLimit numeric(18,2) DEFAULT 1000.00` | Yes Ã¢â‚¬â€ matched expected Up() exactly, no drift |
| `20261118065029_C4_ApprovalTokenSupersede` | `approval_tokens.SupersededAt` (nullable); filtered unique index rebuilt with `WHERE ConsumedAt IS NULL AND SupersededAt IS NULL` | Yes |
| `20261118071521_C4_P0_6_ShiftAttribution` | Nullable `ShiftId` + FK (Restrict) + `(TenantId, ShiftId)` index on `sales`, `RefundTransactions`, `customer_collections`, `supplier_payments`; nullable `shop_configurations.StoreId`; `uq_shifts_open_per_cashier` recreated as `(TenantId, CashierUserId) WHERE Status = 0` | Yes |
| `20261118072701_C4_P0_5_PriceOverride` | `sale_items.ListUnitPriceSnapshot numeric(18,2)` (nullable) | Yes |
| `20261118095641_C4_P0_5_SaleVoid` | New `sale_voids` table (Restrict FKs to `sales`/`shifts`/`approval_tokens`, `ux_sale_voids_sale` unique on SaleId, `numeric(18,2)` money columns, `varchar(500)` reason); nullable `sales.VoidedAt` | Yes Ã¢â‚¬â€ **a first attempt (`20261118074157_C4_P0_5_SaleVoid`) was generated wrong** (unregistered `SaleVoidConfiguration` Ã¢â€ â€™ PascalCase table, cascading delete, no unique index, imprecise numeric type), caught at review before being applied anywhere, removed with `ef migrations remove`, and regenerated correctly after fixing the registration |

All five are forward-only; none rewrites existing data. Every migration's
`Up()` was read in full before the corresponding `dotnet ef database update`
was run, not after.

## What changed, by defect ID

### P0-1 / P0-2 / P0-3 / P0-4 Ã¢â‚¬â€ Return & refund correctness
- New: `Application/Common/Returns/ReturnAllocator.cs`, consumed by the
  shared `Features/Returns/Common/ReturnQuoteBuilder.cs`.
- Changed: `ProcessReturn_Handler.cs`, `ProcessExchange_Handler.cs`,
  `GetReturnableSaleItems_Handler.cs`, `SettleRefund_Handler.cs`,
  `ResolveUnknownRefund_Handler.cs`, new `SettleReturnRefunds_Handler.cs`
  (`POST /api/returns/{id}/settle`).
- Schema: see `20261118062949_C4_P0_ReturnRefundCorrections` above.

### P0-5a Ã¢â‚¬â€ Cashier return limit
- New: `ApprovalPurpose.ReturnLimitException`,
  `Features/Returns/.../RequestReturnLimitToken_Command.cs`
  (`POST /api/returns/approval-token`).
- Changed: `ShopConfiguration.CashierReturnApprovalLimit`,
  `ProcessReturn_Handler.cs` (consumes the token atomically),
  `SaleReturn.ReturnApprovalTokenId`.

### P0-5b Ã¢â‚¬â€ Manual price override
- Changed: `CompleteSaleLineInput.OverrideUnitPrice`,
  `CompleteSale_Handler.cs` (validation, SaleCalculator on approved price,
  `ListUnitPriceSnapshot`, `SalePriceOverridden` audit row, idempotency
  fingerprint), `ApprovalPayloadHasher.cs` (`|ovr|<price>` suffix, legacy
  hashes unchanged), `VerifyManagerPin_Handler.cs`.
- Frontend: `services/billing/priceOverride.ts`,
  `components/billing/BillingCartPanel.tsx` ("Sell at Ã¢â€šÂ¹" control),
  `components/billing/GstSummaryPanel.tsx`, `pages/billing/POSBillingPage.tsx`.
- Schema: `20261118072701_C4_P0_5_PriceOverride`.

### P0-5c Ã¢â‚¬â€ Void of a posted sale
- New: `Domain/Entities/Billing/SaleVoid.cs`,
  `Features/Billing/VoidSale/SaleVoidRules.cs`,
  `RequestSaleVoidToken_Command.cs` (`POST /api/sales/{id}/void-token`),
  `VoidSale_Command.cs` (`POST /api/sales/{id}/void`).
- Changed: `Sale.VoidedAt`, `AuditAction.SaleVoided`,
  `MovementType.SaleVoid`, `ReturnQuoteBuilder.cs` (re-checks `VoidedAt`),
  report handlers (`GetSalesReport_Handler.cs`, `GetMarginReport_Handler.cs`,
  `GetTaxHsnReport_Handler.cs`, `GetProductAnalytics_Handler.cs`,
  `GetCustomerAnalytics_Handler.cs`,
  `Customer_GetSpendingSummary_Handler.cs`,
  `Customer_GetPurchaseHistory_Handler.cs`, `Customer_GetAll_Handler.cs`),
  `DailyReconciliationService.cs` (+`VoidedSalesCount`/`VoidedSalesGross`),
  `GetSaleById_Handler.cs`, `GetGstInvoice_Handler.cs`.
- Frontend: `services/billing/saleVoidService.ts`,
  `components/billing/VoidSaleDialog.tsx`, `pages/gst/GstInvoicePage.tsx`.
- Schema: `20261118095641_C4_P0_5_SaleVoid`.

### P0-6 Ã¢â‚¬â€ Shift / store attribution
- New: `Application/Common/Shifts/ShiftGuard.cs`,
  `Features/Shifts/Current/GetCurrentShift_Handler.cs`
  (`GET /api/shifts/current`).
- Changed: `ShiftId` added to `Sale`, `RefundTransaction`,
  `CustomerCollection`, `SupplierPayment`; `StoreId` added to
  `ShopConfiguration`; `CompleteSale_Handler.cs`, `RecordRefund_Handler.cs`,
  `RecordCollection_Command.cs`, `RecordSupplierPayment_Handler.cs`
  (all call `ShiftGuard`); `OpenShift_Handler.cs` /
  `OpenShift_Validator.cs` (cashier self-open, store pinning),
  `ShiftsController.cs` (`RequireCashier` policy, `code` on every
  response), `CloseShift_Handler.cs` (transaction + row lock),
  `ReopenShift_Handler.cs` (refuses while another shift is open),
  `DailyReconciliationService.cs` (ShiftId-based drawer lines, with a
  documented legacy fallback for pre-migration null-ShiftId rows).
- Frontend: `types/shifts.ts`, `services/shifts/shiftsService.ts`,
  `pages/shifts/MyShiftPage.tsx`, `components/shifts/ShiftStatusBanner.tsx`,
  wired into `routes/AppRoutes.tsx`, `components/Sidebar.tsx`,
  `pages/billing/POSBillingPage.tsx`.
- Schema: `20261118071521_C4_P0_6_ShiftAttribution`.

### NEW-1 Ã¢â‚¬â€ Role-name comparison bug
- Changed: new `RoleNames.IsManagerOrAbove` helper; 13 test fakes corrected
  to use `StoreManager`/`BoutiqueOwner` instead of literal
  `"Manager"`/`"Owner"`.

### NEW-6 Ã¢â‚¬â€ Dashboard 403 for non-owner roles; voided sales in dashboard KPIs
- Found: every logged-in role lands on `/dashboard` by default, but
  `DashboardController` was `[Authorize(Policy = PolicyNames.RequireOwner)]`,
  so a StoreManager or Cashier got a 403 on first login ("Failed to load
  dashboard. Please refresh."). Separately, `GetDashboardSummary_Handler`
  queried `Invoices` without excluding voided sales.
- Changed: `BoutiquePOS.API/Controllers/DashboardController.cs` policy to
  `PolicyNames.RequireCashier`;
  `BoutiquePOS.Application/Features/Reports/Dashboard/GetDashboardSummary_Handler.cs`
  joins `Sale` and filters `VoidedAt == null`.
- New test: `BoutiquePOS.Tests/DashboardSummary_Tests.cs`.
- Worth a deliberate sanity check, not just a test pass: this now shows
  revenue/margin KPIs to the Cashier role store-wide, which the review
  never asked about either way Ã¢â‚¬â€ confirm that's the data exposure you
  actually want for that role before treating this as final.

### NEW-7 Ã¢â‚¬â€ DamagedStock approval-token issuer missing; no payload-hash check
- Found: `DisposeStock_Handler` requires an `ApprovalToken` (Purpose
  `DamagedStockWriteOff`/`DamagedStockReinstatement`) for Quarantine,
  WriteOff and Reinstatement transitions, but no endpoint anywhere in the
  API issued one Ã¢â‚¬â€ only `DisposeStock_Tests.cs` created such a token
  directly in the test DB. A cashier could never actually complete those
  workflows through the real API. Separately, the handler checked the
  token's Purpose/ConsumedAt/ExpiresAt but never its `ApprovedPayloadHash`,
  so a valid token for one variant/quantity could be replayed against a
  different one.
- Changed: added
  `BoutiquePOS.Application/Features/DamagedStock/RequestDamagedStockToken_Command.cs`
  (mirrors `RequestSaleVoidToken`'s pattern Ã¢â‚¬â€ 60s single-use token,
  tenant-scoped manager lookup from the start per NEW-5, only issues a
  token for a transition that actually needs one); wired
  `POST /api/damaged-stock/approval-token` on `DamagedStockController.cs`;
  added `ApprovalPayloadHasher.ComputeDamagedStockHash`;
  `DisposeStock_Handler.cs` now recomputes and compares that hash before
  consuming the token.
- New tests: `BoutiquePOS.Tests/RequestDamagedStockToken_Tests.cs` (5
  tests). Updated `DisposeStock_Tests.cs`'s `SeedApprovalToken` helper to
  compute a real hash instead of the placeholder `"dummy-hash-for-test"`
  string, which would now be rejected.

### NEW-8 Ã¢â‚¬â€ Sidebar Reports section ungated despite RequireOwner backend policy
- Found: `Sidebar.tsx`'s entire "Reports" section (Sales, Inventory,
  Stock-Movement, Product Analytics, Customer Analytics) was rendered
  unconditionally for every role, but `ReportsController` is
  `[Authorize(Policy = PolicyNames.RequireOwner)]` at the class level Ã¢â‚¬â€
  `RequireOwner` maps to `BoutiqueOwner`/`SuperAdmin` only
  (`Program.cs`), so `StoreManager` does not qualify. Every StoreManager
  and Cashier clicking any of those 5 links got a silent 403 Ã¢â‚¬â€ the same
  class of bug as NEW-6, not caught during the earlier validation cycle.
- Changed: `frontend/boutiquepos-web/src/components/Sidebar.tsx` Ã¢â‚¬â€ added
  an `isOwner` check (`BoutiqueOwner`/`SuperAdmin` only, distinct from the
  existing `isOwnerOrManager`) and gated the whole Reports section behind
  it, including the 4 new report links added in the same change (Margin,
  Tax/HSN, Customer Balances, Supplier Payables). Daily Reconciliation and
  Damaged Stock were added ungated, matching their actual backend
  policies (`RequireCashier` and plain `[Authorize]` respectively).

### Section C screens Ã¢â‚¬â€ 6 backend-only workflows given a frontend
- Found: Margin report, Tax/HSN report, Customer Balances report,
  Supplier Payables report, Daily Reconciliation, and the DisposeStock
  damaged-stock workflow all had a working backend and zero frontend.
  Shift cash-movements (`RecordCashMovement`) and shift reopen
  (`RequestShiftReopenToken`/`ReopenShift`) likewise had no UI.
- Added: `pages/reports/{MarginReportPage,TaxHsnReportPage,
  CustomerBalancesReportPage,SupplierPayablesReportPage}.tsx`,
  `pages/reconciliation/DailyReconciliationPage.tsx`,
  `pages/inventory/DamagedStockPage.tsx`; extended
  `services/reports/reportsService.ts`, `services/shifts/shiftsService.ts`;
  new `services/reconciliation/reconciliationService.ts`,
  `services/damagedStock/damagedStockService.ts`; new
  `types/reconciliation.ts`, `types/damagedStock.ts`; extended
  `types/reports.ts`, `types/shifts.ts`; routes added in
  `routes/AppRoutes.tsx`; nav entries added in `Sidebar.tsx` (see NEW-8).
- Daily Reconciliation needs a `storeId` the frontend has no directory
  for (single-store tenants so far, no `/stores` service exists); the
  page defaults it from the caller's current shift and falls back to a
  manual field.
- Verified in Run 11 (19 Nov 2026): `npm run build` succeeded (TypeScript
  compilation and Vite production build); `npm run test` passed 79/79 across
  11 files. Vite emitted non-fatal deprecation and large-chunk warnings.
  Browser validation of the six Section C screens remains outstanding — see
  `C4_VALIDATION_RESULTS.md`.

### NEW-9 Ã¢â‚¬â€ customer-balances CSV missing UnagedBalance column
- Found: `ReportsController.GetCustomerBalancesReport`'s CSV `headers` and
  row-mapping arrays omitted `UnagedBalance`, even though it's on the DTO
  and present in the JSON response (this was the review's own Section D
  item, now actually fixed).
- Changed: appended `UnagedBalance` as the CSV's last column, so no
  existing column shifts position for a consumer parsing by index.

### NEW-10 Ã¢â‚¬â€ CS0108 warning and NU1903 advisory
- Found: `CreditLimitsController.Request(...)` triggered CS0108 (hides
  `ControllerBase.Request`); `Microsoft.AspNetCore.OpenApi` 10.0.x
  transitively pulls `Microsoft.OpenApi` 2.0.0, flagged NU1903
  (GHSA-v5pm-xwqc-g5wc, stack-overflow DoS via a circular `$ref`).
- Changed: renamed the action to `RequestChange` (route comes from
  `[HttpPost]`, unaffected by the method name); added a direct
  `<PackageReference Include="Microsoft.OpenApi" Version="2.7.5" />` to
  `BoutiquePOS.API.csproj` to force resolution to the patched 2.x version
  (3.x is a breaking change this `Microsoft.AspNetCore.OpenApi` version
  doesn't support, confirmed via the upstream GitHub issue discussing this
  exact default-version problem).

### NEW-4 Ã¢â‚¬â€ Expired approval tokens blocking re-issue
- Changed: `ApprovalToken.SupersededAt`; shared
  `ApprovalTokenIssuance.PrepareForIssueAsync`, used by
  `RequestShiftReopenToken_Command.cs`,
  `IssueCollectionReversalToken_Command.cs`,
  `IssueCreditLimitChangeToken_Command.cs`,
  `IssueSupplierBillDiscrepancyToken_Command.cs`.
- Schema: `20261118065029_C4_ApprovalTokenSupersede`.

### NEW-5 Ã¢â‚¬â€ Manager-PIN approvals not tenant-scoped
- Changed: tenant-scoped manager lookup in all 7 issuers Ã¢â‚¬â€
  `RequestCashVarianceToken_Command.cs`,
  `RequestReturnLimitToken_Command.cs`,
  `RequestShiftReopenToken_Command.cs`,
  `RequestSaleVoidToken_Command.cs`,
  `IssueCollectionReversalToken_Command.cs`,
  `IssueCreditLimitChangeToken_Command.cs`,
  `IssueSupplierBillDiscrepancyToken_Command.cs`,
  `VerifyManagerPin_Handler.cs`; 4 of these gained a new `ITenantContext`
  constructor parameter (11 test call sites updated accordingly).

### VAL-SEC-01 / VAL-SEC-02 Ã¢â‚¬â€ HTTP-level authorization & tenant isolation tests
- New: `BoutiquePOS.Tests/C4_ValSec_HttpAuthorizationAndTenantIsolation_Tests.cs`
  (`WebApplicationFactory<Program>`-based, 12 tests).
- Changed: `BoutiquePOS.API/Program.cs` (added
  `public partial class Program {}` marker, no runtime effect);
  `BoutiquePOS.Tests/BoutiquePOS.Tests.csproj` (added
  `Microsoft.AspNetCore.Mvc.Testing` 10.0.0).

### SEC-3 Ã¢â‚¬â€ Hard-coded dev DB password
- Changed: fallback connection strings removed from 28 test files (now
  `?? throw`); `appsettings.json` password placeholder replaced with
  `SET_VIA_USER_SECRETS_OR_ENV`; password redacted in
  `docs/c4/C4_PHASE_C_CLOSURE.md`. **The value is still present in git
  history** Ã¢â‚¬â€ rotation and/or history rewrite was left to the repo owner,
  not performed here.

## Deliberately not implemented in this pass
- **Unknown refund manager-resolution UI** â€” the backend `POST /api/returns/resolve-refund` endpoint exists, and the manager-facing UI exists in `frontend/boutiquepos-web/src/pages/returns/ReturnDetailPage.tsx`. The walkthrough reservation (demo data, no physical cash collected or refunded) was resolved to Failed through the application's Resolve refund screen on 24 Nov 2026 by the Walkthrough Owner account. No audit row exists for it because the RefundReservationResolved audit action was added on 26 Nov 2026. See C4_VALIDATION_RESULTS.md, "P0-C final evidence".
- **NEW-2 (exchange accounting)** Ã¢â‚¬â€ `docs/c4/C4_ADR_007_Exchange_As_Return_Plus_Sale.md`
  is a design doc only. Raised proactively (not by the maintainer's
  review), and explicitly deferred until the review's own P0 list is
  fully closed.

## Test-database-only data fix (not a code change)
18 Nov 2026 ~12:43 IST: 24 `(tenant, cashier)` groups in `boutiquepos_c1`
had two open shifts each, all residue from a since-corrected test
(`StoreFilter_OnlyIncludesShiftsMatchingStoreId`) that legitimately opened
two shifts for one cashier across two stores under the old per-store
unique index. Verified via the `Tenants` table that every affected row
belonged to a test tenant before closing (not deleting) the newer shift of
each pair. 0 duplicate groups remained afterward, which is what let the new
per-cashier unique index (`uq_shifts_open_per_cashier`) be created. The
main `boutiquepos` database was not touched or checked.
