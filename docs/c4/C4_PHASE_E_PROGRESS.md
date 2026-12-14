# Phase E Progress - Shifts, Cash Close, Business Day, Variance, Reopen

Status: IN PROGRESS (7 of ~13 slices done)
Branch: phase-c4-costing
HEAD at handoff: d951d03
Last updated: 2026-11-16

## 1. Scope

Phase E adds the cash-drawer and business-day layer to BoutiquePOS:
- Per-(tenant, store, cashier) shifts with open/close lifecycle
- Manual cash movements (paid-in / paid-out) with reasons
- Versioned shift closes (reopen = new version, never edit)
- Per-tenant shop configuration (cutoff time, timezone, variance thresholds)
- Business day resolver (04:00 IST default cutoff, per-shop configurable)
- Daily reconciliation across 20 line types

ADR: docs/c4/C4_ADR_005_Shifts_CashClose_BusinessDay.md (513 lines, approved)

## 2. Commits this phase (on top of Phase D 708819c)

| Commit  | Description |
|---------|-------------|
| 5421229 | ADR 005 - shifts, cash close, business day, variance, reopen |
| 40926f1 | Phase E enums + ShopConfiguration entity |
| f0a620e | ADR 005 amendment - align audit fields with BaseEntity |
| d7e29b2 | Shift entity |
| 7b31dc1 | CashMovement + ShiftClose entities |
| 5e21b8e | Wire Phase E entities into DbContext with EF configurations |
| fa79b9f | Phase E migration (4 tables) - applied to boutiquepos_c1 |
| d951d03 | HEAD - BusinessDayResolver helper + 7 tests |

## 3. State at handoff

| Property    | Value |
|-------------|-------|
| Branch      | phase-c4-costing |
| HEAD        | d951d03 |
| Working tree| clean |
| Tests       | 201/201 passing (was 194 at Phase D close) |
| Database    | boutiquepos_c1 - 4 new tables live |
| Build       | 0 errors, ~11 pre-existing warnings |

## 4. Files created this phase

Docs:
- docs/c4/C4_ADR_005_Shifts_CashClose_BusinessDay.md

Enums (backend/BoutiquePOS.Domain/Enums/):
- ShiftStatus.cs (Open, Closed)
- CashMovementType.cs (PaidIn, PaidOut)
- CashMovementReason.cs (6 values)
- ApprovalPurpose.cs - appended 2 values (ShiftReopen, CashVarianceException), now 13

Entities (backend/BoutiquePOS.Domain/Entities/Shifts/):
- ShopConfiguration.cs
- Shift.cs
- CashMovement.cs
- ShiftClose.cs

EF Configurations (backend/BoutiquePOS.Infrastructure/Persistence/Configurations/Shifts/):
- ShopConfigurationConfiguration.cs (unique index per tenant)
- ShiftConfiguration.cs (partial unique open-per-cashier index, 4 FKs)
- CashMovementConfiguration.cs (2 check constraints, 2 FKs, 2 indexes)
- ShiftCloseConfiguration.cs (self-FK, check constraint, 3 FKs, 2 indexes)

DbContext edits:
- IAppDbContext.cs - +4 DbSets + using
- BoutiqueDbContext.cs - +4 DbSets + 2 usings + 4 ApplyConfiguration registrations

Migration (backend/BoutiquePOS.Infrastructure/Migrations/):
- 20261116061714_PhaseE_ShiftsCashCloseBusinessDay.cs

Domain helper (backend/BoutiquePOS.Domain/Common/):
- BusinessDayResolver.cs (60 lines)

Tests (backend/BoutiquePOS.Tests/):
- BusinessDayResolver_Tests.cs (7 tests, 97 lines)

## 5. Database tables (boutiquepos_c1)

| Table                | Purpose                              | Notable constraints |
|----------------------|--------------------------------------|---------------------|
| shifts               | Cashier shift lifecycle              | Partial unique uq_shifts_open_per_cashier WHERE "Status" = 0 |
| shop_configurations  | Per-tenant cutoff/timezone/variance  | Unique index on TenantId |
| cash_movements       | Manual paid-in/paid-out              | 2 check constraints (positive amount, reason detail) |
| shift_closes         | Versioned close records              | Self-FK SupersedesCloseId, check Variance = CountedCash - ExpectedCash |

## 6. Decisions locked (ADR 005, approved)

- D1: shift-per-(tenant, store, cashier)
- D2: business date stamped at open + per movement, never retroactive
- D3: store-credit redemption = liability movement, not cash tender
- D4: old-dues collection = today's cash, distinct line
- D5: cutoff 04:00 IST default, per-shop configurable
- D6: variance recorded, never cleared; INR 100 cashier / above manager token
- D7: reopen = versioned close, not edit
- D8: manual movements only; sale/refund/collection/supplier cash derived
- D9: new ShopConfiguration entity following GstConfiguration pattern
- D10: handlers follow existing Xxx_Handler.cs conventions

## 7. Known inherited issues (not Phase E's job)

- NU1903 - Microsoft.OpenApi 2.3.0 high-severity vulnerability (pre-existing)
- EF Core warning 10622 - Supplier/SupplierContact query filter (Phase C)
- CS0108 - CreditLimitsController.Request hides inherited member (Phase D)
- xUnit2010 - one Phase D-era test uses Assert.True for string equality

## 8. ADR 005 amendments

- f0a620e - corrected 3.1: BaseEntity has Id/CreatedAt/UpdatedAt only (no
  CreatedByUserId/UpdatedByUserId); TenantId from TenantAwareEntity
- Still pending (minor, one line each): 1.6 says "Two new enums ..." - actual
  is 3 enums (no Direction, no ShiftCloseStatus; D7/D8 do not need them)

## 9. Tooling lessons confirmed this phase

- One file per command; verify line count + non-ASCII + Select-String target
- Whole-file WriteAllText with single-quoted here-string for new files
- String.Replace with exact-literal match-count guard (if count -eq N)
- En-dash/em-dash/arrow cause non-ASCII failures - use ASCII -> and -
- DateOnly compiles clean on net10.0 - no HasConversion needed
- HasFilter("\"Status\" = 0") produces correct PG partial index
- ToTable("x", t => t.HasCheckConstraint(...)) produces inline check constraints
- using Xunit; is required in test files (no implicit global using)
- Check the .Up() only, not the whole migration - .Down() DropTable is normal
- psql not on PATH - use dotnet ef migrations list as verification fallback
- [System.IO.File]::ReadAllLines($path).Count for accurate line counts
- PowerShell $matches is automatic - use a different name for match arrays
- dotnet test --no-build runs the STALE DLL - build first after source changes

## 10. Remaining work (6 of ~13 slices)

- 7h  ShopConfig Get + Setup handlers + controller + validators + ~6 tests
- 7i  Shift lifecycle: Open/RecordCashMovement/Close/Reopen (4 handlers) + ~23 tests
- 7j  RequestShiftReopenToken + RequestCashVarianceToken + ~6 tests
- 7k  GetShift + ListShifts + ~6 tests
- 7l  DailyReconciliationService (20 line types) + GetDailyReconciliation + ~10 tests
- 7m  Controllers final wiring + end-to-end integration tests
- 7n  Phase E closure doc + final verification

## 11. Resume

Open a fresh chat and paste the Phase E opener (see separate file or Part 2 of
the session handoff). Baseline: d951d03, clean tree, 201/201 tests. Resume at 7h.

C4 overall: A, B, C, D complete; E in progress (~55-60% of C4 done). F, G, H
blocked on E.