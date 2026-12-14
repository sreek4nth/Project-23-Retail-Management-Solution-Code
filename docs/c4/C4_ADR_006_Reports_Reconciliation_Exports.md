# ADR 006 - C4 Phase F: Reports, Reconciliation, and Exports

**Status:** Proposed (design); implementation partial, see Implementation Status  
**Date:** 2026-11-16  
**Phase:** C4 Phase F  
**Related:** ADR 001 (Costing Model), ADR 003 (Supplier Bills & AP Ledger), ADR 004 (Customer Credit & Store Credit), ADR 005 (Shifts, Cash Close, Business Day), FD-09 (Reports & Reconciliation), VAL-REPORT-01 to 04, VAL-SEC-01 & 02  

---

## 1. Context and Scope

In C4, operational shop data must be aggregated into reconciliation and statutory/management views without destructive edits or retroactive master-cost rewrites. Reports must derive strictly from immutable posted documents and ledgers.

Exports (CSV/tabular) present a known vulnerability surface: **CSV / Spreadsheet Formula Injection** (CWE-1236). If user-supplied fields (customer names, notes, references, item names, barcodes) start with formula trigger characters (`=`, `+`, `-`, `@`, `\t`, `\r`), spreadsheet engines such as Excel or Calc can execute arbitrary commands or leak data. Furthermore, numeric identifiers with leading zeros (e.g. barcodes `00123`) must not be truncated to numbers (`123`).

## 2. Decisions

### D1 - Formula-Injection Protection (CSV Sanitization)
All exported text fields must pass through `CsvSanitizer.Sanitize(string? text)`:
- If a string starts with `=`, `+`, `-`, `@`, `\t`, or `\r`, prepend a single quote `'`.
- If a string contains quotes, commas, or newlines, enclose in double quotes and escape internal quotes by doubling them (`""`) per RFC 4180.
- Leading-zero preservation: Barcodes, GSTINs, phone numbers, and reference numbers are formatted to prevent spreadsheet applications from stripping leading zeroes.

### D2 - Permissioned Access
All report and export endpoints are role-gated:
- Only `StoreManager`, `BoutiqueOwner`, and `SuperAdmin` may access financial reports, party balances, and CSV exports (`PolicyNames.RequireManager` or `PolicyNames.RequireOwner`).
- Cashiers are forbidden from accessing financial margins, master valuations, and full ledger exports.

### D3 - Report Definitions
1. **Tax & HSN Summary Report (`/api/reports/tax`)**:
   - Aggregates `TaxableTotal`, `GstTotal`, CGST, SGST from `Sale` and `SaleReturn` posted snapshots for the business-date range.
2. **Customer Balances & Ageing (`/api/reports/customer-balances`)**:
   - Total outstanding due derived from `SUM(CustomerLedger.AmountDelta)`.
   - Ageing buckets: Current (0-30 days), 31-60 days, 61-90 days, 90+ days based on unpaid debit `PostedAt`.
3. **Supplier Payables (`/api/reports/supplier-payables`)**:
   - Total outstanding payable derived from `SUM(SupplierLedger.AmountDelta)`.
4. **Inventory Valuation & Margin (`/api/reports/valuation-margin`)**:
   - Valuation: `ProductVariant` sellable stock × current weighted average cost, plus separate damaged/quarantined stock valuation (DEC-10).
   - Margin: historical margin based strictly on sale-time cost snapshots from `SalesInventoryMovement`, never recomputed retroactively when average cost changes.
5. **Reconciliation Export (`/api/reconciliation/daily/export`)**:
   - Generates sanitized CSV of the 20 lines from `DailyReconciliationReport`.

---

## 3. Handlers and Controllers

- `Features/Reports/Tax/GetTaxReport_Handler.cs`
- `Features/Reports/PartyBalances/GetCustomerBalancesReport_Handler.cs`
- `Features/Reports/PartyBalances/GetSupplierPayablesReport_Handler.cs`
- `Features/Reports/Valuation/GetValuationAndMarginReport_Handler.cs`
- `Common/Export/CsvSanitizer.cs`
- `Common/Export/CsvExporter.cs`
- `Controllers/ReportsController.cs` (extended with new report and export actions)

## Implementation Status (2026-11-17)

| Component | Status | Evidence |
|-----------|--------|----------|
| CsvSanitizer (CWE-1236 protection, RFC 4180) | Implemented, tested | e445162, FormatIdentifier bypass fixed |
| CsvExporter (incl. identifier-column overload) | Implemented | e28b9c9, 3841a8e, 7 dedicated tests |
| Tax/HSN report + GET api/reports/tax-hsn | Implemented, tested | e28b9c9, 4 tests |
| Customer balances report (allocation-based ageing) | Implemented, tested | 06f599a, d83fb0d, 5 tests |
| Supplier payables report | Implemented, tested | 0f5a947, efb0002, 4 tests incl. unbilled-receipt separation |
| Inventory valuation report | Implemented, tested | d768f85, 3 tests |
| Margin report | Implemented, tested | 9b092e3, 6 tests; reviewed only by tests, not read-through |

Full suite at efb0002: 292 tests passing. Status is Implemented-Unverified: golden-day reconciliation (Phase G) and reviewer sign-off (Phase H) are not done.

### Known gaps

- Exchange margin unavailable: exchange snapshots are not persisted on ExchangeTransaction.
- No sale void/cancel exists yet; the tax report cannot exclude voided sales until it does.
- The existing Sales report mixes tax into GrossRevenue (left unchanged to protect C1-C3 behaviour).
- New report endpoints have handler tests only, no HTTP-level tests (auth, wrong-tenant, export denial).
- Customer-balances CSV does not yet include the UnagedBalance column.
- Reconciliation CSV export action is not verified.
- Warnings: NU1903 (Microsoft.OpenApi), CS0108 (CreditLimitsController.Request).
