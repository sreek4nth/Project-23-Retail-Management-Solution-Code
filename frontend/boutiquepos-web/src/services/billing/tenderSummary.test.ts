// W5.1-1 (POS-14..16): net payable, received, change, still due and outstanding credit.
import { describe, it, expect } from 'vitest';
import { fullTender, tenderSummary } from './tenderSummary';

describe('tender summary (W5.1-1)', () => {
  it('cash with change, and mixed cash + UPI', () => {
    const cash = tenderSummary(236, [{ id: '1', paymentMode: 'Cash', amount: 236, cashReceived: 300, cashApplied: 236, changeGiven: 64 }], false);
    expect(cash).toMatchObject({ payable: 236, applied: 236, received: 300, change: 64, due: 0, onCredit: 0 });
    const mixed = tenderSummary(236, [
      { id: '1', paymentMode: 'Cash', amount: 100, cashReceived: 100, cashApplied: 100, changeGiven: 0 },
      { id: '2', paymentMode: 'UPI', amount: 100, referenceNumber: 'UPI-SYN' },
    ], false);
    expect(mixed).toMatchObject({ received: 200, change: 0, due: 36 });
  });

  it('a credit sale shows what stays on the account, not "due"', () => {
    const credit = tenderSummary(236, [{ id: '1', paymentMode: 'UPI', amount: 100 }], true);
    expect(credit).toMatchObject({ due: 0, onCredit: 136 });
  });

  it('one full payment in the chosen way', () => {
    expect(fullTender('Cash', 118)[0]).toMatchObject({ paymentMode: 'Cash', amount: 118, cashReceived: 118, changeGiven: 0 });
    expect(fullTender('UPI', 118)[0]).toMatchObject({ paymentMode: 'UPI', amount: 118 });
    expect(fullTender('UPI', 118)[0].cashReceived).toBeUndefined();
  });
});
