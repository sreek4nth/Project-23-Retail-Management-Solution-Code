# Validation and evidence gaps

Section E of the maintainer decision. Unexecuted mandatory validations are not marked as passed.

Entries: 8. Authoritative register: `GAP_REGISTER.csv` (same IDs).

## VAL-01 - Unknown-refund recovery not demonstrated live

- **Status:** Accepted known limitation  |  **Severity:** Medium  |  **Priority:** P2  |  **Scope:** Original scope
- **Description:** Automated evidence (C4_P0C_RefundRecoveryTests) covers Unknown -> manager resolution; the manager-facing live UI journey was not demonstrated in the final run.
- **Affected functionality:** Validation evidence
- **Source:** Maintainer 10 Dec 2026  |  **Requirement/ADR:** P0-C; VAL-TRADE-03
- **Impact:** business - Evidence completeness.; technical - -
- **Evidence:** C4_P0C_RefundRecoveryTests
- **Workaround / restriction:** -
- **Recommended correction:** Live demonstration in a later qualification.
- **Owner / disposition:** Aliya / maintainer - Accept automated evidence for its scope; missing live validation recorded (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Before commercial release

## VAL-TRADE-07 - Concurrent redemption of last store-credit balance not established

- **Status:** Pending mandatory validation  |  **Severity:** High  |  **Priority:** P1  |  **Scope:** Original scope
- **Description:** Store-credit tests are cited; the required concurrent redemption of the last available balance from two sessions has not been directly evidenced.
- **Affected functionality:** Validation evidence
- **Source:** Maintainer 10 Dec 2026  |  **Requirement/ADR:** VAL-TRADE-07
- **Impact:** business - Evidence completeness.; technical - -
- **Evidence:** StoreCreditService_Tests (no concurrency case)
- **Workaround / restriction:** -
- **Recommended correction:** Run a two-session concurrent redemption test (API or UI) and record.
- **Owner / disposition:** Aliya / maintainer - Outstanding mandatory validation (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Before commercial release

## VAL-TRADE-06-R - Collection-reversal allocation residual risk

- **Status:** Financial release blocker  |  **Severity:** High  |  **Priority:** P1  |  **Scope:** Original scope
- **Description:** Scenario reported PASS but G-20 remains: the affected assertion is ageing/allocation attribution after a CollectionReversal; balance totals are unaffected.
- **Affected functionality:** Validation evidence
- **Source:** Maintainer 10 Dec 2026  |  **Requirement/ADR:** VAL-TRADE-06; G-20
- **Impact:** business - Evidence completeness.; technical - -
- **Evidence:** Run log A.4, G1.x; G-20
- **Workaround / restriction:** -
- **Recommended correction:** Fix G-20 and re-run the allocation/ageing assertion.
- **Owner / disposition:** Aliya / maintainer - Residual risk recorded with exact affected assertion (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Before commercial release

## VAL-REPORT-02-R - Late correction / period basis partly cited

- **Status:** Pending mandatory validation  |  **Severity:** Medium  |  **Priority:** P2  |  **Scope:** Original scope
- **Description:** E.2 (cutoff) and E.3 (return of a previous day's sale) rely on automated tests (BusinessDayResolver_Tests, TaxHsn return-by-own-date test) rather than a complete fresh operational demonstration.
- **Affected functionality:** Validation evidence
- **Source:** Maintainer 10 Dec 2026  |  **Requirement/ADR:** VAL-REPORT-02
- **Impact:** business - Evidence completeness.; technical - -
- **Evidence:** Run log E.2, E.3
- **Workaround / restriction:** -
- **Recommended correction:** Operational demonstration across a cutoff and a previous-day return.
- **Owner / disposition:** Aliya / maintainer - Evidence distinction preserved; outstanding assertions recorded (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Before commercial release

## VAL-REPORT-04-R - Exchange margin exclusion presentation

- **Status:** Accepted known limitation  |  **Severity:** Low  |  **Priority:** P3  |  **Scope:** Original scope
- **Description:** Exchange margin exclusions and their presentation need further qualification (see FIN-02).
- **Affected functionality:** Validation evidence
- **Source:** Maintainer 10 Dec 2026  |  **Requirement/ADR:** VAL-REPORT-04
- **Impact:** business - Evidence completeness.; technical - -
- **Evidence:** Margin report basis
- **Workaround / restriction:** -
- **Recommended correction:** Qualify with FIN-02.
- **Owner / disposition:** Aliya / maintainer - Known reporting limitation (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Before commercial release

## EVID-01 - Final source and evidence identity

- **Status:** Pending mandatory validation  |  **Severity:** Low  |  **Priority:** P2  |  **Scope:** Original scope
- **Description:** Historical and intermediate commit references remain in parts of the scenario matrix and handover documentation.
- **Affected functionality:** Validation evidence
- **Source:** Maintainer 10 Dec 2026  |  **Requirement/ADR:** Handover
- **Impact:** business - Evidence completeness.; technical - -
- **Evidence:** C4_SCENARIO_MATRIX_FINAL.md; C4_HANDOVER_MANIFEST.json
- **Workaround / restriction:** -
- **Recommended correction:** Reconcile all references to the final accepted commit.
- **Owner / disposition:** Aliya / maintainer - Reconcile documentation to final source (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Before commercial release

## EVID-02 - Repomix excludes the frontend lockfile

- **Status:** Accepted known limitation  |  **Severity:** Low  |  **Priority:** P3  |  **Scope:** Original scope
- **Description:** The final Repomix was generated with package-lock.json excluded; the lockfile itself is tracked in the repository.
- **Affected functionality:** Validation evidence
- **Source:** Maintainer 10 Dec 2026  |  **Requirement/ADR:** Handover
- **Impact:** business - Evidence completeness.; technical - -
- **Evidence:** Repomix command (--ignore **/package-lock.json)
- **Workaround / restriction:** -
- **Recommended correction:** Keep the lockfile in the baseline; state the export exclusion with every Repomix.
- **Owner / disposition:** Aliya / maintainer - Preserve lockfile; document exclusion (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Before commercial release

## EVID-03 - Frontend production build evidence

- **Status:** Fixed and verified  |  **Severity:** Low  |  **Priority:** P4  |  **Scope:** Original scope
- **Description:** Production build run on the final source (10 Dec 2026, after the code commit; later commits are documentation only): vite v8.0.16, 219 modules transformed, built in 840 ms; dist/index.html 0.46 kB, CSS 1.46 kB, JS 796.20 kB (gzip 181.28 kB). Non-blocking warning: one chunk above 500 kB (code-splitting suggestion).
- **Affected functionality:** Validation evidence
- **Source:** Maintainer 10 Dec 2026  |  **Requirement/ADR:** Handover
- **Impact:** business - Evidence completeness.; technical - -
- **Evidence:** Run log Step 9 (EVID-03)
- **Workaround / restriction:** -
- **Recommended correction:** Optional: code-split to reduce bundle size (not authorised in C4).
- **Owner / disposition:** Aliya / maintainer - Evidence recorded 10 Dec 2026.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Before commercial release
