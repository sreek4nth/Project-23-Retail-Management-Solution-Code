# C1 DEF-01 Runtime Evidence

Date: 2026-10-23
Source: branch phase-c1-transaction-core, code commit 9ad4db2 (docs commits on top)
Environment: Windows 11, .NET 8.0.426, PostgreSQL 16 (native), API on http://localhost:5210
Database: boutiquepos_c1 (fresh, 12 migrations applied, synthetic data only)
Connection: set through the ConnectionStrings__DefaultConnection environment variable. No config file was changed.

## Fixtures

- Tenant A: slug test-a, id 71dd458c-a047-499f-9e87-24d2c44fc67f
- Tenant B: slug test-b, id 34f60307-947a-44c2-b8d1-f2716b208a92
- Both created through POST /api/tenants/signup. Each has one BoutiqueOwner user.
- One brand "Brand B Only" created in tenant B (id a8926efa-62ea-4906-8685-dcd883e8cd3e).

## Results (direct observation, PowerShell)

| # | Action | Expected | Observed |
|---|---|---|---|
| 1 | POST /api/auth/login as tenant A owner | success with token | success, token field present |
| 2 | GET /api/brands with A token | 200 | 200, [] |
| 3 | GET /api/brands with no token | 401 | 401 |
| 4 | GET /api/brands with A token and X-Tenant-Slug: test-b | 403 | 403 |
| 5 | GET /api/brands with A token, after B created a brand | 200, [] | 200, [] |
| 6 | GET /api/brands/{B brand id} with A token | 404 | 404 |

## What this shows

- Login still works with the tenant query filter (the .IgnoreQueryFilters() fix).
- Unauthenticated requests are refused.
- A token for tenant A cannot be redirected to tenant B with a header.
- Tenant A cannot list or fetch tenant B's data through the Brands endpoints.

## Limits

- Only the Brands read endpoints were exercised. Write paths and other controllers are not covered here.
- No DB row readback was captured in this run.
- Wrong-role denial (VAL-SEC-02) is not covered.
- Responses were read from the console. No log files were saved.
- Unit tests (4 of 4) are separate and from the earlier session.