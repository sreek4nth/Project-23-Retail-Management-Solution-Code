// W2 slice 3 (GAP-W1-024): the server leaves cost out (null) for users who may not see it.
export const COST_HIDDEN = 'Hidden';

export function costText(value: number | null | undefined): string {
  if (value === null || value === undefined) return COST_HIDDEN;
  return `₹${value.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;
}
