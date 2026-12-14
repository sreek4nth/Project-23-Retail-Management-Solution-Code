# C1 Validation: idempotency (ADR-002, proposed) evidence

Date: 2026-10-26. Code: commit e167050 (schema in 12d6e92). Database: boutiquepos_c1, synthetic tenant test-d, API on localhost:5210. ADR-002 is still PROPOSED. Retention (30 days) and key format (8 to 64 characters: letters, digits, hyphen, underscore) are defaults chosen to proceed, not reviewer decisions.

## Design as implemented

- The client may send the header Idempotency-Key. Without it, sales behave exactly as before.
- Inside the posting transaction the handler inserts a posted_operations row (INSERT ... ON CONFLICT (TenantId, OperationKey) DO NOTHING). One row inserted means this request owns the key.
- No row inserted means the key was already committed (a concurrent request first waits on the unique index). Same request fingerprint (SHA-256 of a canonical text of the request): the stored response is returned with the header Idempotent-Replayed: true. Different fingerprint: HTTP 409 with code operation_key_conflict.
- The response is stored on the row before commit, so a rolled-back posting leaves no row.

## Results (each a single run)

| # | Scenario | Result |
|---|---|---|
| 1 | Same key and same sale sent twice | Both 200. Second had replayed=true, same invoice INV-000034, identical body. One new sale only. |
| 2 | Same key, different payload | 409 {"error":"This Idempotency-Key was already used with a different request.","code":"operation_key_conflict"}. Nothing posted. |
| 3 | 10 simultaneous requests, same key | All 200. 9 replays, one invoice INV-000035, one distinct body. Sales +1, sequence +1, stock -1, key rows +1. |
| 4a | Insufficient stock, with a key | 400 "Insufficient stock ...". Counts, sequence, stock and key rows unchanged. |
| 4b | Same key retried with a valid sale | 200 INV-000036 (not 409): the failed attempt stored no key. |
| 4c | Malformed key "abc" | 400 validation error on OperationKey: "Idempotency-Key must be 8 to 64 characters." |
| 4d | No key | 200 INV-000037. Behaviour unchanged. |
| 5 | Forced failure at commit (temporary deferred trigger on payments), then retry with the same key | 500 generic JSON error. Counts, sequence, stock and key rows unchanged. Retry 200 INV-000038, no number gap. Trigger and function removed (0 left). |

Final state of test-d: sales, invoices and payments 38; sale_items and movements 58; sequence 38; stock M 22, L 20; posted_operations 4. Existing automated tests: 5 passed, 0 failed.

## Limits (not tested or not proven)

- Single runs. Overlap of the 10 requests inside the server was not measured.
- Cross-tenant: the unique index is (TenantId, OperationKey) and the reads filter on tenant, but the same key from two tenants was not run through the API.
- The fingerprint rules (10.0 versus 10.00, item order, whitespace) have no unit test. Item order is part of the fingerprint.
- The key is scoped to the tenant, not the user: another user in the same tenant sending the same key and payload receives the replay.
- A replay returns the stored first response even if prices or names changed since.
- Failure injection was done at commit only, not at the key claim or at the response store.
- No retention or purge job exists: rows are kept until one is added (30 days proposed).
- The validation error names the field OperationKey, not the header name.
- Only CompleteSale accepts a key. The frontend was not inspected, so whether it sends a key is unknown.
