// W2 slice 6b (NR-09, DEC-02 default): hand-off from an estimate to the billing screen.
// The estimate page stores the chosen lines; the billing screen takes them once and builds cart
// lines that keep the estimate's quantity, unit, rate and price. The server checks all of it again
// and refuses a line that is already on another bill.
import type { CartItem, SellableProductSearchResult } from '../../types/billing';
import type { EstimateLine } from '../../types/estimates';

export const ESTIMATE_TO_BILL_KEY = 'p23.estimateToBill';

export interface EstimateToBill {
  estimateId: string;
  estimateNumber: string;
  lines: EstimateLine[];
}

export function sendToBill(data: EstimateToBill): void {
  try { sessionStorage.setItem(ESTIMATE_TO_BILL_KEY, JSON.stringify(data)); } catch { /* storage off */ }
}

// Read once: the hand-off is removed so a reload does not load the lines again.
export function takeFromEstimate(): EstimateToBill | null {
  try {
    const raw = sessionStorage.getItem(ESTIMATE_TO_BILL_KEY);
    if (!raw) return null;
    sessionStorage.removeItem(ESTIMATE_TO_BILL_KEY);
    const data = JSON.parse(raw) as EstimateToBill;
    return data && Array.isArray(data.lines) && data.lines.length > 0 ? data : null;
  } catch {
    return null;
  }
}

// Lines that can still be billed.
export function openLines(lines: EstimateLine[]): EstimateLine[] {
  return lines.filter((l) => !l.convertedSaleId);
}

// Builds the cart line. stock is the item found by its SKU now (for stock on hand and tax flags).
export function toCartItem(line: EstimateLine, estimateNumber: string, stock: SellableProductSearchResult): CartItem {
  return {
    productVariantId: line.productVariantId,
    productId: line.productId,
    productName: line.productName,
    sku: line.sku,
    size: stock.size,
    color: stock.color,
    sellingPrice: stock.sellingPrice,
    gstRate: line.gstRate,
    isTaxInclusive: line.taxInclusive,
    quantityAvailable: stock.quantityAvailable,
    quantity: line.quantity,
    rateSlot: line.rateSlot ?? undefined,
    rateUnitPrice: line.unitPrice,
    rateName: line.rateName ?? undefined,
    unitId: line.unitId ?? undefined,
    unitCode: line.enteredUnitCode ?? undefined,
    unitFactor: line.enteredUnitFactor ?? undefined,
    enteredQuantity: line.enteredQuantity ?? undefined,
    estimateLineId: line.lineId,
    estimateNumber,
  };
}
