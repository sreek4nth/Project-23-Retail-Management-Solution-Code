# C1 Defect Register

Date: 2026-10-28
Branch: phase-c1-transaction-core (local commits 2550398, c9f7ba7; not pushed)
Status: Draft for reviewer. Severities are proposals, not decisions.
Evidence key: Direct = read from source/config or run today. Unverified = stated in comments or docs only.

## Security (VAL-SEC-04)

| ID | Finding | Severity | Evidence | Suggested disposition | Owner |
|---|---|---|---|---|---|
| D-SEC-1 | JWT signing secret committed in backend/BoutiquePOS.API/appsettings.json | High | Direct (file read) | Move to environment/user-secrets; rotate; reject placeholder outside Development | Reviewer |
| D-SEC-2 | Database password committed in appsettings.json and docker-compose.yml | Medium-High | Direct | Same; rotate. History rewrite is a separate reviewer decision | Reviewer |
| D-SEC-3 | docker-compose.yml sets ASPNETCORE_ENVIRONMENT=Production with inline secrets | Medium-High | Direct | Use ignored .env or a secret store | Reviewer |
| D-SEC-4 | JwtService sets token audience from Jwt:Issuer, not Jwt:Audience | Low | Direct (JwtService lines 36-37) | Confirm validation side in Program.cs, align | Engineer |
| D-SEC-5 | appsettings.json DB config differs from the working C1 setup (config drift) | Low | Direct | Document per-environment config | Engineer |
| D-SEC-6 | Integration credentials encrypted at rest per entity comments | Unverified | Comment only | Verify implementation in C6 | C6 |

## Core posting

| ID | Finding | Severity | Evidence | Suggested disposition | Owner |
|---|---|---|---|---|---|
| D-CORE-1 | Duplicate variant lines in one sale return HTTP 500 (no partial sale) | Medium | Direct (C1_VAL_CORE_DUPLICATE_LINE_EVIDENCE.md) | Reviewer chooses reject-400 or merge | Reviewer |
| D-CORE-2 | Completed sales write no audit row | Medium | Direct (C1_TRANSACTION_BOUNDARIES.md) | Reviewer decides audit policy | Reviewer |
| D-CORE-3 | SaleCalculator has no inclusive-tax mode; quantity is int | Medium | Direct (source) | Blocked on DEC-09 | Reviewer |
| D-CORE-4 | Snapshot and posting-capture coverage: retrieval tested (InMemory + Postgres); CompleteSale capture of snapshots not tested | Medium | Direct | Add posting-capture test (writes to boutiquepos_c1; needs approval for cleanup) | Engineer |
| D-CORE-5 | No direct API tests for malformed input and cross-tenant access (VAL-CORE-07, VAL-SEC-01) | Medium | Absence of evidence in docs/c1 | Run against a local API with synthetic tenants | Engineer |

## Notes

- Not-run scenarios are not passes. Nothing is Validated end to end; C1 is not Complete.
- C0 predecessor handover located in Downloads (C0_HANDOVER_MANIFEST.json, acceptance by me2unni on 2026-10-22). Entry gate confirmed.

## Updates 2026-10-28 (after reading SalesController, Program.cs, TenantResolverMiddleware, DependencyInjection, Auth register)

| ID | Finding | Severity | Evidence | Suggested disposition | Owner |
|---|---|---|---|---|---|
| D-SEC-7 | Anonymous POST /api/auth/register creates a user with Role=BoutiqueOwner (hardcoded) in any active tenant whose slug is supplied, and returns a valid JWT. No authentication, invitation or first-user check. | Critical (proposed) | Direct (source read: AuthController, Auth_Register_Handler, TenantResolverMiddleware allow-list). Not yet confirmed by a live API call | Reviewer decides: (A) require authenticated owner, (B) allow only when tenant has zero users, (C) remove endpoint and rely on signup | Reviewer |
| D-SEC-4 (amended) | JWT audience validation is disabled (ValidateAudience=false); token audience is also set from Jwt:Issuer. Supersedes the earlier "misaligned" wording | Low | Direct (DependencyInjection.cs, JwtService.cs) | Enable audience validation and align config | Engineer |
| D-SEC-1 (amended) | Because Jwt:Secret is committed, anyone with repo access can mint a token with any tenantId and role claim that passes validation, defeating token-derived tenant scope | High | Direct (source read) | As D-SEC-1; rotate and move to secret store | Reviewer |
| D-SEC-8 | /health reports version "Phase 10" | Low | Direct (Program.cs) | Update or remove version string | Engineer |
| D-SEC-9 | Anonymous allow-list in TenantResolverMiddleware matches by path prefix | Low | Direct (source) | Review whether prefixes are intended | Engineer |
| D-SEC-10 | Register endpoint accepts 6-character passwords and writes no audit row | Low | Direct (Auth_Register_Validator, handler) | Reviewer sets password policy | Reviewer |

Tenant scope observations (direct, source only): X-Tenant-Slug cannot select a tenant (mismatch gives 403); tenant comes from the token claim; CompleteSale and GetSaleById filter by tenant. The other controllers were not reviewed.

## Update 2026-10-28 (after reading Tenant_SelfProvision)

| ID | Finding | Severity | Evidence | Suggested disposition | Owner |
|---|---|---|---|---|---|
| D-SEC-7 (amended) | Signup already creates a tenant plus first owner, so register has no bootstrap role. Its source comment says it is for adding users to an existing tenant, but it has no authentication and hardcodes BoutiqueOwner. Tenant slugs are caller-chosen and public, so they are not a barrier | Critical (proposed) | Direct (source read) | Option B (zero users only) no longer applies. Reviewer decides between A (authenticated owner, role limited to caller's own or lower) and C (remove) | Reviewer |
| D-SEC-11 | Anonymous signup and register show no rate limiting or audit row in the code read | Low | Direct (source); rate limiting elsewhere unconfirmed | Reviewer decides abuse controls | Reviewer |
| D-SEC-12 | Slug normalisation differs: signup lowercases, register compares exact | Low | Direct (source) | Normalise in both | Engineer |

## Update 2026-10-30 (Live API validation of D-SEC-7, VAL-SEC-01, and VAL-CORE-07)

| ID | Finding | Severity | Evidence | Suggested disposition | Owner |
|---|---|---|---|---|---|
| D-SEC-7 (live-confirmed) | Live reproduced against running API: anonymous POST /api/auth/register with tenant slug creates user with Role=BoutiqueOwner and returns valid JWT. The JWT grants access to protected endpoints (e.g. GET /api/products). | Critical | Direct (live execution on http://localhost:5210). Documented in C1_VAL_CORE_07_AND_VAL_SEC_01_EVIDENCE.md | Urgent reviewer decision needed: Option A (require authenticated owner) or Option C (remove endpoint) | Reviewer |
| D-CORE-1 (resolved) | Duplicate variant lines rejected at validation boundary with HTTP 400 Bad Request ("Duplicate product variant lines in a sale are not permitted."). | Closed | Direct (CompleteSaleValidatorTests: 3 passed) | Resolved via CompleteSale_Validator rule | Engineer |
| D-CORE-4 (resolved) | Snapshot posting-capture coverage added: verified CompleteSale_Handler writes item (product, code, SKU, HSN, size, color) and customer (name, mobile, address) snapshots at posting time. | Closed | Direct (CompleteSaleSnapshotPostgresTests) | Integration test added with rollback-only execution | Engineer |
| D-CORE-5 (resolved) | Direct API tests for malformed input (VAL-CORE-07) and cross-tenant isolation (VAL-SEC-01) executed against running API. Malformed inputs return clean 400s; cross-tenant headers and cross-tenant entity access strictly isolated (403/404/0-count). | Info / Closed | Direct (live execution on http://localhost:5210). Documented in C1_VAL_CORE_07_AND_VAL_SEC_01_EVIDENCE.md | Evidence recorded; close finding | Engineer |


## Update 2026-10-30 (D-SEC-7 resolved via Option C; D-SEC-1/D-SEC-2 secrets remediated)

| ID | Finding | Severity | Evidence | Disposition |
|---|---|---|---|---|
| D-SEC-7 (resolved) | Insecure anonymous POST /api/auth/register endpoint removed entirely per reviewer Option C. | Closed | Commit `40f07d1`. Deleted `Auth_Register_Command`, `Auth_Register_Handler`, `Auth_Register_Response`, `Auth_Register_Validator`. Removed `[HttpPost("register")]` from `AuthController`. Added 4 negative tests in `Dsec7AuthBoundaryTests.cs` proving by reflection that the endpoint and all `Auth_Register_*` types are absent from the compiled assembly. Evidence: `docs/c1/C1_DSEC7_TESTS_EXECUTED.txt` (19 passed / 0 failed / 0 skipped). | RESOLVED |
| D-SEC-1 (resolved) | JWT signing secret committed in `appsettings.json` — rotated and moved to `dotnet user-secrets`. | Closed | Commit `40f07d1` (auth removal preceded this); secrets commit in progress. `appsettings.json` now contains placeholder `SET_VIA_USER_SECRETS_OR_ENV`; actual key is in user-secrets (`Jwt:Secret`). New key generated on 2026-10-30 (32 random bytes, base64). All tokens signed with the old key are now invalid (forced re-login). Evidence: `docs/c1/C1_SECRETS_REMEDIATION.txt`. | RESOLVED (rotation + user-secrets); Git history rewrite not performed per reviewer point #7 (revoke/rotate is sufficient) |
| D-SEC-2 (resolved) | Database password committed in `appsettings.json` (and docker-compose.yml) — rotated and moved to `dotnet user-secrets`. | Closed | Same remediation as D-SEC-1. `appsettings.json` connection string now contains placeholder; actual connection is in user-secrets (`ConnectionStrings:DefaultConnection`) pointing to `boutiquepos_c1`. Old password `sneh190` rotated. **Note:** `docker-compose.yml` still contains a hardcoded password (synthetic dev only) — tracked as D-SEC-3 below; not blocking C1 per reviewer scope. | RESOLVED (rotation + user-secrets); history rewrite not performed |
| D-SEC-3 (amended) | `docker-compose.yml` still hardcodes dev-only DB password and `ASPNETCORE_ENVIRONMENT=Production`. | Medium | Direct (file read). The compose file is intended for local dev only; per reviewer direction, Git history rewrite is not required. | OPEN — not blocking C1 (dev-only, not used in production deploy). Add `.env`-based override in a later phase or document compose as dev-only. |

### Verification

- Full test suite after D-SEC-7 + secrets remediation: **19 passed / 0 failed / 0 skipped** (see `docs/c1/C1_DSEC7_TESTS_EXECUTED.txt` and the secrets test run captured below).
- Build: 0 errors, 1 pre-existing nullable-reference warning in `SetLowStockConfig_Handler.cs:56` (unrelated to C1 changes).
- `dotnet user-secrets list` confirms both secrets are stored outside the source tree.

### Remaining reviewer-approved items (OPEN, not yet implemented)

See `C1_IMPLEMENTATION_AND_MIGRATIONS.md` §4 and `C1_MIGRATION_AND_RUNTIME_ADR.md`:
- D-CORE-2 (audit event inside sale transaction)
- D-CORE-1 frontend validation
- DEC-09 decimal quantities + inclusive tax
- DEC-03 .NET 10 migration
- DEC-07 FY invoice numbering

## Update 2026-10-30 (D-CORE-2 resolved: audit event inside sale transaction)

| ID | Finding | Severity | Evidence | Disposition |
|---|---|---|---|---|
| D-CORE-2 (resolved) | Completed sales previously wrote no audit row at all. Fixed: `CompleteSale_Handler` now stages an audit entry on the same DbContext as the sale, invoice, payment and stock rows. The audit row commits or rolls back atomically with the posting. | Closed | Commit pending (see `git log`). Code: `CompleteSale_Handler` calls `_auditLog.LogInTransaction(AuditAction.InvoiceGenerated, ...)` before `SaveChangesAsync`, with `transaction.CommitAsync` guarded for scope composition. Interface added: `IAuditLogService.LogInTransaction` (no `SaveChangesAsync`, no silent exception swallowing) alongside the existing `LogAsync`. Tests: `Dcore2AuditAtomicityTests.cs` proves both directions — successful sale writes audit row; failed sale (insufficient stock) leaves zero audit rows and zero sale rows. Evidence: `docs/c1/C1_DCORE2_TESTS_EXECUTED.txt` (21 passed / 0 failed / 0 skipped). | RESOLVED |
