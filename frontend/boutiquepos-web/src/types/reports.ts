// src/types/reports.ts
// Phase 6 — TypeScript types for all reporting endpoints.
// Matches the C# response DTOs exactly.

// ── 6.1 Dashboard ─────────────────────────────────────────────────────────────

export interface DashboardSummary {
  totalActiveProducts:  number;
  totalActiveCustomers: number;

  todaySales:        number;
  todayInvoiceCount: number;

  weekSales:        number;
  weekInvoiceCount: number;

  monthSales:        number;
  monthInvoiceCount: number;

  lowStockAlertCount: number;

  monthReturnCount: number;
  monthReturnValue: number;
  monthNetSales:    number;
  // W5.1-0a (GAP-W5-001): the sales and return figures cover only the user's granted shops.
  limitedToYourShops?: boolean;
}

// ── 6.2 Sales Report ──────────────────────────────────────────────────────────

export interface PaymentModeSplit {
  paymentMode: string;
  count:       number;
  amount:      number;
}

export interface SalesReportPeriodRow {
  periodLabel:   string;
  invoiceCount:  number;
  grossRevenue:  number;
  totalDiscount: number;
  totalTax:      number;
  returnValue:   number;
  netSales:      number;
}

export interface SalesReport {
  fromDate:        string;
  toDate:          string;
  groupBy:         string;
  invoiceCount:    number;
  grossRevenue:    number;
  totalDiscount:   number;
  totalTax:        number;
  returnValue:     number;
  returnCount:     number;
  netSales:        number;
  paymentSplit:    PaymentModeSplit[];
  periodBreakdown: SalesReportPeriodRow[];
}

// ── 6.3 Inventory — Stock Movement ───────────────────────────────────────────

export interface StockMovementSummaryItem {
  productVariantId: string;
  productName:      string;
  sku:              string;
  size?:            string;
  color?:           string;
  categoryName:     string;
  currentStockOnHand: number;
  unitsStockIn:     number;
  unitsAdjusted:    number;
  unitsSoldOut:     number;
  unitsReturnedIn:  number;
  netMovement:      number;
}

export interface StockMovementSummaryResponse {
  fromDate?: string;
  toDate?:   string;
  items:     StockMovementSummaryItem[];
}

// ── 6.4 Product Analytics ─────────────────────────────────────────────────────

export interface ProductPerformanceItem {
  productId:       string;
  productName:     string;
  productCode:     string;
  categoryName:    string;
  unitsSold:       number;
  unitsReturned:   number;
  netUnitsSold:    number;
  grossRevenue:    number;
  returnValue:     number;
  netRevenue:      number;
  revenueSharePct: number;
}

export interface CategoryPerformanceItem {
  categoryId:      string;
  categoryName:    string;
  productCount:    number;
  unitsSold:       number;
  grossRevenue:    number;
  netRevenue:      number;
  revenueSharePct: number;
}

export interface VariantPerformanceItem {
  productVariantId: string;
  productName:      string;
  sku:              string;
  size?:            string;
  color?:           string;
  unitsSold:        number;
  netUnitsSold:     number;
  netRevenue:       number;
}

export interface ProductAnalyticsResponse {
  fromDate:            string;
  toDate:              string;
  topProducts:         ProductPerformanceItem[];
  slowProducts:        ProductPerformanceItem[];
  categoryPerformance: CategoryPerformanceItem[];
  variantPerformance:  VariantPerformanceItem[];
}

// ── 6.5 Customer Analytics ───────────────────────────────────────────────────

export interface CustomerAnalyticsItem {
  customerId:          string;
  customerName:        string;
  mobileNumber:        string;
  invoiceCount:        number;
  totalSpend:          number;
  averageInvoiceValue: number;
  lastPurchaseDate:    string;
  isRepeat:            boolean;
}

export interface CustomerAnalyticsResponse {
  fromDate:                    string;
  toDate:                      string;
  totalCustomersWithPurchases: number;
  repeatCustomerCount:         number;
  topCustomers:                CustomerAnalyticsItem[];
  repeatCustomers:             CustomerAnalyticsItem[];
}
// ── C4 follow-up: Margin, Tax/HSN, Customer Balances, Supplier Payables ──────
// These 4 endpoints existed on the backend with zero frontend wiring (C4
// review, Section C). Types match the C# response DTOs exactly, same as above.

export interface MarginReport {
  fromDate:                      string;
  toDate:                        string;
  netTaxableRevenue:             number | null;
  knownCostTaxableRevenue:       number;
  knownCostOfGoodsSold:          number;
  knownCostMargin:               number;
  totalMargin:                   number | null;
  unknownCostLineCount:          number;
  unknownTaxableReturnLineCount: number;
  excludedExchangeCount:         number;
  basis:                         string;
  exchangeNote:                  string;
}

export interface TaxHsnRow {
  hsnCode:       string;
  gstRate:       number;
  quantity:      number;
  lineCount:     number;
  taxableAmount: number;
  gstAmount:     number;
  lineAmount:    number;
}

export interface TaxHsnReport {
  fromDate:           string;
  toDate:              string;
  basis:               string;
  rows:                TaxHsnRow[];
  totalTaxableAmount:  number;
  totalGstAmount:      number;
  totalLineAmount:     number;
  // C4 final run (B.12): returns netted (ADR-006 D3); exceptions counted, not estimated.
  returnLineCount?:           number;
  unknownTaxReturnLineCount?: number;
  excludedExchangeCount?:     number;
}

export interface CustomerBalanceRow {
  customerId:        string;
  name:              string;
  mobileNumber:      string;
  postedBalance:     number;
  pendingAuthorized: number;
  approvedLimit:     number | null;
  overLimit:         boolean;
  age0To30:          number;
  age31To60:         number;
  age61To90:         number;
  age90Plus:         number;
  unagedBalance:     number;
}

export interface CustomerBalancesReport {
  asOfUtc:               string;
  basis:                 string;
  rows:                  CustomerBalanceRow[];
  totalPostedBalance:    number;
  totalPendingAuthorized: number;
  // W4 slice 1: the entity shown (null = consolidated) and the total of each legal entity.
  legalEntityId?:        string | null;
  entities?:             EntityTotal[];
}

export interface EntityTotal {
  legalEntityId: string | null;
  name:          string;
  total:         number;
}

export interface SupplierPayableRow {
  supplierId:           string;
  supplierCode:         string;
  name:                 string;
  payableBalance:       number;
  unbilledReceiptValue: number;
  age0To30:             number;
  age31To60:            number;
  age61To90:            number;
  age90Plus:            number;
}

export interface SupplierPayablesReport {
  asOfUtc:                   string;
  basis:                     string;
  rows:                      SupplierPayableRow[];
  totalPayable:              number;
  totalUnbilledReceiptValue: number;
  legalEntityId?:            string | null; // W4 slice 1
  entities?:                 EntityTotal[];
}

// C4 final run (B.12): GET /api/reports/inventory-valuation (ADR-006 D3.4).
export interface InventoryValuationRow {
  productVariantId:    string;
  sku:                 string;
  productName:         string;
  sellableQuantity:    number;
  averageCost:         number | null;
  sellableValue:       number | null;
  damagedQuantity:     number;
  damagedValue:        number | null;
  quarantinedQuantity: number;
  quarantinedValue:    number | null;
  writtenOffQuantity:  number;
  writtenOffValue:     number | null;
  costKnown:           boolean;
}

export interface InventoryValuationReport {
  asOfUtc:               string;
  basis:                 string;
  rows:                  InventoryValuationRow[];
  totalSellableValue:    number;
  totalDamagedValue:     number;
  totalQuarantinedValue: number;
  totalWrittenOffValue:  number;
  unknownCostRowCount:   number;
}
