// W5 slice 2 (W5-02; NR-20): business reports with shop / legal entity / whole-group scope.
// Matches /api/business-reports/*. Cost and margin are null when the user may not see cost.
export type ReportScopeKind = 'Shop' | 'Entity' | 'Group';

export interface ReportScopeParams {
  scope: ReportScopeKind;
  shopId?: string;
  legalEntityId?: string;
  from: string;   // yyyy-MM-dd
  to: string;
}

export interface ReportShop {
  shopId: string;
  code: string;
  name: string;
  legalEntityId: string;
  entityName: string;
  isMain: boolean;
}

export interface ReportScopeInfo {
  scope: string;
  label: string;
  shops: ReportShop[];
  onlyYourShops: boolean;
  from: string;
  to: string;
  dateBasis: string;
  costShown: boolean;
  notes: string[];
}

export interface BusinessSummaryRow {
  period: string;
  start: string;
  end: string;
  bills: number;
  salesTaxable: number;
  salesGst: number;
  salesTotal: number;
  returns: number;
  returnsTaxable: number;
  returnsRefund: number;
  netTaxable: number;
  purchaseBills: number;
  purchaseSubTotal: number;
  purchaseTax: number;
  purchaseTotal: number;
}

export interface BusinessSummary {
  scopeInfo: ReportScopeInfo;
  period: 'day' | 'month';
  rows: BusinessSummaryRow[];
  total: BusinessSummaryRow;
}

export type ItemDimension = 'brand' | 'category' | 'product';
export type ItemSort = 'quantity' | 'value' | 'margin';

export interface ItemReportRow {
  key: string | null;
  name: string;
  code: string | null;
  bills: number;
  soldQuantity: number;
  returnedQuantity: number;
  netQuantity: number;
  soldTaxable: number;
  returnedTaxable: number;
  netTaxable: number;
  netCost: number | null;
  margin: number | null;
  marginPercent: number | null;
  linesWithoutCost: number;
}

export interface ItemReport {
  scopeInfo: ReportScopeInfo;
  dimension: ItemDimension;
  sortBy: ItemSort;
  top: number;
  totalRows: number;
  rows: ItemReportRow[];
  total: ItemReportRow;
}

export interface PurchaseReportRow {
  supplierId: string;
  supplierName: string;
  bills: number;
  subTotal: number;
  tax: number;
  total: number;
}

export interface PurchaseReport {
  scopeInfo: ReportScopeInfo;
  top: number;
  totalRows: number;
  rows: PurchaseReportRow[];
  total: PurchaseReportRow;
}

export type StockDimension = 'place' | 'brand' | 'category';

export interface StockReportRow {
  key: string;
  name: string;
  shopCode: string | null;
  items: number;
  quantity: number;
  itemsBelowZero: number;
  value: number | null;
}

export interface StockReport {
  scopeInfo: ReportScopeInfo;
  dimension: StockDimension;
  totalRows: number;
  rows: StockReportRow[];
  total: StockReportRow;
}

export type DocumentKind = 'sales' | 'returns' | 'purchases';

export interface ReportDocumentRow {
  kind: 'sale' | 'return' | 'purchase';
  id: string;
  number: string;
  date: string;
  shopId: string | null;
  party: string | null;
  taxable: number;
  tax: number;
  total: number;
}

export interface ReportDocuments {
  scopeInfo: ReportScopeInfo;
  kind: DocumentKind;
  page: number;
  pageSize: number;
  totalCount: number;
  rows: ReportDocumentRow[];
}

/** What a drill-down asks for (the scope and dates come from the page). */
export interface DocumentFilter {
  kind: DocumentKind;
  title: string;
  brandId?: string;
  categoryId?: string;
  productId?: string;
  supplierId?: string;
  /** A summary row narrows the dates to its own day or month. */
  from?: string;
  to?: string;
}
