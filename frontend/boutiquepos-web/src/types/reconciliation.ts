// src/types/reconciliation.ts
// C4 review Section C: daily reconciliation existed on the backend
// (GET /api/reconciliation/daily) with no frontend screen at all.

export interface DailyReconciliationLine {
  name:    string;
  amount:  number;
  source:  string;
  notes?:  string | null;
}

export interface DailyReconciliationReport {
  businessDate: string;
  storeId:      string;
  timezoneId:   string;
  cutoffLocal:  string;
  generatedAtUtc: string;

  lines: DailyReconciliationLine[];

  openingFloat:            number;
  cashSales:               number;
  refundCash:               number;
  collectionCash:          number;
  collectionNonCash:       number;
  supplierPaymentCash:     number;
  paidIn:                  number;
  paidOut:                 number;
  expectedCash:            number;
  countedCash:             number;
  variance:                number;
  creditSalesToday:        number;
  storeCreditRedeemedToday: number;
  collectionsOfOldDues:    number;
  reversalsToday:          number;
  approvalsConsumedToday:  number;
  salesNet:                number;
  salesTax:                number;
  salesGross:              number;
  returnsNet:              number;
  returnsTax:              number;
  returnsGross:            number;
  netRevenue:              number;
  netTax:                  number;
  netTrade:                number;
  voidedSalesCount:        number;
  voidedSalesGross:        number;
}
