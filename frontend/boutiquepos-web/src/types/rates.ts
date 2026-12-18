// W1 slice 7a: matches /api/products/{productId}/variants/{variantId}/rates.
export interface VariantRate {
  slot: number; // 1 to 5
  price: number | null; // null = no rate in this slot
}

export interface VariantRateChange {
  slot: number;
  oldPrice: number | null;
  newPrice: number | null;
  changedByUserId: string;
  changedByName: string | null;
  changedAt: string;
}

// W1 slice 7b: GET .../rates/price-history (newest first, quantities in the base unit).
export interface SoldPrice {
  date: string; // yyyy-MM-dd
  invoiceNumber: string | null;
  customerId: string | null;
  customerName: string;
  quantity: number;
  unitPrice: number;
  lineDiscountAmount: number;
  taxInclusive: boolean;
}

export interface BoughtPrice {
  date: string;
  source: string; // "Goods receipt" or "Stock entry"
  reference: string | null;
  supplierId: string | null;
  supplierName: string | null;
  quantity: number;
  unitCost: number;
}

export interface PriceHistory {
  sold: SoldPrice[];
  bought: BoughtPrice[];
}
