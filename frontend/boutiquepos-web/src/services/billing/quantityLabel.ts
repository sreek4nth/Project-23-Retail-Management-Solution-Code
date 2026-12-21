// W2 slice 4a (GAP-W1-026): how a sold quantity is printed. A line sold in another unit shows
// that unit and the base quantity it stands for, e.g. "2 TIN (40)"; otherwise the base quantity.
export interface QuantityLine {
  quantity: number;
  enteredUnitCode?: string | null;
  enteredQuantity?: number | null;
}

export function quantityLabel(line: QuantityLine): string {
  if (line.enteredUnitCode && line.enteredQuantity != null) {
    return `${line.enteredQuantity} ${line.enteredUnitCode} (${line.quantity})`;
  }
  return String(line.quantity);
}
