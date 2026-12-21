// W2 slice 4b (GAP-W1-026): show a base quantity in the unit a line was sold or ordered in.
// "40" with TIN = 20 -> "2 TIN"; a quantity that is not a whole number of the unit -> null
// (the screen then shows the base quantity only, as the server does).
export function inUnit(baseQuantity: number, code?: string | null, factor?: number | null): string | null {
  if (!code || !factor || factor <= 0 || baseQuantity <= 0) return null;
  const units = Number((baseQuantity / factor).toFixed(6));
  return Number.isInteger(units) ? `${units} ${code}` : null;
}

// The step for +/- on a line sold in a unit: one unit (factor), when the remaining quantity is
// a whole number of that unit; otherwise 1 base unit.
export function unitStep(remaining: number, factor?: number | null): number {
  return factor && factor > 1 && Number.isInteger(Number((remaining / factor).toFixed(6))) ? factor : 1;
}
