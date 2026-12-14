# C1 VAL-CORE-07 and VAL-SEC-01 Direct API Validation Evidence

Date: 2026-10-30
Environment: Windows 11, .NET 8.0.426, API running on http://localhost:5210 against boutiquepos_c1
Source: branch `phase-c1-transaction-core`

---

## 1. VAL-SEC-01: Cross-Tenant Isolation and Header Enforcement

### Synthetic Fixtures
- Tenant A: `c1-test-a-27eaad` (Id: `b8fa210a-4c13-47e1-8521-c2ecdedc27dd`)
- Tenant B: `c1-test-b-27eaad` (Id: `f4596634-7324-4e88-bd27-15fcdd7fa675`)
- Both acquired valid JWT tokens via `/api/auth/register`.

### Live Executions and Results

| # | Action | Headers | Expected | Observed Status | Response Body |
|---|---|---|---|---|---|
| 1 | `GET /api/products` | None (Anonymous) | 401 Unauthorized | 401 | `{"error":"Authentication required."}` |
| 2 | `GET /api/products` | `Bearer TokenA` (no header) | 200 OK | 200 | `[]` (resolved from token `tenantId` claim) |
| 3 | `GET /api/products` | `Bearer TokenA`, `X-Tenant-Slug: c1-test-a-27eaad` | 200 OK | 200 | `[]` |
| 4 | `GET /api/products` | `Bearer TokenA`, `X-Tenant-Slug: c1-test-b-27eaad` | 403 Forbidden | 403 | `{"error":"X-Tenant-Slug header does not match the authenticated token."}` |
| 5 | `GET /api/products` | `Bearer TokenB`, `X-Tenant-Slug: c1-test-b-27eaad` | 200 OK | 200 | `[]` |
| 6 | `GET /api/products` | `Bearer TokenB`, `X-Tenant-Slug: c1-test-a-27eaad` | 403 Forbidden | 403 | `{"error":"X-Tenant-Slug header does not match the authenticated token."}` |
| 7 | `POST /api/categories` | `Bearer TokenA` | 201/200 Created | 200 | Category created: `id=45009201-3882-4718-8063-9b9f28d03a3d` |
| 8 | `GET /api/categories/{CatA_Id}` | `Bearer TokenB` | 404 Not Found | 404 | Tenant B cannot read Tenant A record by ID |
| 9 | `GET /api/categories` | `Bearer TokenB` | 200 OK | 200 | `[]` (0 items; Tenant A category excluded by query filter) |

---

## 2. VAL-CORE-07: Malformed Input Rejection and Boundary Testing

Direct POST requests sent to authenticated endpoints (`/api/sales` and `/api/auth/register`) to verify server-side validation integrity:

| # | Scenario | Payload | Expected | Observed Status | Observed Response |
|---|---|---|---|---|---|
| 1 | Register password < 6 chars | `{"Password":"123", ...}` | 400 Bad Request | 400 | `{"error":"One or more validation failures occurred.","errors":{"Password":["Password must be at least 6 characters."]}}` |
| 2 | Register invalid email | `{"Email":"notanemail", ...}` | 400 Bad Request | 400 | `{"error":"One or more validation failures occurred.","errors":{"Email":["Valid email is required."]}}` |
| 3 | Sale empty line items | `{"Items":[], "Payments":[...]}` | 400 Bad Request | 400 | `{"error":"One or more validation failures occurred.","errors":{"Items":["At least one item is required."]}}` |
| 4 | Sale zero quantity | `{"Quantity": 0}` | 400 Bad Request | 400 | `{"error":"One or more validation failures occurred.","errors":{"Items[0].Quantity":["Quantity must be greater than zero."]}}` |
| 5 | Sale negative quantity | `{"Quantity": -5}` | 400 Bad Request | 400 | `{"error":"One or more validation failures occurred.","errors":{"Items[0].Quantity":["Quantity must be greater than zero."]}}` |
| 6 | Sale non-existent variant | Random GUID | 400 Bad Request | 400 | `{"error":"Product variant <id> not found or inactive."}` |
| 7 | Sale malformed JSON | `{ invalid json` | 400 Bad Request | 400 | RFC 9110 compliant model error; no unhandled exception |
| 8 | Sale invalid enum value | `{"PaymentMode": 999}` | 400 Bad Request | 400 | Rejected at model/handler level before transaction |

### Observation
All malformed and boundary inputs were rejected authoritatively with HTTP 400 and structured validation details. No server crash (500), partial state mutation, or internal stack trace leakage occurred.
