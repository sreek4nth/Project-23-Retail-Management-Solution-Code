# Deferred capabilities and downstream qualification

Section F of the maintainer decision, plus capabilities deferred from approved minimal scope. These are not C4 implementation instructions.

Entries: 13. Authoritative register: `GAP_REGISTER.csv` (same IDs).

## G-09 - Supplier payments cannot be allocated to individual bills

- **Status:** Deferred capability  |  **Severity:** Medium  |  **Priority:** P3  |  **Scope:** Additional product evolution
- **Description:** RecordSupplierPayment has no allocation input; a payment reduces the supplier's aggregate balance only.
- **Affected functionality:** Supplier payments, bill-level settlement status
- **Source:** C4 final run Step 2 (08 Dec 2026)  |  **Requirement/ADR:** Runbook Step 2.2 (allocate where the existing contract supports it); ADR-003
- **Impact:** business - No per-bill paid/unpaid status; ageing uses FIFO convention.; technical - Bill states PartiallyPaid/Paid not driven by payments.
- **Evidence:** C4_GAP_ANALYSIS_REGISTER.md G-09
- **Workaround / restriction:** Track bill-level settlement outside the app if needed; reports age FIFO.
- **Recommended correction:** Add payment-to-bill allocation with ledger references.
- **Owner / disposition:** Maintainer - Deferred capability (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future supplier-accounting release

## FIN-01 - Posted purchase returns cannot be reversed or voided

- **Status:** Deferred capability  |  **Severity:** Medium  |  **Priority:** P2  |  **Scope:** Original scope (ADR) / deferred from minimal approval
- **Description:** ADR-003 defines Posted -> Voided (authorised compensating stock + ledger). Not built in the approved minimal purchase-return scope.
- **Affected functionality:** Purchase returns
- **Source:** G-04 build (09-10 Dec 2026)  |  **Requirement/ADR:** ADR-003 lifecycle; G-04 approval
- **Impact:** business - A wrong purchase return cannot be corrected in-app.; technical - No Voided transition or compensating rows.
- **Evidence:** Run log G-04 summary
- **Workaround / restriction:** Verify quantity and receipt before posting; manager PIN required.
- **Recommended correction:** Implement authorised void with compensating stock and supplier-ledger rows.
- **Owner / disposition:** Maintainer - Deferred capability against ADR-003 (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future purchasing release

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

## SEC-5 - Secure deployment configuration not qualified

- **Status:** Deferred capability  |  **Severity:** Medium  |  **Priority:** P2  |  **Scope:** Original scope
- **Description:** Environment-specific secrets, deployment settings and production configuration need formal qualification (includes C1 D-SEC-3 docker-compose: Production environment, secrets from environment variables).
- **Affected functionality:** Deployment
- **Source:** Maintainer 10 Dec 2026; C1 D-SEC-3  |  **Requirement/ADR:** Deployment readiness
- **Impact:** business - Production deployment not yet qualified.; technical - Secret store / env handling to define.
- **Evidence:** docker-compose.yml
- **Workaround / restriction:** Development use only.
- **Recommended correction:** Deployment qualification with secret store.
- **Owner / disposition:** Maintainer - Carry forward into deployment qualification (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Deployment qualification

## DEF-01 - Windows installer and clean-machine installation qualification

- **Status:** Deferred capability  |  **Severity:** Medium  |  **Priority:** P2  |  **Scope:** Additional product evolution
- **Description:** Windows installer and clean-machine installation qualification. Planned downstream work, not a C4 implementation instruction.
- **Affected functionality:** Product readiness
- **Source:** Maintainer 10 Dec 2026 section F  |  **Requirement/ADR:** Downstream qualification
- **Impact:** business - Required before commercial rollout.; technical - -
- **Evidence:** -
- **Workaround / restriction:** Development/demonstration use only.
- **Recommended correction:** Plan in future phases.
- **Owner / disposition:** Maintainer - Deferred; keep visible at handover.
- **Deployment applicability:** Standalone; Hybrid  |  **Future phase / gate:** Downstream qualification

## DEF-02 - Physical barcode scanner and receipt-printer certification

- **Status:** Deferred capability  |  **Severity:** Medium  |  **Priority:** P2  |  **Scope:** Additional product evolution
- **Description:** Physical barcode scanner and receipt-printer certification. Planned downstream work, not a C4 implementation instruction.
- **Affected functionality:** Product readiness
- **Source:** Maintainer 10 Dec 2026 section F  |  **Requirement/ADR:** Downstream qualification
- **Impact:** business - Required before commercial rollout.; technical - -
- **Evidence:** -
- **Workaround / restriction:** Development/demonstration use only.
- **Recommended correction:** Plan in future phases.
- **Owner / disposition:** Maintainer - Deferred; keep visible at handover.
- **Deployment applicability:** Standalone; Hybrid  |  **Future phase / gate:** Downstream qualification

## DEF-03 - Multi-counter operational qualification

- **Status:** Deferred capability  |  **Severity:** Medium  |  **Priority:** P2  |  **Scope:** Additional product evolution
- **Description:** Multi-counter operational qualification. Planned downstream work, not a C4 implementation instruction.
- **Affected functionality:** Product readiness
- **Source:** Maintainer 10 Dec 2026 section F  |  **Requirement/ADR:** Downstream qualification
- **Impact:** business - Required before commercial rollout.; technical - -
- **Evidence:** -
- **Workaround / restriction:** Development/demonstration use only.
- **Recommended correction:** Plan in future phases.
- **Owner / disposition:** Maintainer - Deferred; keep visible at handover.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Downstream qualification

## DEF-04 - Backup and restoration qualification

- **Status:** Deferred capability  |  **Severity:** Medium  |  **Priority:** P2  |  **Scope:** Additional product evolution
- **Description:** Backup and restoration qualification. Planned downstream work, not a C4 implementation instruction.
- **Affected functionality:** Product readiness
- **Source:** Maintainer 10 Dec 2026 section F  |  **Requirement/ADR:** Downstream qualification
- **Impact:** business - Required before commercial rollout.; technical - -
- **Evidence:** -
- **Workaround / restriction:** Development/demonstration use only.
- **Recommended correction:** Plan in future phases.
- **Owner / disposition:** Maintainer - Deferred; keep visible at handover.
- **Deployment applicability:** Standalone; Hybrid  |  **Future phase / gate:** Downstream qualification

## DEF-05 - Customer environment and production deployment readiness

- **Status:** Deferred capability  |  **Severity:** Medium  |  **Priority:** P2  |  **Scope:** Additional product evolution
- **Description:** Customer environment and production deployment readiness. Planned downstream work, not a C4 implementation instruction.
- **Affected functionality:** Product readiness
- **Source:** Maintainer 10 Dec 2026 section F  |  **Requirement/ADR:** Downstream qualification
- **Impact:** business - Required before commercial rollout.; technical - -
- **Evidence:** -
- **Workaround / restriction:** Development/demonstration use only.
- **Recommended correction:** Plan in future phases.
- **Owner / disposition:** Maintainer - Deferred; keep visible at handover.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Downstream qualification

## DEF-06 - Supervised real-shop pilot

- **Status:** Deferred capability  |  **Severity:** Medium  |  **Priority:** P2  |  **Scope:** Additional product evolution
- **Description:** Supervised real-shop pilot. Planned downstream work, not a C4 implementation instruction.
- **Affected functionality:** Product readiness
- **Source:** Maintainer 10 Dec 2026 section F  |  **Requirement/ADR:** Downstream qualification
- **Impact:** business - Required before commercial rollout.; technical - -
- **Evidence:** -
- **Workaround / restriction:** Development/demonstration use only.
- **Recommended correction:** Plan in future phases.
- **Owner / disposition:** Maintainer - Deferred; keep visible at handover.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Downstream qualification

## DEF-07 - Centralised cloud management and multi-branch operations

- **Status:** Deferred capability  |  **Severity:** Medium  |  **Priority:** P2  |  **Scope:** Additional product evolution
- **Description:** Centralised cloud management and multi-branch operations. Planned downstream work, not a C4 implementation instruction.
- **Affected functionality:** Product readiness
- **Source:** Maintainer 10 Dec 2026 section F  |  **Requirement/ADR:** Downstream qualification
- **Impact:** business - Required before commercial rollout.; technical - -
- **Evidence:** -
- **Workaround / restriction:** Development/demonstration use only.
- **Recommended correction:** Plan in future phases.
- **Owner / disposition:** Maintainer - Deferred; keep visible at handover.
- **Deployment applicability:** Cloud; Hybrid  |  **Future phase / gate:** Downstream qualification

## DEF-08 - Local-to-cloud synchronisation and distributed transaction consistency

- **Status:** Deferred capability  |  **Severity:** Medium  |  **Priority:** P2  |  **Scope:** Additional product evolution
- **Description:** Local-to-cloud synchronisation and distributed transaction consistency. Planned downstream work, not a C4 implementation instruction.
- **Affected functionality:** Product readiness
- **Source:** Maintainer 10 Dec 2026 section F  |  **Requirement/ADR:** Downstream qualification
- **Impact:** business - Required before commercial rollout.; technical - -
- **Evidence:** -
- **Workaround / restriction:** Development/demonstration use only.
- **Recommended correction:** Plan in future phases.
- **Owner / disposition:** Maintainer - Deferred; keep visible at handover.
- **Deployment applicability:** Hybrid  |  **Future phase / gate:** Downstream qualification

## DEF-09 - Remaining inherited C0-C3 defects or limitations not formally resolved

- **Status:** Deferred capability  |  **Severity:** Medium  |  **Priority:** P2  |  **Scope:** Additional product evolution
- **Description:** Remaining inherited C0-C3 defects or limitations not formally resolved. Planned downstream work, not a C4 implementation instruction.
- **Affected functionality:** Product readiness
- **Source:** Maintainer 10 Dec 2026 section F  |  **Requirement/ADR:** Downstream qualification
- **Impact:** business - Required before commercial rollout.; technical - -
- **Evidence:** -
- **Workaround / restriction:** Development/demonstration use only.
- **Recommended correction:** Plan in future phases.
- **Owner / disposition:** Maintainer - Deferred; keep visible at handover.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Downstream qualification
