# UI/UX gaps

Display and wording findings from the C4 final run. Figures are correct; presentation only.

Entries: 9. Authoritative register: `GAP_REGISTER.csv` (same IDs).

## UX-01 - Invoice 'Subtotal' already after line discount

- **Status:** Accepted known limitation  |  **Severity:** Low  |  **Priority:** P4  |  **Scope:** Additional product evolution
- **Description:** Invoice shows Subtotal (after line discount), then Item Discounts, then Grand Total equal to Subtotal; reads as if the discount was not applied.
- **Affected functionality:** Invoice view
- **Source:** C4 final run (10 Dec 2026)  |  **Requirement/ADR:** Operator usability
- **Impact:** business - Operator confusion only; figures correct.; technical - Presentation only.
- **Evidence:** Run log D.1
- **Workaround / restriction:** Operator guidance.
- **Recommended correction:** Wording/display change.
- **Owner / disposition:** Maintainer - Recorded; not authorised in C4.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future UI polish cycle

## UX-02 - Exchange detail shows replacement value before GST

- **Status:** Accepted known limitation  |  **Severity:** Low  |  **Priority:** P4  |  **Scope:** Additional product evolution
- **Description:** Replacement value is pre-GST while the returned value is shown with GST.
- **Affected functionality:** Return/exchange detail
- **Source:** C4 final run (10 Dec 2026)  |  **Requirement/ADR:** Operator usability
- **Impact:** business - Operator confusion only; figures correct.; technical - Presentation only.
- **Evidence:** Run log D.7-D.8
- **Workaround / restriction:** Operator guidance.
- **Recommended correction:** Wording/display change.
- **Owner / disposition:** Maintainer - Recorded; not authorised in C4.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future UI polish cycle

## UX-03 - Day-level variance shown while a shift is open

- **Status:** Accepted known limitation  |  **Severity:** Low  |  **Priority:** P4  |  **Scope:** Additional product evolution
- **Description:** Daily Reconciliation 'All lines' Counted/Variance mixes closed-shift counts with open-shift expected cash.
- **Affected functionality:** Daily Reconciliation
- **Source:** C4 final run (10 Dec 2026)  |  **Requirement/ADR:** Operator usability
- **Impact:** business - Operator confusion only; figures correct.; technical - Presentation only.
- **Evidence:** Run log B.13, C.2, F.5.3
- **Workaround / restriction:** Operator guidance.
- **Recommended correction:** Wording/display change.
- **Owner / disposition:** Maintainer - Recorded; not authorised in C4.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future UI polish cycle

## UX-04 - Return detail ledger table shows return-ledger type

- **Status:** Accepted known limitation  |  **Severity:** Low  |  **Priority:** P4  |  **Scope:** Additional product evolution
- **Description:** 'Inventory Ledger Entries' lists SaleReturn even for a damaged return (actual movement DamagedStock).
- **Affected functionality:** Return detail
- **Source:** C4 final run (10 Dec 2026)  |  **Requirement/ADR:** Operator usability
- **Impact:** business - Operator confusion only; figures correct.; technical - Presentation only.
- **Evidence:** Run log D.4
- **Workaround / restriction:** Operator guidance.
- **Recommended correction:** Wording/display change.
- **Owner / disposition:** Maintainer - Recorded; not authorised in C4.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future UI polish cycle

## UX-05 - Damaged Stock screen shows counts only after a movement

- **Status:** Accepted known limitation  |  **Severity:** Low  |  **Priority:** P4  |  **Scope:** Additional product evolution
- **Description:** No current bucket counts before recording.
- **Affected functionality:** Damaged Stock
- **Source:** C4 final run (10 Dec 2026)  |  **Requirement/ADR:** Operator usability
- **Impact:** business - Operator confusion only; figures correct.; technical - Presentation only.
- **Evidence:** Run log B.12f
- **Workaround / restriction:** Operator guidance.
- **Recommended correction:** Wording/display change.
- **Owner / disposition:** Maintainer - Recorded; not authorised in C4.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future UI polish cycle

## UX-06 - Generic validation message

- **Status:** Accepted known limitation  |  **Severity:** Low  |  **Priority:** P4  |  **Scope:** Additional product evolution
- **Description:** 'One or more validation failures occurred.' without the field name (Damaged Stock approval).
- **Affected functionality:** Validation responses
- **Source:** C4 final run (10 Dec 2026)  |  **Requirement/ADR:** Operator usability
- **Impact:** business - Operator confusion only; figures correct.; technical - Presentation only.
- **Evidence:** Run log B.8
- **Workaround / restriction:** Operator guidance.
- **Recommended correction:** Wording/display change.
- **Owner / disposition:** Maintainer - Recorded; not authorised in C4.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future UI polish cycle

## UX-07 - Invoice search example uses old format

- **Status:** Accepted known limitation  |  **Severity:** Low  |  **Priority:** P4  |  **Scope:** Additional product evolution
- **Description:** Process Return search hint shows INV-000023; real numbers look like INV/26-27/0002.
- **Affected functionality:** Process Return
- **Source:** C4 final run (10 Dec 2026)  |  **Requirement/ADR:** Operator usability
- **Impact:** business - Operator confusion only; figures correct.; technical - Presentation only.
- **Evidence:** Run log B.6
- **Workaround / restriction:** Operator guidance.
- **Recommended correction:** Wording/display change.
- **Owner / disposition:** Maintainer - Recorded; not authorised in C4.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future UI polish cycle

## UX-08 - Store ID must be typed when no shift is open

- **Status:** Accepted known limitation  |  **Severity:** Low  |  **Priority:** P4  |  **Scope:** Additional product evolution
- **Description:** Daily Reconciliation needs a Store ID; a wrong GUID silently returns zero drawer lines.
- **Affected functionality:** Daily Reconciliation
- **Source:** C4 final run (10 Dec 2026)  |  **Requirement/ADR:** Operator usability
- **Impact:** business - Operator confusion only; figures correct.; technical - Presentation only.
- **Evidence:** Run log B.13, B.14
- **Workaround / restriction:** Operator guidance.
- **Recommended correction:** Wording/display change.
- **Owner / disposition:** Maintainer - Recorded; not authorised in C4.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future UI polish cycle

## UX-09 - 'No data for the selected period' on point-in-time reports

- **Status:** Accepted known limitation  |  **Severity:** Low  |  **Priority:** P4  |  **Scope:** Additional product evolution
- **Description:** Snapshot reports without a period show period wording.
- **Affected functionality:** Customer Balances, Supplier Payables, Valuation
- **Source:** C4 final run (10 Dec 2026)  |  **Requirement/ADR:** Operator usability
- **Impact:** business - Operator confusion only; figures correct.; technical - Presentation only.
- **Evidence:** Run log B.14
- **Workaround / restriction:** Operator guidance.
- **Recommended correction:** Wording/display change.
- **Owner / disposition:** Maintainer - Recorded; not authorised in C4.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future UI polish cycle
