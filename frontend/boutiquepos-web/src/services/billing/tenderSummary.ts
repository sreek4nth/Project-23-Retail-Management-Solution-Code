// W5.1-1 (POS-14, POS-15, POS-16): what the counter shows about the payment - the net payable, what the
// customer handed over, the change for cash, what is still due, and the outstanding credit on a credit sale.
// Display only: the server still checks the exact sums and every payment rule.
import type { PaymentMode, PaymentSplitEntry } from '../../types/billing';

const r2 = (n: number) => Math.round(n * 100) / 100;

export interface TenderSummary {
  payable: number;
  applied: number;   // put against the bill
  received: number;  // handed over (cash received + other payments)
  change: number;    // cash given back
  due: number;       // still to be paid (not a credit sale)
  onCredit: number;  // left on the customer's account (credit sale)
  over: number;      // payments above the bill
}

export function tenderSummary(payable: number, splits: PaymentSplitEntry[], creditMode: boolean): TenderSummary {
  const applied = r2(splits.reduce((s, p) => s + (p.amount || 0), 0));
  const received = r2(splits.reduce((s, p) => s + (p.paymentMode === 'Cash' ? (p.cashReceived ?? p.amount ?? 0) : (p.amount || 0)), 0));
  const change = r2(splits.reduce((s, p) => s + (p.paymentMode === 'Cash'
    ? (p.changeGiven ?? Math.max(0, (p.cashReceived ?? p.amount) - p.amount)) : 0), 0));
  const left = r2(payable - applied);
  return {
    payable: r2(payable),
    applied,
    received,
    change,
    due: creditMode ? 0 : Math.max(0, left),
    onCredit: creditMode ? Math.max(0, left) : 0,
    over: Math.max(0, -left),
  };
}

let nextQuickId = 1;

/** One payment of the whole bill in the given way (the reference / operator still has to be filled in). */
export function fullTender(mode: PaymentMode, payable: number): PaymentSplitEntry[] {
  const amount = r2(payable);
  const split: PaymentSplitEntry = { id: `q${nextQuickId++}`, paymentMode: mode, amount };
  if (mode === 'Cash') { split.cashReceived = amount; split.cashApplied = amount; split.changeGiven = 0; }
  return [split];
}
