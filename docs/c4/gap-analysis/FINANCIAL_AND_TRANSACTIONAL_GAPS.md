# Financial and transactional gaps

Section A of the maintainer decision (10 Dec 2026).

Entries: 9. Authoritative register: `GAP_REGISTER.csv` (same IDs).

## G-06 - Supplier ledger BalanceAfter not authoritative

- **Status:** Accepted known limitation  |  **Severity:** Low  |  **Priority:** P3  |  **Scope:** Original scope
- **Description:** PostSupplierBill and ApproveSupplierBillDiscrepancy write supplier_ledgers.BalanceAfter = 0 on BillPosted rows; RecordSupplierPayment writes a computed running balance. The column is therefore inconsistent.
- **Affected functionality:** Supplier ledger rows; any consumer reading BalanceAfter
- **Source:** C4 final run Step 2 source review (08 Dec 2026)  |  **Requirement/ADR:** ADR-003 supplier ledger; VAL-TRADE-05
- **Impact:** business - None today: all screens and reports use SUM(AmountDelta).; technical - Misleading column for future consumers/exports.
- **Evidence:** C4_GAP_ANALYSIS_REGISTER.md G-06; GetSupplierPayablesReport_Handler uses SUM
- **Workaround / restriction:** Do not use BalanceAfter as the supplier balance; use SUM(AmountDelta).
- **Recommended correction:** Populate consistently or drop the column.
- **Owner / disposition:** Maintainer - Document for future correction (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future financial data-quality cycle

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

## G-13 - Cash-movement reason 'Supplier payment' does not reduce the payable

- **Status:** Accepted known limitation  |  **Severity:** Medium  |  **Priority:** P2  |  **Scope:** Original scope
- **Description:** The shift cash-movement reason named Supplier Payment records a drawer outflow but does not write a supplier-ledger payment.
- **Affected functionality:** My Shift cash movements; supplier payables
- **Source:** C4 final run Step 3 (08 Dec 2026)  |  **Requirement/ADR:** ADR-005 cash movements; VAL-TRADE-08
- **Impact:** business - Operator could pay a supplier from the drawer and leave the payable unchanged.; technical - Two unconnected paths for one business event.
- **Evidence:** C4_GAP_ANALYSIS_REGISTER.md G-13; run log B.9
- **Workaround / restriction:** Operator guidance: settle suppliers only through Suppliers -> Record Payment (Cash requires an open shift and is counted in the drawer).
- **Recommended correction:** Remove/rename the reason or route it through the supplier payment workflow.
- **Owner / disposition:** Maintainer - Document with operator guidance (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Pre-commercial operator-guidance gate

## G-19 - Supplier overpayment accepted; no payment reversal or advance management

- **Status:** Financial release blocker  |  **Severity:** High  |  **Priority:** P1  |  **Scope:** Original scope
- **Description:** Supplier payments exceeding outstanding payables are accepted without warning; supplier advances are not explicitly managed; incorrectly recorded supplier payments cannot be reversed in the application.
- **Affected functionality:** Supplier payments, supplier payables
- **Source:** C4 final run Part A.3.2 (09 Dec 2026)  |  **Requirement/ADR:** ADR-003; VAL-TRADE-05
- **Impact:** business - Payables can go negative (observed Final Supplier -676.00) with no correction path.; technical - Append-only ledger lacks a reversal movement for payments.
- **Evidence:** Run log A.3.2, G4.6, B.12d
- **Workaround / restriction:** Restricted use: verify outstanding balance before recording a payment; no in-app correction.
- **Recommended correction:** Overpayment warning/approval, explicit supplier-advance handling, authorised compensating payment reversal.
- **Owner / disposition:** Maintainer - Financial limitation requiring resolution or explicit restricted-use disposition before commercial deployment (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Commercial deployment release gate

## G-20 - Collection allocation treats CollectionReversal rows as new charges

- **Status:** Financial release blocker  |  **Severity:** High  |  **Priority:** P1  |  **Scope:** Original scope
- **Description:** The customer collection allocator can treat CollectionReversal ledger entries as new receivable debits, affecting allocation and ageing attribution.
- **Affected functionality:** Customer collections, receivable ageing, Customer Balances
- **Source:** C4 final run G-01 build (09 Dec 2026)  |  **Requirement/ADR:** VAL-TRADE-06; ADR-004
- **Impact:** business - Ageing buckets/allocation can be misattributed after a collection reversal; balance totals remain SUM-based.; technical - Allocator debit selection includes reversal rows.
- **Evidence:** C4_GAP_ANALYSIS_REGISTER.md G-20; RecordCollection_Command debit query
- **Workaround / restriction:** Avoid relying on ageing attribution for customers with reversed collections.
- **Recommended correction:** Exclude CollectionReversal (and reversed collections) from the debit set; add regression tests.
- **Owner / disposition:** Maintainer - Existing financial correctness gap; relationship to VAL-TRADE-06 retained (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Commercial deployment release gate

## G-21 - Over-limit credit always blocked (no exception-token issuer)

- **Status:** Accepted known limitation  |  **Severity:** Medium  |  **Priority:** P3  |  **Scope:** Original scope
- **Description:** CompleteSale/CheckCreditSale consume an ApprovalPurpose.CreditLimitException token but nothing issues one; the consuming check does not bind the token to customer or amount.
- **Affected functionality:** POS credit sale above available credit
- **Source:** C4 final run G-02 build (09 Dec 2026)  |  **Requirement/ADR:** ADR-004 D4; VAL-TRADE-06
- **Impact:** business - Fail-closed: over-limit credit cannot be authorised in-app.; technical - Token-consumption contract needs review before enabling exceptions.
- **Evidence:** Run log G2.2; C4_GAP_ANALYSIS_REGISTER.md G-21
- **Workaround / restriction:** Raise the approved credit limit through the limit workflow.
- **Recommended correction:** Manager-PIN issuer bound to customer + projected exposure; review consumer binding.
- **Owner / disposition:** Maintainer - Accept current fail-closed behaviour; defer exception capability (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future credit release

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

## FIN-02 - Exchange margin/reporting exclusions

- **Status:** Accepted known limitation  |  **Severity:** Medium  |  **Priority:** P3  |  **Scope:** Original scope
- **Description:** The Margin report excludes exchanges because the exchange workflow does not persist the required return and replacement financial snapshots; the exclusion is disclosed on the report.
- **Affected functionality:** Margin report, exchange reporting
- **Source:** ADR-006 known limitation; final run D/E  |  **Requirement/ADR:** ADR-006; ADR-007; VAL-REPORT-04
- **Impact:** business - Total margin is blank when exchanges occur in the range.; technical - Missing exchange snapshots.
- **Evidence:** Margin report basis text; MarginReport_Tests
- **Workaround / restriction:** Read known-cost margin; exchanges counted separately.
- **Recommended correction:** Persist exchange snapshots; include exchanges in margin.
- **Owner / disposition:** Maintainer - Accept demonstrated exchange settlement scope; preserve reporting limitation (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future reporting release

## FIN-03 - Unknown inventory cost stored as zero in cost-value columns

- **Status:** Accepted known limitation  |  **Severity:** Medium  |  **Priority:** P3  |  **Scope:** Original scope
- **Description:** Sale posting writes TotalCostValue = COALESCE(AverageCost,0) x qty and stock dispositions use AverageCost ?? 0, so rows with unknown cost carry 0 instead of NULL. Reports now treat a row without AverageCost as unknown (final run fix). Stock entered by Stock Entry before the G-22 fix (e.g. FINAL-CAP in the c4-final dev tenant) keeps unknown cost.
- **Affected functionality:** inventory_stocks cost columns; valuation and margin
- **Source:** Final run B.12f (10 Dec 2026)  |  **Requirement/ADR:** ADR-001 costing; ADR-006 'unknown not estimated'
- **Impact:** business - None on reports after the fix; raw data can mislead other consumers.; technical - Data representation differs from intent (NULL vs 0).
- **Evidence:** InventoryValuationReport_Tests.NoAverageCost_StoredZeroValue_IsStillUnknown; CompleteSale_CostLayerTests asserts the stored 0
- **Workaround / restriction:** Use the reports, which treat missing AverageCost as unknown.
- **Recommended correction:** Store NULL for unknown cost values; migrate existing rows.
- **Owner / disposition:** Maintainer - Preserve current reporting treatment; record data-representation limitation (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Future costing data-quality cycle
