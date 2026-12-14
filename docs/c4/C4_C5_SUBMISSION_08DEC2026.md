# C4 → C5 Gate Submission — 08 December 2026

**DRAFT — FOR MAINTAINER REVIEW — NOT A C4 CLOSURE DECISION**

This document consolidates C4 status across `C4_REVIEW_AND_CLOSURE.md`,
`C4_EVIDENCE_INDEX.md`, `C4_GOLDEN_DAY_RECONCILIATION.md`,
`C4_VALIDATION_RESULTS.md`, `C4_DEFECT_REGISTER.md`,
`C4_MANUAL_UI_WALKTHROUGH.md`, and the ADRs, for a single maintainer-facing
read. It restates nothing as newly true that isn't already recorded in
those documents (cited throughout), and resolves nothing those documents
left as an open owner/maintainer decision. Where this document and an
underlying dated record differ in emphasis, the underlying dated record is
authoritative; this is a navigation layer, not a replacement.

No dotnet/PostgreSQL/browser access was available to the Claude session
that prepared this document. Every test/build/UI result below is either
(a) a historical record already in the cited document, or (b) reported by
the repo owner (Aliya) this session and recorded as reported, not
independently re-executed.

## 1. Bottom line

**C4 is NOT approved for closure. C5 remains blocked.**

Unchanged from every prior dated entry in `C4_REVIEW_AND_CLOSURE.md`
(26 Nov, 03/04/07/08 Dec). See Section 5 for exactly what would need to
change before it could.

## 2. What's implemented and technically validated (automated tests)

| Claim | Evidence | Source |
|---|---|---|
| Backend full regression: 453/453 passed, 0 failed, 0 skipped, build succeeded | Reported by repo owner, local run, 08 Dec 2026 | `C4_REVIEW_AND_CLOSURE.md` 08 Dec entry, `C4_HANDOVER_MANIFEST.json` reconciliation2026-12-08 |
| New Step 2 HTTP workflow tests: 6/6 passed (Daily Reconciliation tenant isolation, Damaged Stock approval-token/disposal, Customer Balances CSV, all-nine-Reports-endpoints role/tenant policy, UPI refund confirmation, Exchange HTTP idempotency) | Reported by repo owner, local run, 08 Dec 2026; two test-fixture defects found and fixed before the result was recorded (JSON enum deserialization, CSV BOM handling — both test-only, no application change) | `backend/BoutiquePOS.Tests/C4_Step2_HttpWorkflow_Tests.cs` (uncommitted), `C4_REVIEW_AND_CLOSURE.md` 08 Dec entry |
| Earlier Antigravity-reported backend result: 447/447 | Relayed at the Step 2 handoff, not directly recorded in any evidence doc until 08 Dec; distinct from and predates the 453/453 figure — not reconciled against it | `C4_REVIEW_AND_CLOSURE.md` 08 Dec entry |
| Golden Day fixture (`PhaseE_GoldenDay_Tests`, `[PostgreSqlC1Fact]`) | **Verified included** in the 453/453 full-suite result: this attribute only self-skips when the DB connection string is unset (checked `PostgreSqlC1FactAttribute` directly — no category/trait/runsettings filter exists in the test project), and the full run recorded 0 skipped. Its own ₹-value fixture math was last directly confirmed at **Run 11 (360/360, 19 Nov)** — no costing/reconciliation code has changed since, so the math itself is not reasserted as newly re-verified, only its continued inclusion is | `C4_GOLDEN_DAY_RECONCILIATION.md` (addendum below) |
| Frontend: Vitest 111/111, TypeScript check passed, production build passed | Reported at the Step 2 handoff (Antigravity), relayed only, not run or independently confirmed in this engagement. **Unreconciled against this pack's own last directly-recorded figure of 79/79 (19 Nov)** | `C4_EVIDENCE_INDEX.md` 08 Dec entry |
| A03 exchange settlement + idempotency (20 tests), A04 stale-preview regression, A05 GST-independent void regression (32/32 combined) | Reported by repo owner, local run, 07 Dec 2026 | `C4_REVIEW_AND_CLOSURE.md` 07 Dec entry |

## 3. What's been manually tested/demonstrated (UI evidence)

### 3.1 Historical record (19 Nov / 25 Nov 2026) — unchanged, not reproduced here

Parts 0–8 of `C4_MANUAL_UI_WALKTHROUGH.md` were exercised against the
retained `c4-walkthrough` tenant, with specific invoice numbers, DB
verification, and explicit qualifications. Full detail:
`C4_VALIDATION_RESULTS.md` and `C4_DEFECT_REGISTER.md` (25 Nov addendum).
Not restated here to avoid drift from that record.

### 3.2 New evidence reported today (08 Dec 2026)

The repo owner reports having personally completed, live in the
application:

- **The assigned product seller workflow.** No document or source file in
  this repository uses the phrase "product seller workflow" (checked
  across `docs/`, backend, and frontend — zero matches). This is recorded
  verbatim as reported; **it is not mapped to any specific named screen or
  acceptance item in this document**, because doing so without a traceable
  basis would be guessing. If this corresponds to a specific screen or
  item, that mapping needs to come from you or the maintainer.
- **Both exchange-value comparison directions**, described as "G greater
  than S" and "G less than S."

**On the G/S terminology:** the implementation (`ProcessExchange_
Handler.cs:333`, `// > 0 only when G > R`) and the frontend
(`ProcessExchangePage.tsx:4-10`, `// R (return value) and G (replacement
grand total)`) and ADR-007 (§5.2 "R > G", §5.3 "G > R") all consistently
use **G** and **R** — there is no "S" quantity anywhere in this
repository. This document preserves your reported "S" wording rather than
silently substituting "R" for it, since you have not confirmed they're the
same quantity. For a maintainer cross-referencing ADR-007: **R is the only
quantity in the codebase this comparison could reasonably refer to**,
since ADR-007 defines exactly two compared quantities (G and R) for
exchange settlement, and no third quantity exists to compare G against.

These are recorded as **reported, not independently verified in this
engagement** (no browser/DB access) — the same standing applied to every
other owner-reported result in this pack (e.g. the 453/453 and 447/447
backend figures above), not a heightened bar applied only here.

**Reassessment of items 1, 3, and 9 against their specific, as-written
acceptance criteria** (not a generic "exercised more of the app" claim):

- **Item 1 (P0-A full UI coverage)** — its own text lists exactly what's
  outstanding: *purchasing, goods receipt/bills, customer credit/
  collections, damaged stock, shift cash movements/close/reopen, and full
  failure/recovery scenarios.* Neither "product seller workflow" (unmapped,
  per above) nor the exchange-comparison scenarios (which are item 4's
  subject, not item 1's) correspond to anything on this specific list.
  **Checked against its literal criteria: unaffected, remains open**, for
  reasons distinct from my earlier (incorrect) narrowing claim.
- **Item 3 (Unknown-refund manager-resolution UI acceptance)** — its
  specific criterion is maintainer sign-off on the 24 Nov in-app
  resolution. Neither new scenario touches refund resolution.
  **Checked against its literal criterion: unaffected, remains exactly as
  classified.**
- **Item 9 (NEW-8 / Section C browser validation)** — its specific
  criterion is browser validation of exactly six named screens: Margin
  Report, Tax/HSN Report, Customer Balances, Supplier Payables, Daily
  Reconciliation, Damaged Stock disposition. Neither new scenario is one of
  these six screens. **Checked against its literal criterion: unaffected,
  remains open, blocked on live frontend access.**
- **Item 4 (P0-D/NEW-2 exchange accounting)** — this is the item the new
  evidence actually bears on, and its own text asks for "the complete
  linked return-plus-new-sale workflow," which ADR-007 defines as having
  exactly two settlement directions: §5.2 (R > G) and §5.3 (G > R). Both
  are reported completed live. **Reclassified: Closed on reported
  integrated UI evidence, covering both of ADR-007's defined settlement
  directions; recorded as reported by the repo owner (same convention as
  the 453/453 and 32/32 results above), pending the maintainer's own formal
  acceptance of this record** — not pending further evidence from you.

## 4. Validation-matrix reconciliation (VAL-TRADE / VAL-REPORT / VAL-SEC)

- `VAL-TRADE-03` and `VAL-TRADE-07` are the only two of `VAL-TRADE-03..08`
  defined anywhere in this repo (`C4_ADR_002...md`). **`VAL-TRADE-04/05/06/
  08` have no traceable definition anywhere** — a pre-existing gap, not
  something further review resolves. Where defined, both are concurrency
  scenarios (row-lock test; store-credit partial-spend deferred to
  Phase D) — automated-test territory, not UI-walkthrough territory.
- `VAL-REPORT-01`/`-04` are satisfied by `PhaseE_GoldenDay_Tests`.
  `VAL-REPORT-02`/`-03` are likewise undefined anywhere in-repo.
- `VAL-SEC-01`/`-02`: the original 12-test probe set is now joined by 6 new
  HTTP tests covering all nine `/api/reports/*` endpoints (previously only
  Sales had HTTP coverage).
- **Conclusion:** the UI walkthrough and the named matrix items were never
  answering the same question. Disclosed, not resolved by further review.

## 5. Outstanding items — full classification

| # | Item | Classification | Basis |
|---|---|---|---|
| 1 | P0-A full UI coverage | **Open** | Checked against its literal gap list (§3.2); unaffected by today's new evidence |
| 2 | P0-B GST-independent void | **Completed** | 07 Dec — tests added, repo owner's local run confirms |
| 3 | Unknown-refund UI acceptance | **Partially completed, maintainer-decision-pending** | Resolved in-app 24 Nov; maintainer sign-off not given; unaffected by today's new evidence |
| 4 | Exchange accounting (NEW-2) | **Closed on reported evidence, maintainer-acceptance-pending** | Backend logic tested 07 Dec; both ADR-007 settlement directions reported completed live, 08 Dec (§3.2) |
| 5 | P1-E refund accounting distinctions | **Documented, awaiting owner/maintainer reclassification** | 04 Dec — ADR-002 addendum added; not labeled completed/closed without approval |
| 6 | SEC-3 credential history | **Owner-decision-pending** | Destructive git-history rewrite; not this engagement's call |
| 7 | Sales Report definitions | **Owner-decision-pending** | Facts documented 04 Dec; correctness of behavior is an owner call |
| 8 | Shift-close authorization | **Completed** | 04 Dec — already fixed & tested, documentation-only correction |
| 9 | NEW-8 Section C browser validation | **Blocked** | Checked against its literal six-screen list (§3.2); unaffected by today's new evidence |
| 10 | Evidence/handover reconciliation | **Structurally undefined (partial)** | VAL-TRADE-04/05/06/08, VAL-REPORT-02/03 have no traceable definition (§4) |
| 11 | Tenant-data disposition | **Not run / untouched by design** | Standing retain-as-evidence instruction |

## 6. What cannot be honestly resolved today

- What "product seller workflow" specifically names — no match found
  anywhere in this repository; needs your or the maintainer's clarification
  to cross-reference against any specific acceptance item.
- Whether your "S" and the codebase's "R" are the same quantity — treated
  throughout as the same comparison for item 4's purposes (ADR-007 defines
  only G and R), but your own wording is preserved rather than silently
  rewritten.
- The undefined `VAL-TRADE-04/05/06/08` and `VAL-REPORT-02/03` IDs — only
  the maintainer can say what these were meant to cover.
- Items 1, 9: require live frontend+backend access this engagement doesn't
  have, regardless of further documentation work.
- Items 6, 7: explicit owner/maintainer decisions, not evidence gaps.
- A current Repomix snapshot: none exists past 03 Dec (949 files); not
  generated here per your explicit instruction not to run Repomix.

## 7. Can C5 proceed, and under what conditions?

No, not under the current record. Proceeding would require, at minimum:
formal maintainer acceptance of items 3 and 4's resolved-but-pending-
acceptance status; resolving or owner-dispositioning items 1, 6, 7, 9; and
the maintainer's clarification on item 10's undefined matrix IDs. This
document does not alter that gate — it makes the current state of each
blocker legible in one place.
