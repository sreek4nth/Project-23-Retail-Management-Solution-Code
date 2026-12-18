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
