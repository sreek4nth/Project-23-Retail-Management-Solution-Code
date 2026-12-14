# C4 Validation Results

What was actually run, and what it showed. Every number below comes from a
test run Aliya executed and pasted back — nothing here is inferred or
assumed from code existing. Full narrative run log (including the two
invalid/intermediate runs and the migration mistake) is in
`C4_P0_CORRECTIONS_CHANGESET.md`; this is the summary.

## Automated test results, by run

| Run | What changed since the prior run | Result |
|---|---|---|
| 1 | Initial P0-1..P0-4 + NEW-1 | **Invalid** — bad connection string; 147/152 failures were that parse error, not real failures. Not counted as evidence. |
| 2 | Fixed connection string; migration `C4_P0_ReturnRefundCorrections` applied | 309/311 passed, 0 skipped. 2 failures: a production defect in the new return-approval-token issuer (token reference-entity collision — fixed), and the Golden Day fixture's pre-existing expected numbers (realigned to the published fixture) |
| 3 | Run-2 fixes applied | **312/312 passed, 0 failed, 0 skipped** |
| 4 | SEC-3 (password fallback removal) + NEW-4 (token supersede) | **313/313 passed, 0 failed, 0 skipped** |
| 5 | P0-6 (shift/store attribution) implemented | **324/324 passed, 0 failed, 0 skipped** |
| 6 | P0-5 price override implemented | **332/332 passed, 0 failed, 0 skipped**. Frontend: `vitest run` 79/79, `npm run build` succeeded |
| 7 | P0-5 void of a posted sale + NEW-5 (tenant-scoped manager PIN) implemented | **340/340 passed, 0 failed, 0 skipped** |
| 8 | VAL-SEC-01/02 (HTTP-level authorization & tenant isolation) implemented | **350/350 passed, 0 failed, 0 skipped** |
| 9 | DashboardController authorization fixed (`RequireCashier`), voided sales excluded from summary KPIs (`DashboardSummary_Tests`) | **351/351 passed, 0 failed, 0 skipped** |
| 10 | NEW-7 (DamagedStock approval-token issuer added + payload-hash hardening on `DisposeStock_Handler`, `RequestDamagedStockToken_Tests` added), NEW-9 (customer-balances CSV UnagedBalance column), NEW-10 (CS0108 rename, NU1903 package pin) | **356/356 passed, 0 failed, 0 skipped**. Frontend: `tsc --noEmit` clean (`npm run build`/`vitest` pending — Aliya to run; the earlier 332/79 frontend numbers are from before this run and have not been re-verified against the Sidebar/MyShiftPage/new-pages changes in this run) |

| 11 | Latest full backend suite and frontend revalidation (19 Nov 2026) | **Backend: 360/360 passed, 0 failed, 0 skipped** (`net10.0`). Frontend: `npm run build` succeeded (TypeScript and Vite); `npm run test` passed **79/79** across 11 files. Build completed with non-fatal Vite deprecation and large-chunk warnings. |

A later targeted run covering `C4_P0_5_SaleVoid_Tests` (9 tests) and
`C4_ValSec_HttpAuthorizationAndTenantIsolation_Tests` (12 tests) passed
**21/21, 0 failed, 0 skipped**. This targeted result is separate from Run
10 or Run 11 and must not be added to either full-suite total.
Current state: **360/360 backend tests passing, 0 failed, 0 skipped**, against
`boutiquepos_c1` with all 5 migrations above applied. `0 skipped` matters
specifically because the DB-dependent tests (`[PostgreSqlC1Fact]`) skip
themselves silently when the connection string is missing or invalid — 0
skipped is the confirmation that every one of them actually ran against a
real database, not that the suite is merely passing.

## What's covered at each level

| Level | Covered by | Status |
|---|---|---|
| Pure logic (allocators, hashers, validators) | xUnit unit tests | Covered |
| Handler + database (EF Core against `boutiquepos_c1`) | `[PostgreSqlC1Fact]` integration tests | Covered — this is the bulk of the 356 |
| HTTP (auth, tenant isolation, role policy, real controllers) | `C4_ValSec_HttpAuthorizationAndTenantIsolation_Tests` (`WebApplicationFactory<Program>`), 12 tests | Covered for a representative probe set (see scope note below) — not an exhaustive endpoint matrix |
| Authenticated browser UI (screen -> API -> DB -> report) | `C4_MANUAL_UI_WALKTHROUGH.md` | **Partially completed** — Parts 0–5 attempted; Parts 7–8 and Section C browser validation outstanding; see below |
| Frontend unit/type-check | `vitest`, `tsc --noEmit`, `npm run build` | Latest `tsc --noEmit` clean; latest build and Vitest pending |

### VAL-SEC-01 / VAL-SEC-02 scope note
12 tests covering representative probes, with positive controls (so a negative result can't be a
false pass): unauthenticated and badly-signed tokens rejected (401);
cashier forbidden from manager/owner endpoints, manager forbidden from
owner endpoints (403, with the allowed case also checked); a cashier can
open their own shift but not another cashier's; tokens for an unknown or
inactive tenant rejected (403); `X-Tenant-Slug` mismatch rejected (403);
shop A cannot read or act on shop B's customers, shifts, or manager-PIN
approvals (each with shop B's own access as the control). No new defect
surfaced beyond the already-fixed NEW-5.

## Manual UI walkthrough — status: PARTIALLY COMPLETED (19 Nov 2026)

The authenticated browser walkthrough was started against the live app using
the retained `c4-walkthrough` tenant.

| Part | Result |
|---|---|
| 0 — Catalog setup | Successful |
| 1 — Shift opening | Successful; cashier shift opened with ₹500 float |
| 2 — Price override and sale | Successful; manager-approved override from ₹1,500 to ₹1,200 |
| 3 — Sale void | Not completed. Sales Report exposed aggregate data without invoice navigation; direct invoice access failed because GST configuration was unavailable |
| 4 — Second sale | Successful; invoice `INV/26-27/0002`, total ₹1,680 |
| 5 — Return | Return created with manager PIN; status Pending; refund remained Unknown |
| 6 — Unknown refund resolution | No manager resolution UI was available. Backend resolution endpoint exists; maintainer follow-up required |
| 7 — Shift close and variance | Not completed |
| 8 — Final Sales Report | Not completed |

**Refund safety:** No cash was handed to the customer. No successful refund
settlement is claimed. The Unknown refund remains unresolved and must be
handled by an authorized manager through a maintainer-provided workflow.
No endpoint or database update was used to resolve it.

The `c4-walkthrough` tenant data is intentionally retained as evidence.
Parts 7 and 8 remain outstanding. The six Section C screens have not yet
received browser validation. This is partial browser evidence, not a
completed walkthrough.
## Section C screens (Run 10) — status: built, browser validation outstanding

Six screens that previously had a backend but no frontend at all (review
Section C) were built in Run 10: Margin Report, Tax/HSN Report, Customer
Balances, Supplier Payables, Daily Reconciliation, and Damaged Stock
disposition, plus cash-movement (Paid In/Out) and reopen controls on My
Shift.

The latest `tsc --noEmit` check was clean. The latest `npm run build` and
Vitest results remain pending. None of the six Section C screens has yet
been confirmed through the browser walkthrough. A successful TypeScript
check does not establish that the screens render correctly or that their
API interactions work.
### Why this had to be a manual script rather than automated browser testing
An attempt was made to drive this walkthrough directly (via a Claude
built-in-browser pane) rather than handing it to Aliya. It surfaced a real
environment constraint, not an application defect: that browser pane
blocks all in-page network requests from JavaScript (confirmed with a
direct `fetch()` test against both the app's own API and an unrelated
public domain, both failing identically) while still allowing direct
navigation. A single-page app that does everything through AJAX calls
cannot be exercised that way. Connecting the Claude-in-Chrome extension
(the user's real browser, without that restriction) was offered as an
alternative but not set up in this session, so the walkthrough was handed
off as a manual script instead. This is noted here for anyone re-running
this pack's validation later: it is an environment limitation, not
something to "fix" in the application.


## Manual UI walkthrough update — 25 November 2026

**Status: Parts 0–8 completed for the exercised workflow, with qualifications.** This update supplements the 19 November historical record above; it does not replace it or establish overall C4 acceptance.

The authenticated browser walkthrough was continued against the retained `c4-walkthrough` tenant.

| Part | Result and evidence |
|---|---|
| 0 — Catalog setup | Existing product and variant inspected. SKU `WALK-KURTHI-M`, size M, color Red, cost ₹800, selling price ₹1,500, MRP ₹1,800. Existing SKU retained; no duplicate product created. |
| 1 — Cashier shift | Cashier shift opened with ₹500 float. |
| 2 — Price override and sale | Manager-approved price override from ₹1,500 to ₹1,200. Invoice `INV/26-27/0007`, total ₹1,344 including ₹144 GST. |
| 3 — Sale void | Successfully voided `INV/26-27/0007`. UI confirmed ₹1,344 cash hand-back. Database inspection verified the void audit record, void timestamp, cash returned and inventory restoration from 18 to 19 units. |
| 4 — Second sale | New shift opened under an Owner account, not the Cashier account. Invoice `INV/26-27/0008`, total ₹1,680 including ₹180 GST. |
| 5 — Return | Return of one item processed successfully after manager approval. Return ID `a06a995a-c64c-4617-aa44-4454e9b8835c`. |
| 6 — Refund | UI confirmed a ₹1,680 cash refund as recorded. Database confirmed the return's Completed status and refund confirmation. This was an immediate recorded cash refund, not resolution of the separate older Unknown refund. Physical cash handover was not independently verified. |
| 7 — Shift close | The first Cashier shift was closed with a simulated counted amount of ₹500. Expected ₹500; difference ₹0. This was not a physical cash count. The second Owner shift remains open. |
| 8 — Sales Report | Report displayed 3 invoices, gross sales ₹3,778.95, tax ₹379.95, returns ₹2,098.95 and net sales ₹1,680.00. These totals reconciled with the inspected invoice and return records for the exercised tenant scope. |

### Qualifications and outstanding observations

- The older Unknown refund remains unresolved. No database update or endpoint was used to resolve it. The new confirmed refund above does not resolve that older record.
- The second shift belongs to an Owner account and remains open. It was not closed as part of this walkthrough.
- The ₹500 shift count was simulated, not physically counted.
- Physical cash handover for the ₹1,680 refund was not independently verified.
- The report deducted a Pending return of ₹418.95 from net sales. Whether pending returns should reduce net sales before refund completion requires maintainer review.
- The Payment Mode Split displayed ₹3,778.95 cash. Whether this represents gross cash sales rather than cash retained after refunds requires clarification of the report definition.
- A potential shift-close ownership authorization gap remains a maintainer review item. No cross-user shift-close attempt was made.
- The walkthrough covered this specific sequence only. It does not establish completion of all P0-A operational workflows or validation of the six Section C screens.
- The `c4-walkthrough` tenant data is intentionally retained as evidence.

### P0-B — GST-independent sale detail and void source inspection

Source inspection on 25 November found:

- `GetGstInvoice_Handler` reads historical invoice and item snapshots and does not directly query active GST configuration.
- `GetSaleById_Handler` reads the stored sale, invoice and item snapshots and does not directly query active GST configuration.
- `VoidSale_Handler` contains no direct active-GST configuration dependency or GST calculation.
- The frontend invoice page exposes the void dialog using the sale ID. Invoice number and grand total are optional dialog details.
- `saleVoidService` requests an approval token and submits the void using the sale ID, reason and approval token.

The existing source-level test review found snapshot-preservation and no-GST invoice-readability coverage, as well as general sale-void tests. It did not identify explicit void regression tests for both absent active GST configuration and replaced active GST configuration.

**P0-B status: Partially evidenced; runtime validation remains outstanding.** The 25 November successful void demonstrates the exercised void workflow, but it does not establish that voiding works when active GST configuration is absent or replaced. Those two scenarios require explicit regression coverage and execution before P0-B can be marked fully validated.

### Overall walkthrough conclusion

The limited 25 November browser sequence (Parts 0–8) was completed with the qualifications above. This does not close C4. The older Unknown refund, outstanding operational workflows, Section C browser validation, P0-B runtime scenarios and other previously recorded C4 blockers remain open. C5 remains blocked pending formal C4 acceptance.


## Backend validation update — 25 November 2026, 14:09 IST

**Status: Full backend test suite passed.**

Executed against `backend/BoutiquePOS.Tests/BoutiquePOS.Tests.csproj`:

| Validation | Result |
|---|---:|
| New P0-C recovery tests | 6/6 passed |
| Existing refund and cost-layer regression tests | 28/28 passed |
| Full backend test suite | 378/378 passed |
| Full suite failures | 0 |
| Full suite skipped | 0 |
| Full suite build | Successful |
| Full suite test duration | 34.6 seconds |
| Full suite build duration | 38.3 seconds |

Commands executed:

- `dotnet test .\backend\BoutiquePOS.Tests\BoutiquePOS.Tests.csproj --filter "FullyQualifiedName~C4_P0C_RefundRecoveryTests" --logger "console;verbosity=normal"`
- `dotnet test .\backend\BoutiquePOS.Tests\BoutiquePOS.Tests.csproj --filter "FullyQualifiedName~C4_P0_ReturnRefund_Tests|FullyQualifiedName~SettleRefund_CostLayerTests" --logger "console;verbosity=normal"`
- `dotnet test .\backend\BoutiquePOS.Tests\BoutiquePOS.Tests.csproj --logger "console;verbosity=minimal"`

### Interpretation and limitations

The six new P0-C recovery tests and 28 existing refund-focused tests passed. The complete backend test project also passed with zero failures or skips.

This is execution evidence for the current working tree at the time of the run. It is not an independent maintainer approval, does not prove all browser workflows, and does not resolve the older Unknown refund or establish that the manager-facing Unknown-refund resolution workflow is complete.

**P0-C status: Targeted and full-backend test validation passed; maintainer review and remaining workflow requirements are still pending.**

**C4 status: Not approved for closure. C5 remains blocked.**


## Frontend validation update - 25 November 2026, 14:12 IST

**Status: Frontend tests and production build passed.**

Executed from `frontend/boutiquepos-web`:

| Validation | Result |
|---|---:|
| Vitest test files | 11/11 passed |
| Vitest tests | 79/79 passed |
| TypeScript project check (`tsc -b`) | Passed |
| Vite production build | Successful |
| Build duration | 554 ms |

Commands executed:
- `npm test`
- `npm run build`

### Build warnings

The build completed successfully, but reported:
- Deprecated Vite/plugin configuration options.
- A recommendation to consider `@vitejs/plugin-react-oxc`.
- The main JavaScript bundle is 724.76 kB, above the 500 kB advisory threshold.

These are non-blocking warnings and have not been changed as part of this validation.

**Frontend validation status: Passed, with optimization warnings.**

## Backend validation update - 26 November 2026

**Status: Full backend test suite passed after the P0-C recovery and authorization-test updates.**

Executed against `backend/BoutiquePOS.Tests/BoutiquePOS.Tests.csproj`:

| Validation | Result |
|---|---:|
| Full backend test suite | 397/397 passed |
| Full suite failures | 0 |
| Full suite skipped | 0 |
| Full suite build | Successful |
| Full suite test duration | 31.1 seconds |
| Full suite build duration | 34.9 seconds |
| Focused Cashier manager/owner authorization test | 1/1 passed |

The Cashier authorization test (`Cashier_IsForbidden_FromManagerAndOwnerEndpoints_403`) submits a valid Unknown-refund resolution payload using a Cashier token. It verifies that:

- The API responds with HTTP 403.
- The refund reservation remains in `Unknown` state.
- `ResolvedAt` remains null.
- No `RefundTransaction` is created for the return.

The complete backend test suite was rerun after this test update and passed with zero failures or skipped tests. This 397/397 result supersedes the earlier 378/378 result recorded in the 25 November update.

### P0-C interpretation and limitations

The automated tests provide evidence for seeded recovery and authorization scenarios. The older walkthrough Unknown refund was resolved separately through the application; see P0-C final evidence below.

The manager-facing workflow is in `frontend/boutiquepos-web/src/pages/returns/ReturnDetailPage.tsx`; the earlier search of `frontend/src` looked in the wrong folder. The backend endpoint `POST /api/returns/resolve-refund` exists in `ReturnsController` with the RequireManager policy, which allows the same roles as the UI.

**P0-C status: Backend recovery, authorization and resolution tests pass (398/398). Manager UI located. The older walkthrough Unknown refund was resolved to Failed through the application on 24 Nov 2026. Maintainer acceptance pending.**

**C4 status: Not approved for closure. C5 remains blocked pending formal C4 acceptance.**

## P0-C final evidence (26 Nov 2026, update)

- Full backend suite: 398/398 passed (0 failed, 0 skipped).
- New test `StaleAttempt_SweptToUnknown_ThenManagerResolvesToFailed_NoRefund_AuditRecorded_TerminalState`: Unknown -> Failed persists State, ResolvedAt, ResolvedByUserId and ResolutionReason; creates no RefundTransaction; stages exactly one `RefundReservationResolved` audit entry containing the reason; Failed is terminal (a later Settled attempt is refused with no refund and no extra audit entry).
- `StaleAttempt_SweptToUnknown_ThenManagerResolvesToSettled_RecordsOneRefund` extended: exactly one `RefundReservationResolved` audit entry containing the reason and the RefundTransactionId.
- `SettleRefund_CostLayerTests`: audit assertions for Settled (one entry), Failed (one entry) and rejected non-Unknown attempts (no entry); `ResolveUnknown_ToSettled_PersistsAuditLogRowInPostgres` uses the real `AuditLogService` and reads the `RefundReservationResolved` row back from PostgreSQL (EntityType, UserId, reason).
- Test harness: `BuildPipelineMediator` accepts an optional `TestAuditLogService` so tests can inspect staged audit entries; existing callers unchanged.
- Manager UI: `frontend/boutiquepos-web/src/pages/returns/ReturnDetailPage.tsx` (Verified outcome Settled/Failed, mandatory reason max 500, refund method, fixed amount, mandatory UPI reference). Visible to StoreManager, BoutiqueOwner, SuperAdmin; backend `RequireManager` policy (Program.cs) allows the same roles. The earlier "UI missing" finding came from searching the wrong folder (`frontend/src`).
- Backend enforcement (ResolveUnknownRefund_Validator/Handler): reason required (1-500), UPI reference required for UPI, amount must equal ReservedAmount, only Unknown reservations can transition (rowsAffected == 1), Settled is atomic with RecordRefund.
- Walkthrough reservation `48cc3cc8-bd1d-4323-be2f-13ddee2e4282` (INR 418.95, return `7f62e2c7-4bff-8857-ea27d554e6f2`, demo data, no physical cash): resolved to Failed through the application on 24 Nov 2026 16:23 by Walkthrough Owner (`owner@c4walkthrough.test`), confirmed by the operator (Aliya Rasheed). No audit row exists because the resolution audit action was added on 26 Nov 2026. The return remains Pending as a demo artifact; no customer is owed money.
- No Unknown reservations remain for the walkthrough tenant (`bce8e81c-ca7c-46b1-b145-6434437e5c42`).
- Observation: approx. 150 Unknown reservations in `boutiquepos_c1` belong to per-test random tenants created by the PostgreSQL test suite, which shares the application database. Not visible to real tenants; recommended cleanup item (separate test database or test teardown).
- Earlier dated entries in this file and in C4_EVIDENCE_INDEX.md and C4_MANUAL_UI_WALKTHROUGH.md stating that the older Unknown refund remains unresolved, or that the UI was not found in `frontend/src`, are historical and superseded by this section.
