# Architecture and engineering gaps

Section D of the maintainer decision, including the senior review of 10 Dec 2026. No restructuring is authorised in C4.

Entries: 5. Authoritative register: `GAP_REGISTER.csv` (same IDs).

## ARCH-01 - Domain references EF Core via IAppDbContext

- **Status:** Future architectural improvement  |  **Severity:** Medium  |  **Priority:** P3  |  **Scope:** Additional product evolution
- **Description:** BoutiquePOS.Domain has a Microsoft.EntityFrameworkCore package reference solely for Domain/Interfaces/IAppDbContext.cs (DbSet types).
- **Affected functionality:** Layering
- **Source:** Senior review 10 Dec 2026  |  **Requirement/ADR:** Clean Architecture dependency rule
- **Impact:** business - None at runtime.; technical - Domain not framework-independent.
- **Evidence:** BoutiquePOS.Domain.csproj; IAppDbContext.cs
- **Workaround / restriction:** None needed.
- **Recommended correction:** Move IAppDbContext to Application; remove EF Core from Domain.
- **Owner / disposition:** Maintainer / senior - Record for future architecture assessment (maintainer 10 Dec 2026). Not authorised in C4.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future architecture cycle

## ARCH-02 - Controllers query IAppDbContext directly

- **Status:** Future architectural improvement  |  **Severity:** Low  |  **Priority:** P3  |  **Scope:** Additional product evolution
- **Description:** DraftsController.GetMyDrafts and DashboardController query IAppDbContext instead of sending a Query to a handler.
- **Affected functionality:** Drafts, Dashboard
- **Source:** Senior review 10 Dec 2026  |  **Requirement/ADR:** Thin-controller convention
- **Impact:** business - None at runtime.; technical - Data access in the API layer.
- **Evidence:** DraftsController.cs; DashboardController.cs
- **Workaround / restriction:** None needed.
- **Recommended correction:** GetMyDrafts_Query/Handler and dashboard query handler.
- **Owner / disposition:** Maintainer / senior - Record for future assessment (maintainer 10 Dec 2026). Not authorised in C4.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future architecture cycle

## ARCH-03 - Application handlers use EF Core operations extensively

- **Status:** Future architectural improvement  |  **Severity:** Low  |  **Priority:** P4  |  **Scope:** Additional product evolution
- **Description:** About 150 Application files use EF Core methods (Include, ToListAsync, FromSqlRaw FOR UPDATE, ExecuteSql, ExecuteUpdate).
- **Affected functionality:** All handlers
- **Source:** Senior review 10 Dec 2026  |  **Requirement/ADR:** Clean Architecture
- **Impact:** business - None at runtime.; technical - Application coupled to EF Core; row locks and bulk updates rely on it.
- **Evidence:** grep Microsoft.EntityFrameworkCore in BoutiquePOS.Application
- **Workaround / restriction:** Accepted pragmatic pattern.
- **Recommended correction:** Assess targeted abstraction; avoid wholesale repository layer.
- **Owner / disposition:** Maintainer / senior - Record coupling and implications (maintainer 10 Dec 2026). No restructuring in C4.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future architecture cycle

## G-16 - Tests and dev tenants share one database

- **Status:** Accepted known limitation  |  **Severity:** Low  |  **Priority:** P3  |  **Scope:** Additional product evolution
- **Description:** Automated PostgreSQL tests create tenants in the same development database as walkthrough tenants (invoice numbers repeat across tenants in ad-hoc queries).
- **Affected functionality:** Test environment
- **Source:** 26 Nov / Step 0  |  **Requirement/ADR:** Test isolation
- **Impact:** business - Ad-hoc queries must filter by tenant.; technical - Test data accumulates in dev DB.
- **Evidence:** Run log B.4, D.4 notes
- **Workaround / restriction:** Always filter by TenantId.
- **Recommended correction:** Dedicated test database / per-run schema.
- **Owner / disposition:** Maintainer - Carry forward (maintainer 10 Dec 2026).
- **Deployment applicability:** Development  |  **Future phase / gate:** Engineering infrastructure

## G-17 - Frontend install needs --legacy-peer-deps

- **Status:** Accepted known limitation  |  **Severity:** Low  |  **Priority:** P3  |  **Scope:** Original scope
- **Description:** Vite and @vitejs/plugin-react peer-dependency mismatch; installation requires npm ci --legacy-peer-deps.
- **Affected functionality:** Frontend build
- **Source:** Step 0.6 (09 Dec 2026)  |  **Requirement/ADR:** Reproducible build
- **Impact:** business - Install reproducibility.; technical - Dependency alignment.
- **Evidence:** Run log Part 0
- **Workaround / restriction:** npm ci --legacy-peer-deps.
- **Recommended correction:** Align plugin and Vite versions.
- **Owner / disposition:** Maintainer - Carry forward (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Dependency qualification
