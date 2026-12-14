# C1 Source and Environment

Phase: Conversion Phase C1 (Trusted Financial and Security Core)
Date: 2026-10-30
Branch: `phase-c1-transaction-core`
Commit: `727205b` (records state at time of writing; see git log for subsequent commits)
Predecessor: Conversion Phase C0 (accepted 2026-10-22; handover verified in `Downloads`)

This document records the exact source state, environment, tooling, and database configurations used during Phase C1 execution. No secret or private credential values appear in this file.

---

## 1. Source Identity and Provenance

| Item | Value |
|---|---|
| Branch | `phase-c1-transaction-core` |
| Base commit | Inherited from C0 baseline (`BoutiquePOS-main.zip` SHA-256 `458AB691E3E99D1A4816731AF80781BFDAC3AD676A0B8E4E6B69795404A10064`) |
| Head commit | `727205b` (`fix(c1): handlers participate in caller-owned transaction (VAL-CORE-01 evidence)`) |
| Working tree | `C:\Users\aliya\Documents\C0work\BoutiquePOS-main` |
| Predecessor gate | C0 handover verified from `C0_HANDOVER_MANIFEST.json` (accepted by reviewer on 2026-10-22). Entry gate satisfied. |
| Working state | See git log — commits after `727205b` record subsequent C1 work |

---

## 2. Environment and Toolchain

| Component | Version / Specification | Notes |
|---|---|---|
| Operating System | Windows 11 Home Single Language | x64 build |
| Shell | Windows PowerShell 5.1 & PowerShell 7 | Script execution and CLI automation |
| .NET SDK | 8.0.426 | Currently `net8.0`. Migration to .NET 10 pending (DEC-03, see `C1_MIGRATION_AND_RUNTIME_ADR.md`). |
| dotnet-ef CLI | 8.0.32 | Database migration management |
| Node.js | v24.18.1 | Frontend runtime |
| npm | 11.16.0 | Package manager |
| PostgreSQL | 16.15 (native Windows service `postgresql-x64-16`) | Port 5432, SCRAM-SHA-256 authentication |
| Test Runner | VSTest 17.11.1 / xUnit 2.9.0 | Automated unit & integration testing |
| Repomix | 1.18.1 (npx) | Source code packaging for handover |

---

## 3. Database Layout and Migrations

All Phase C1 validation and execution run against an isolated synthetic database:
- **Database Name:** `boutiquepos_c1` (dedicated synthetic database, completely separate from legacy `boutiquepos` and `boutiquepos_c0`).
- **Initial Migrations:** Inherited 12 baseline migrations (`20260613171728_InitialCreate` through `20260704200124_Phase10_CommerceIntegrations`).
- **New C1 Schema Migrations Added (2):**
  1. `20261026095523_C1_PostedOperations`: Added `posted_operations` table (`TenantId`, `OperationKey`, `OperationType`, `RequestFingerprint`, `ResponseJson`, timestamps) with a unique composite index `[TenantId, OperationKey]` to guarantee idempotency.
  2. `20261026103814_C1_SaleSnapshots`: Added immutable snapshot columns to `sale_items` (`ProductNameSnapshot`, `ProductCodeSnapshot`, `SkuSnapshot`, `HsnCodeSnapshot`, `SizeSnapshot`, `ColorSnapshot`) and `invoices` (`SnapshotCapturedAt`, `CustomerNameSnapshot`, `CustomerMobileSnapshot`, `CustomerAddressSnapshot`).
- **Total Migrations in History:** 14 applied migrations verified in `__EFMigrationsHistory`.

---

## 4. Backend Source Projects

The solution `backend\BoutiquePOS.sln` consists of five projects:
1. `BoutiquePOS.Domain`: Enterprise entities, domain enums, base entities, and interfaces.
2. `BoutiquePOS.Application`: CQRS commands, queries, MediatR handlers, and FluentValidation validators.
3. `BoutiquePOS.Infrastructure`: EF Core PostgreSQL persistence, `BoutiqueDbContext`, multi-tenancy middleware, migrations, and BCrypt hasher.
4. `BoutiquePOS.API`: ASP.NET Core Web API controllers, Swagger UI, authentication pipelines, and health endpoints.
5. `BoutiquePOS.Tests` (Added in C1): 15 tests total.
   - 12 InMemory unit/regression tests
   - 3 PostgreSQL integration tests, executed explicitly against
     `boutiquepos_c1` on 2026-10-30
   - Result: **15 passed / 0 failed / 0 skipped**
   - Evidence: `docs/c1/C1_POSTGRES_TESTS_EXECUTED.txt`

---

## 5. Runtime Configuration (Safe Names, No Secrets)

- **API Base URL:** `http://localhost:5210`
- **UI Base URL:** `http://localhost:5173`
- **Tenant Context Header:** `X-Tenant-Slug` (strictly validated against JWT claim in `TenantResolverMiddleware`)
- **Idempotency Header:** `Idempotency-Key` (validated in `CompleteSale_Validator`: 8–64 alphanumeric characters)
- **Secrets status (OPEN defect):** `backend/BoutiquePOS.API/appsettings.json`
  currently contains a committed DB password and JWT signing key
  (D-SEC-1/D-SEC-2). Per reviewer direction (point #7), remediation is:
  replace with placeholders, move to `dotnet user-secrets`, rotate exposed
  credentials, document in `C1_DEFECT_REGISTER.md`. Git history rewrite not
  required; rotate/revoke is sufficient. This entry will be updated to
  "Resolved" once remediation is committed.