# C3 Final Handover — Post-Review Corrections Accepted

**For reviewer acceptance. Supersedes `C3_PROGRESS_LOG.md` checkpoint 6.**

---

## Identity

**Branch:** `phase-c3-review-corrections`
**HEAD SHA:** `d817816` (follow-up pass #2: legacy-token rejection)
**Starting SHA:** `26e3509` (C3 closure; preserved on `phase-c3-cashier-workflows`)
**Correction pass triggered by:** reviewer feedback dated 2026-11-06
**Follow-up pass:** maintainer C3 final review, 2026-11-09

---

## Test evidence at HEAD

| Layer | Count | Command |
|---|---|---|
| Backend | **89 / 89** | `dotnet test BoutiquePOS.Tests\BoutiquePOS.Tests.csproj` |
| Frontend | **76 / 76** | `npm test -- --run` |
| Frontend build | **Clean** | `npm run build` (tsc -b + vite) |
| E2E scan-to-receipt | **All 4 cases pass** | See `docs/c3/C3_E2E_TRANSCRIPT.txt` |

Backend delta from C3 closure: **+7 tests** (5 tender mapping + 2 payload binding).
Frontend delta from C3 closure: **+3 tests** (discount threshold per-component).

---

## Item-by-item disposition

### Item 3 — Payment verification status ✅

**Reviewer ask:** *"The cashier cannot mark a transaction as gateway-confirmed by simply changing the `isManual` field."*

**Disposition:** **Closed.** `isManual` is no longer client-settable anywhere.

| File | Change |
|---|---|
| `billing.ts` | Removed `isManual?` from `CompleteSalePaymentRequest` and `PaymentSplitEntry` |
| `PaymentCapturePanel.tsx` | Removed "Manually verified" checkbox, factory default, update handler |
| `paymentValidator.test.ts` | Removed `isManual: true` from fixtures |
| `CompleteSale_Handler.cs` | Removed `IsManual` from `CompleteSalePaymentInput`; hardcoded `IsManual = true` at all 4 handler construction sites (validation, PaymentSplit, response DTO, audit string) |
| `CompleteSaleManagerApprovalTests.cs` | Removed `IsManual = true` from mock fixture |

**Commits:** `20e6da5` (frontend), `739000c` (backend).

**Residual exposure:** none. `CompleteSalePaymentResponse` still exposes `isManual` (server-populated; correct — it's a report field, not a request field).

---

### Item 1 — Complete Sale tender mapping ✅

**Reviewer ask:** *"POSBillingPage.tsx currently sends only `paymentMode`, `amount`, `referenceNumber`. Backend requires `cashReceived` for cash and `operator` for UPI/card. Correct the request mapping and test [5 cases]."*

**Disposition:** **Closed.** All 5 test cases written and passing.

| File | Change |
|---|---|
| `POSBillingPage.tsx` | Forward `cashReceived`, `cashApplied`, `changeGiven`, `operator` in `payments.map()` |
| `CompleteSaleTenderMappingTests.cs` (new) | 5 integration tests below |

**Tests (all passing):**

| # | Case | Asserts |
|---|---|---|
| 1 | Cash with received + change | `CashReceived`, `CashApplied`, `ChangeGiven` persisted; `IsManual = true` |
| 2 | UPI with reference + operator | `ReferenceNumber`, `Operator` persisted |
| 3 | Card with reference + operator | `ReferenceNumber`, `Operator` persisted |
| 4 | Split cash + UPI (₹200.70) | Two `PaymentSplit` rows, per-split fields, both persisted |
| 5 | Sale + invoice + stock + movement | `Sale` totals, `Invoice` number, `InventoryStock.QuantityOnHand` decremented (AsNoTracking read), `SalesInventoryMovements` row with `QuantityDeducted` matching |

**Commit:** `36d55f7` (payload), `73ca77e` (tests).

**Correction to earlier submission:** the initial test #5 asserted stock `unchanged` — wrong. The handler DOES decrement stock (line 439 of `CompleteSale_Handler.cs`, atomic raw SQL with `>= qty` guard). The test was corrected in `8915025` to read via `AsNoTracking` (yields post-update DB value) and to assert the movement row.

---

### Item 2 — Complete discount authority ✅

**Reviewer ask:**
1. *"A large fixed-amount discount must not bypass the same business limit. Enforce based on effective discount, including fixed line and invoice discounts."*
2. *"Manager approval tokens must be bound to the exact approved financial payload."*

**Disposition:** **Closed** (both sub-items).

**2a — Effective discount gate (`b9c655b` + `11d636d`):**

- Backend computes combined effective discount = `(ItemDiscountTotal + InvoiceDiscountAmount) / grossSubTotal` where `grossSubTotal = Σ(LineSubtotal)` — the pure pre-discount subtotal.
- Fires if > 10%.
- Closes both bypasses the reviewer identified:
  - **Fixed-amount discounts** (previously checked only for `DiscountType.Percentage`)
  - **Stacked percentages** (previously each checked independently; 8% line + 8% invoice = 15.36% combined now correctly fires)
- Frontend `discountThreshold.ts` rewritten: `requiresManagerApproval(type, value, baseAmount)` converts Fixed amounts to effective percentage; `approvalReason` reports raw and effective values.
- Frontend `POSBillingPage.checkDiscountThreshold` mirrors the backend combined-rule.

**2b — Manager token payload binding (`e1e22bf`):**

- `ApprovalPayloadHasher.ComputeHash` — canonical SHA-256 over sorted items, quantities, line discounts, invoice discount, and acknowledged grand total. Version prefix `v1|` for canonicalization evolution.
- New column `ManagerApprovalToken.ApprovedPayloadHash` (nullable `character varying(64)`; migration `20261109065404_C3_ManagerApprovalToken_PayloadHash`).
- `VerifyManagerPin_Handler` accepts the cart payload; stores the hash on issuance.
- `CompleteSale_Handler` recomputes hash from incoming request, compares. Mismatch → `manager_approval_payload_mismatch`. Null-hash tokens (legacy) are rejected with `approval_token_missing_payload_hash` (follow-up pass #2, commit `d817816`).
- Frontend propagates `cartPayload` through `ManagerApprovalDialog` → `POSBillingPage`.
- `CompleteSalePayloadBindingTests.cs` — two tests: matching payload succeeds; mutated payload rejected with `manager_approval_payload_mismatch`.

**Commits:** `b9c655b` (2a), `e1e22bf` (2b), `11d636d` (denominator fix + E2E).

---

### Item 4 — Remaining scope ✅

**Reviewer ask:** *"Reconcile the deferred price-override and posted-transaction cancellation/void workflows. These should either be completed or explicitly accepted for a named later phase."*

**Disposition:** **Closed.** Explicit phase assignments recorded in `C3_PROGRESS_LOG.md` (checkpoint 6, section "Item 4 — Remaining scope assignments").

| Deferred item | Phase | Rationale |
|---|---|---|
| Price override workflow | **C4** | Shop operations; requires UI controls not present in C3 |
| Posted-transaction cancellation / void | **C4** | Same — requires UI + reversal logic |
| Physical scanner certification | **C5** | Per DEC-05 |
| F8 tender focus shortcut | Tender-polish pass | Flow complete; shortcut only |
| Ctrl+Z undo last scan | Future | Needs cart-history tracking |
| PIN admin clear / rotate | Future | Self-service works; admin flow pending |
| DOM test infrastructure (`@testing-library/react`) | Future | Would catch parameter-contravariance bugs |

**Commit:** `3672318`.

---

## E2E scan-to-receipt demonstration ✅

**Reviewer ask:** *"Demonstrate one complete scan-to-receipt workflow."*

**Disposition:** **Closed.** Transcript at `docs/c3/C3_E2E_TRANSCRIPT.txt`.

**Four cases executed end-to-end against the live API + DB:**

| Case | Setup | Expected | Actual |
|---|---|---|---|
| 1 | 11% line discount, no token | `manager_approval_required` with effective % reported correctly | ✅ `Combined effective discount of 11% (line + invoice) exceeds the 10% cashier limit` |
| 2 | 10% line discount, no token | Success (boundary: at threshold, not over) | ✅ `INV/26-27/0011`, `total=1485.00` |
| 3 | 11% line discount, with manager token | Success | ✅ `INV/26-27/0012` |
| 4 | Manager approved qty=1, submitted qty=2 | `manager_approval_payload_mismatch` | ✅ `"The cart has changed since manager approval. Request fresh approval."` |

**Database verification after E2E:**

- `inventory_stocks.QuantityOnHand`: 20 → 17 (3 units sold across 3 successful sales)
- `sales_inventory_movements`: +3 rows (one per sale line)
- `inventory_ledger` (Sale entries): +3 rows
- `manager_approval_tokens.ConsumedAt`: 2 tokens consumed (out of 4 issued). Case 4's token was NOT consumed by the mismatched attempt — correct behavior.

**Commit:** `11d636d`.

---

## Open items (not C3 scope)

**C2 Correction A — still open.**
Parallel-tracked; must be resolved before final financial acceptance. Documented in `C3_PROGRESS_LOG.md` under "Parallel tracked items". Not addressed in this correction pass.

**Missing input documents.**
PB-001 rev 1.3, Set 02 FD-01..FD-10, Set 03 guardrails, Set 04 EP-01..EP-08 + VAL scenarios, `REQUIRED_INPUTS_MANIFEST.json` — not in the repository (verified by recursive listing of `docs\`). C3 requirements were derived from the C3 post sections §7/§10/§11/§14/§15/§17/§19. Documented as substitution, not verification.

**Known pre-existing issues (not C3 regressions):**
- NU1903: `Microsoft.OpenApi` 2.3.0 high-severity advisory
- Vite bundle size warning (657 KB)
- `@vitejs/plugin-react@4.7.0` ↔ `vite@8` peer conflict (blocks fresh `npm install` without `--legacy-peer-deps`)
- xUnit2010 warning in `Dcore2ConcurrencyTests.cs`

---

## Maintainer follow-up items (post-acceptance, 2026-11-09)

The maintainer's C3 final review accepted C3 for progression to C4 and listed four follow-up items to track "without initiating another full C3 review." Item status as of HEAD `d817816`:

### Follow-up #1 — Frontend effective-discount denominator + exact 10% boundary

**Status:** Implementation aligned; boundary evidence partial.

`POSBillingPage.tsx:325-332` uses `grossSubTotal = Σ lineSubtotal` (pre-discount) as denominator, `totalDiscount = itemDiscountTotal + invoiceDiscountAmount` as numerator, and `> CASHIER_DISCOUNT_PCT_LIMIT` (10) as comparison — line-for-line identical to `CompleteSale_Handler.cs:80-88`. No code change required.

Per-component boundary is covered by `discountThreshold.test.ts`: `Percentage 10 → false`, `Percentage 10.01 → true`; `Fixed 10/100 → false`, `Fixed 10.01/100 → true`.

**Gap:** the combined (line + invoice) boundary at exactly 10.00% is not covered by an automated test. `checkDiscountThreshold` is a closure inside `POSBillingPage`; DOM test infrastructure (`@testing-library/react`) was explicitly deferred in the C3 closure. Closing this gap requires that dependency or extracting the closure to a pure function — neither in current scope. Carried to C4 test-infrastructure work.

### Follow-up #2 — Reject legacy manager-approval tokens without payload hash

**Status:** Closed, commit `d817816`.

`CompleteSale_Handler.cs` now returns `approval_token_missing_payload_hash` when `ApprovedPayloadHash` is null or empty, before the payload-match check. New test `CompleteSale_ElevenPctDiscount_TokenWithoutPayloadHash_Fails` in `CompleteSaleManagerApprovalTests.cs` asserts the rejection, that the token is not consumed, and that no sale is posted. Backend 89/89 (was 88/88); frontend 76/76 unchanged.

### Follow-up #3 — C2 Correction A tracked

**Status:** Open, separately tracked. See "Open items (not C3 scope)" above. Not resolved in this follow-up pass; not claimed as resolved.

### Follow-up #4 — API/DB evidence vs physical/browser/printed-receipt certification

**Status:** Distinction retained.

Evidence in this pass is API/DB and unit/integration-test level only — backend 89/89 (`dotnet test`, Postgres 16, DB-backed, 0 skipped), frontend 76/76 (`npm test`), approval-rejection test passing. **None of this constitutes** physical scanner certification, browser-driven cashier usability certification, or printed-receipt certification. Physical scanner certification is deferred to C5 per the C3 final review. Browser-driven and printed-receipt certification are not in C3 scope and are not claimed.

### Follow-up #5 — Missing governing documents and build/dependency advisories

**Status:** Visible. See "Open items (not C3 scope)" above for the missing input documents and the `Microsoft.OpenApi 2.3.0` NU1903 advisory (CVE-2026-49451 / GHSA-v5pm-xwqc-g5wc; transitive via `Microsoft.AspNetCore.OpenApi 10.0.0` and `Swashbuckle.AspNetCore 10.0.0`; availability-only impact; remediation by pinning `Microsoft.OpenApi 2.7.5` or bumping the parent package — deferred to the next dependency-hygiene pass, suggested C4, phase not formally assigned).
## Reviewed source identity

- **Branch:** `phase-c3-review-corrections`
- **HEAD SHA:** `d817816` (post-acceptance follow-up pass)
- **Reviewed state preserved:** `phase-c3-cashier-workflows` @ `26e3509`
- **Repomix artifacts** (regenerated at HEAD): `C3_corrected_backend_repomix.xml`, `C3_corrected_frontend_repomix.xml`

---

## Process observations for future correction passes

Carried forward from `C3_PROGRESS_LOG.md`. Key lessons from this pass:

1. **Paste truncation at ~15+ lines is a real risk.** Multi-line PowerShell commands with here-strings must be split into preview + write, or kept under 12 lines. Failure mode is silent: text lands in the wrong place, or a partial write leaves a file half-edited.
2. **`Set-Content -Encoding utf8NoBOM` is PowerShell 7+ only.** On Windows PowerShell 5.1, use `[System.IO.File]::WriteAllText($path, $text, [System.Text.UTF8Encoding]::new($false))`.
3. **Files with LF endings and files with CRLF endings must both be handled.** Detect line ending with `if ($t.Contains("`r`n"))` before building replacement strings.
4. **`ExecuteSqlInterpolatedAsync` writes bypass EF's change tracker.** Reading the same entity back via `FirstAsync` returns the stale in-memory value, not the DB value. Use `AsNoTracking()` to read what the DB actually has.
5. **`Invoke-WebRequest` on 4xx needs explicit response stream reading** — `$_.ErrorDetails.Message` is often empty in PS 5.1.

---

## Acceptance recommendation

All four reviewer items closed with commits + tests + E2E evidence. C2 Correction A remains open and outside this pass's scope, as previously agreed. Recommend acceptance of C3 conditional on C2 Correction A resolution, which is tracked separately.

— Submitted 2026-11-09