// W4 slice 9a (manual check F-01): credit above the available credit must not stop the sale on the screen,
// so the "Credit above the limit" approval box can open after the server answers credit_limit_exceeded.
import { describe, it, expect } from 'vitest';
import { checkCreditSale } from './creditSaleCheck';
import type { CreditCheckResult } from '../../types/creditLimit';
import type { PaymentSplitEntry } from '../../types/billing';

const info = (available: number): CreditCheckResult => ({
  allowed: true, creditEnabled: true, approvedLimit: 500, currentExposure: 500 - available, availableCredit: available, proposedCredit: 0,
});
const cash = (amount: number): PaymentSplitEntry => ({ id: 'c', paymentMode: 'Cash' as PaymentSplitEntry['paymentMode'], amount, cashReceived: amount, cashApplied: amount, changeGiven: 0 });

describe('checkCreditSale (W4 slice 9a)', () => {
  it('lets a credit above the available credit go on to the approval, with a notice', () => {
    const r = checkCreditSale(true, true, info(500), 2832, []);
    expect(r.error).toBeNull();          // Complete Sale stays enabled
    expect(r.overLimit).toBe(true);      // the screen says a second person must approve
    expect(r.creditPortion).toBe(2832);
  });

  it('a credit within the available credit is neither an error nor over the limit', () => {
    const r = checkCreditSale(true, true, info(500), 2832, [cash(2400)]);
    expect(r).toEqual({ error: null, overLimit: false, creditPortion: 432 });
  });

  it('still stops the sale with no customer or no approved limit', () => {
    expect(checkCreditSale(true, false, info(500), 100, []).error).toContain('Select a customer');
    expect(checkCreditSale(true, true, { ...info(0), creditEnabled: false }, 100, []).error).toContain('no approved credit limit');
    expect(checkCreditSale(true, true, info(500), 100, []).overLimit).toBe(false);
  });

  it('is off when the sale is not on credit', () => {
    expect(checkCreditSale(false, false, null, 100, [])).toEqual({ error: null, overLimit: false, creditPortion: 100 });
  });
});
