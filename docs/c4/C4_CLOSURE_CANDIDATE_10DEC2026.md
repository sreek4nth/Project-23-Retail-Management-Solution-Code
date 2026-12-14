# C4 — Consolidated closure candidate (10 Dec 2026)

**For maintainer review. The C4 closure decision is yours.**

Runbook: *StandalonePOS C4 Final Test and Closure Runbook (08 Dec 2026)*, Steps 0–9.
Maintainer decisions applied: G-05 authorization policy confirmed; G-01, G-02, G-03, G-04 approved for implementation (09 Dec 2026).

## 1. Source package

| Item | Value |
|---|---|
| Branch | `phase-c4-costing` |
| Code commit (tested) | `3ec1e6bfed4ac4bdf98be8bb1aa9231ec73f0d44` |
| Docs commit (package HEAD) | the final docs-only commit named in the covering message (no code change after the code commit) |
| Repomix | `C4_2026-12-10_final_repomix.xml`, generated from the docs commit — file count, size and SHA-256 in the covering message (a file cannot carry its own hash) |
| Backend tests on the code commit | **491 / 491 passed** |
| Frontend | `tsc --noEmit` clean; vitest **17 files / 128 tests passed** |
| Migrations from zero | 43 / 43 applied to an empty scratch database |

The package excludes backups, helper scripts, test results and old Repomix files (`.gitignore` updated). Two stray tracked files were removed from git (root C2 Repomix copies; an old C1 copy of `salesService.ts` at the repository root).

## 2. Approved items — implemented and verified

| ID | Delivered | Evidence |
|---|---|---|
| G-05 | Supplier bill posting, supplier payment, customer collection, credit-limit request/change, purchase return, opening balance and credit sale are Owner/Manager only at the API; cash supplier payments/collections need the poster's open shift | HTTP tests (cashier 403, owner/manager allowed, anonymous 401); browser |
| G-01 | Opening due: amount, as-of date, reference, reason, recorded-by; duplicate blocked; manager-PIN auditable reversal (blocked while collected); unaged in Customer Balances; no sales/tax/cash effect | 7 tests; browser G1.x; Golden Day C.2.5 |
| G-02 | Credit sale in POS: owner/manager only, customer + approved positive limit required, exposure/available shown and enforced, over-limit blocked, credit not counted as cash, existing posting engine reused | 7 end-to-end HTTP tests; browser G2.1–G2.9 |
| G-03 | Minimal credit-limit request/approval UI (requester cannot approve own request) | tests; browser |
| G-04 | Purchase return from the goods receipt: receipt/supplier/product checks, remaining eligible quantity, insufficient stock refused, duplicate protection (Idempotency-Key), ADR-003 manager-PIN approval, audit, stock and valuation reduced at receipt cost, supplier payable credited, no cash; read model + UI | 7 tests; browser G4.1–G4.7 |

## 3. Defects found and fixed during the final run (each with a test and a browser retest)

- **G-18** partial goods receipt closed the PO. **G-08** disputed supplier bills could not be found again. **G-11** duplicate supplier payment on retry. **G-12** exchange retry key not sent.
- **G-10** (Part E.7, confirmed): matched lines of a disputed bill vanished from both payable and unbilled. Fixed.
- **G-22** (Part B.1 → blocking for Golden Day): Stock Entry did not value stock, so a later receipt averaged it in at ₹0 (Golden Day would give ₹22 instead of ₹62). Stock Entry now feeds the moving weighted average.
- **Tax/HSN report** did not net sale returns (ADR-006 D3; Golden Day GST after return ₹36).
- **Supplier Payables** "unbilled" still counted goods sent back by a purchase return.
- **Inventory valuation**: the weighted-average report had no screen; unknown cost was shown as ₹0.
- **CSV export** existed on the server for the owner reports but had no button (VAL-REPORT-03).
- **Damaged-return disposition** (ADR-003) was not implemented: a damaged return went back to sellable stock. Now Resellable / Damaged / Quarantined per line on Process Return.
- Display fixes: Return Detail ₹ symbol encoding, Margin "blank because" note, Daily Reconciliation counts shown as ₹.

## 4. Test results by runbook step

| Step | Result |
|---|---|
| 0 Baseline | PASS |
| 2 / Part A — financial operator paths | PASS |
| 3 / Part B — shop day (B.1–B.15) | PASS |
| 4 / Part C — Golden Day: 13 / ₹62 / ₹806 / ₹200 / ₹36 / ₹236 / ₹466 / ₹20 / ₹230 / ₹76 | PASS (UI + DB; automated tests too) |
| 5 / Part D — returns, exchanges, retry | PASS |
| 6 / Part E — report meaning, export, cutoff | PASS |
| 7 / Part F — authorization, recovery, restart, migrations | PASS |
| 8 — freeze, regression, Repomix | PASS |

Full detail: `docs/c4/C4_FINAL_RUN_LOG.md`; matrix: `docs/c4/C4_SCENARIO_MATRIX_FINAL.md`; gaps: `docs/c4/C4_GAP_ANALYSIS_REGISTER.md` (final dispositions table).

## 5. Items for your decision

1. **SEC-3** — credential history. Note: `backend/BoutiquePOS.API/appsettings.json` in this package contains a connection-string password and a JWT secret value.
2. **G-15** — sales report label wording.
3. **Exchange accounting** — formal acceptance of the walkthrough (equal, dearer, cheaper exchanges demonstrated; D.6–D.8).
4. **Unknown-refund recovery** — accepted on automated evidence (`C4_P0C_RefundRecoveryTests`), not demonstrated live in the UI.
5. **G-19** supplier overpayment accepted, no payment reversal/refund. **G-20** collection allocator treats reversals as debits. **G-21** no over-limit approval issuer (over-limit credit always blocked). **G-06, G-09, G-13, G-14** minor/non-blocking.
6. **Purchase-return void** (ADR-003 Posted → Voided) — outside the approved minimal scope; not built.
7. **Architecture review** (senior, 10 Dec): Domain references EF Core through `IAppDbContext`; `DraftsController` and `DashboardController` query `IAppDbContext` directly; Application uses EF Core methods widely. Project dependency direction is otherwise correct (Domain → none; Application → Domain; Infrastructure → Application, Domain; API → all). Proposed for the next phase, targeted fixes only.

Please confirm C4 closure, or tell me which of the items above must be done before closing.
