export type DiscountType = 'Percentage' | 'Fixed';

export interface SaleLineCalcInput {
  productVariantId: string;
  quantity: number;
  unitPrice: number;
  gstRate: number;
  taxInclusive: boolean;
  lineDiscountType?: DiscountType;
  lineDiscountValue?: number;
}

export interface SaleLineCalcResult {
  productVariantId: string;
  quantity: number;
  lineSubtotal: number;
  lineDiscountAmount: number;
  taxableAmount: number;
  gstRate: number;
  gstAmount: number;
  lineTotal: number;
  taxInclusive: boolean;
}

export interface SaleCalculationResult {
  lines: SaleLineCalcResult[];
  subTotal: number;
  itemDiscountTotal: number;
  invoiceDiscountAmount: number;
  taxableTotal: number;
  gstTotal: number;
  grandTotal: number;
}

const round2 = (n: number) => Math.round((n + Number.EPSILON) * 100) / 100;
const clamp = (n: number, min: number, max: number) => Math.min(Math.max(n, min), max);

export function calculateLineDiscountAmount(
  lineSubtotal: number,
  discountType?: DiscountType,
  discountValue?: number
): number {
  if (!discountType || !discountValue || discountValue <= 0) return 0;

  const amount =
    discountType === 'Percentage'
      ? lineSubtotal * (clamp(discountValue, 0, 100) / 100)
      : discountValue;

  return clamp(amount, 0, lineSubtotal);
}

/**
 * Mirrors the backend SaleCalculator.CalculateSale exactly (decimal quantities,
 * per-line inclusive/exclusive tax, proportional invoice-discount allocation
 * with residual-to-largest-line). This is a PREVIEW ONLY - the server
 * recalculates authoritatively at checkout and is never overridden by this output.
 */
export function calculateSale(
  lines: SaleLineCalcInput[],
  invoiceDiscountType?: DiscountType,
  invoiceDiscountValue?: number
): SaleCalculationResult {
  // Step 1: per-line gross subtotal
  const grossByLine = new Map<string, number>();
  for (const line of lines) {
    grossByLine.set(line.productVariantId, round2(line.quantity * line.unitPrice));
  }

  // Step 2: line-level discount
  const lineDiscountByLine = new Map<string, number>();
  for (const line of lines) {
    const gross = grossByLine.get(line.productVariantId)!;
    lineDiscountByLine.set(
      line.productVariantId,
      round2(calculateLineDiscountAmount(gross, line.lineDiscountType, line.lineDiscountValue))
    );
  }

  // Step 3: after line discount
  const afterLineDiscountByLine = new Map<string, number>();
  for (const line of lines) {
    const id = line.productVariantId;
    afterLineDiscountByLine.set(id, round2(grossByLine.get(id)! - lineDiscountByLine.get(id)!));
  }

  // Step 4: invoice-level discount
  const invoiceDiscountBasis = round2(
    [...afterLineDiscountByLine.values()].reduce((a, b) => a + b, 0)
  );
  const invoiceDiscountAmount = round2(
    calculateLineDiscountAmount(invoiceDiscountBasis, invoiceDiscountType, invoiceDiscountValue)
  );

  // Step 5: proportional allocation with residual-to-largest-line
  const allocations = new Map<string, number>();
  if (invoiceDiscountAmount === 0 || afterLineDiscountByLine.size === 0) {
    for (const id of afterLineDiscountByLine.keys()) allocations.set(id, 0);
  } else {
    let allocated = 0;
    for (const [id, amount] of afterLineDiscountByLine) {
      const share = round2(invoiceDiscountAmount * (amount / invoiceDiscountBasis));
      allocations.set(id, share);
      allocated += share;
    }

    const residual = round2(invoiceDiscountAmount - allocated);
    if (residual !== 0) {
      let largestId: string | null = null;
      let largestVal = -1;
      for (const [id, val] of afterLineDiscountByLine) {
        if (val > largestVal) {
          largestVal = val;
          largestId = id;
        }
      }
      if (largestId !== null) {
        allocations.set(largestId, round2(allocations.get(largestId)! + residual));
      }
    }
  }

  // Step 6: split each line into net + tax (inclusive vs exclusive)
  const resultLines: SaleLineCalcResult[] = [];
  for (const line of lines) {
    const id = line.productVariantId;
    const afterLine = afterLineDiscountByLine.get(id)!;
    const allocatedDiscount = allocations.get(id)!;
    const amountAfterAllDiscounts = round2(afterLine - allocatedDiscount);
    const rate = line.gstRate;

    let net: number;
    let tax: number;

    if (line.taxInclusive && rate > 0) {
      const divisor = 1 + rate / 100;
      net = round2(amountAfterAllDiscounts / divisor);
      tax = round2(amountAfterAllDiscounts - net);
    } else {
      net = amountAfterAllDiscounts;
      tax = round2(net * (rate / 100));
    }

    resultLines.push({
      productVariantId: id,
      quantity: line.quantity,
      lineSubtotal: grossByLine.get(id)!,
      lineDiscountAmount: lineDiscountByLine.get(id)!,
      taxableAmount: net,
      gstRate: rate,
      gstAmount: tax,
      lineTotal: round2(net + tax),
      taxInclusive: line.taxInclusive,
    });
  }

  const subTotal = round2(resultLines.reduce((sum, l) => sum + l.taxableAmount + l.gstAmount, 0));
  const itemDiscountTotal = round2(
    [...lineDiscountByLine.values()].reduce((a, b) => a + b, 0)
  );
  const taxableTotal = round2(resultLines.reduce((sum, l) => sum + l.taxableAmount, 0));
  const gstTotal = round2(resultLines.reduce((sum, l) => sum + l.gstAmount, 0));
  const grandTotal = round2(taxableTotal + gstTotal);

  return {
    lines: resultLines,
    subTotal,
    itemDiscountTotal,
    invoiceDiscountAmount,
    taxableTotal,
    gstTotal,
    grandTotal,
  };
}