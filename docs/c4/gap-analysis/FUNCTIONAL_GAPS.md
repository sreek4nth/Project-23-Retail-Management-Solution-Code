# Functional gaps

Section B of the maintainer decision (10 Dec 2026).

Entries: 6. Authoritative register: `GAP_REGISTER.csv` (same IDs).

## G-14 - No shop-configuration screen

- **Status:** Deferred capability  |  **Severity:** Medium  |  **Priority:** P3  |  **Scope:** Original scope
- **Description:** Shop configuration APIs exist but no operator screen for business-day cutoff, timezone, cash-variance limit and return-approval limit.
- **Affected functionality:** Shop configuration
- **Source:** Final run Step 3 (08 Dec 2026)  |  **Requirement/ADR:** ADR-005; runbook Step 3.1
- **Impact:** business - Defaults cannot be changed by the operator.; technical - API-only configuration.
- **Evidence:** Run log B.1 (DB: cutoff 04:00, Asia/Kolkata, variance 100.00, return limit 1000.00)
- **Workaround / restriction:** Supported defaults: cutoff 04:00, Asia/Kolkata, cashier variance limit Rs 100, cashier return-approval limit Rs 1,000; change via GET/PUT /api/shop-config (owner).
- **Recommended correction:** Owner settings screen.
- **Owner / disposition:** Maintainer - Defer UI; document defaults and existing mechanism (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future admin UI release

## G-15 - Sales report terminology and basis

- **Status:** Accepted known limitation  |  **Severity:** Low  |  **Priority:** P3  |  **Scope:** Original scope
- **Description:** Gross Sales and Net Sales include GST without stating the basis; Payment Mode Split is tender received before refunds; the C4 defect register also asks whether Pending returns should reduce net sales before the refund completes.
- **Affected functionality:** Sales report
- **Source:** Step 1.3 (09 Dec 2026); C4_DEFECT_REGISTER follow-ups  |  **Requirement/ADR:** VAL-REPORT-02
- **Impact:** business - Report figures can be misread.; technical - Labels/definitions only.
- **Evidence:** C4_STEP1_DECISIONS_09DEC2026.md; C4_DEFECT_REGISTER.md follow-up table
- **Workaround / restriction:** Use the documented calculation basis; Tax/HSN, Margin and Daily Reconciliation state their basis on screen.
- **Recommended correction:** Rename labels, state GST basis and refund timing.
- **Owner / disposition:** Maintainer - Record terminology improvements; document existing basis (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future reporting release

## FUN-01 - Credit enablement has no shop-wide switch

- **Status:** Accepted known limitation  |  **Severity:** Low  |  **Priority:** P3  |  **Scope:** Original scope
- **Description:** Credit is enabled per customer by an approved positive credit limit; no separate shop-wide enable/disable control.
- **Affected functionality:** Credit sale configuration
- **Source:** G-02 build; maintainer 10 Dec 2026  |  **Requirement/ADR:** ADR-004; G-02 approval ('disabled by default until enabled by the owner')
- **Impact:** business - Owner controls credit by approving limits rather than a master switch.; technical - Behaviour differs from the original configuration policy.
- **Evidence:** Run log G2.5 (no limit -> disabled)
- **Workaround / restriction:** Credit is off for any customer without an approved positive limit (default).
- **Recommended correction:** Optional shop-wide switch.
- **Owner / disposition:** Maintainer - Record current behaviour and difference from policy (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future credit release

## FUN-02 - Credit-limit approval requires two identities

- **Status:** Open - pending maintainer disposition  |  **Severity:** Medium  |  **Priority:** P2  |  **Scope:** Original scope
- **Description:** Requester and approver must differ (four-eyes). An owner-operated shop with a single owner cannot approve its own request.
- **Affected functionality:** Credit-limit workflow
- **Source:** Maintainer 10 Dec 2026  |  **Requirement/ADR:** ADR-004; owner-alone policy
- **Impact:** business - Single-owner shops cannot set credit limits without a second user.; technical - No controlled single-owner path.
- **Evidence:** CreditLimitChangeApproval_Tests
- **Workaround / restriction:** Create a manager user to approve.
- **Recommended correction:** Explicitly controlled single-owner approval (e.g. re-authentication + audit).
- **Owner / disposition:** Maintainer - Record for assessment against the owner-alone policy (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future credit release

## FUN-03 - Exchanges accept resellable returns only

- **Status:** Accepted known limitation  |  **Severity:** Low  |  **Priority:** P4  |  **Scope:** Original scope
- **Description:** Damaged/Quarantined dispositions are supported on Process Return (final run D.4); exchanges are restricted to Resellable (validator).
- **Affected functionality:** Exchange
- **Source:** Final run D.4 (10 Dec 2026)  |  **Requirement/ADR:** ADR-003 damaged disposition; ADR-007
- **Impact:** business - A damaged item to be exchanged needs a return then a new sale.; technical - Exchange return leg always Resellable.
- **Evidence:** ProcessExchange validator; run log D.4
- **Workaround / restriction:** Process Return (Damaged) + new sale.
- **Recommended correction:** Disposition on the exchange return leg.
- **Owner / disposition:** Maintainer - Functional limitation (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future returns release

## FUN-04 - Older Inventory -> Valuation page uses catalog cost

- **Status:** Accepted known limitation  |  **Severity:** Low  |  **Priority:** P4  |  **Scope:** Original scope
- **Description:** The older Inventory -> Valuation page multiplies quantity by the product's catalog cost price; the accounting valuation is the owner report Reports -> Inventory Valuation (weighted average). The page is labelled accordingly.
- **Affected functionality:** Inventory valuation screens
- **Source:** Final run B.12f (10 Dec 2026)  |  **Requirement/ADR:** ADR-006 D3.4
- **Impact:** business - Two valuation figures exist; the older one is not accounting value.; technical - Legacy endpoint /api/inventory/valuation.
- **Evidence:** Run log B.12f
- **Workaround / restriction:** Use Reports -> Inventory Valuation.
- **Recommended correction:** Retire or align the older page.
- **Owner / disposition:** Maintainer - Record (final run).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future reporting release
