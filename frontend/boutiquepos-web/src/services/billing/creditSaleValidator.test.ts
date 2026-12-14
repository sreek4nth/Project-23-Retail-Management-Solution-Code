// C4 final run, G-02: frontend credit-sale tender rules (mirror of the backend
// PaymentValidator.GetCreditSaleValidationError).
import { describe, it, expect } from 'vitest';
import { getCreditSaleError } from './paymentValidator';
import type { PaymentSplitEntry } from '../../types/billing';

const cash = (amount: number, cashReceived = amount): PaymentSplitEntry =>
  ({ id: 'c', paymentMode: 'Cash', amount, cashReceived, cashApplied: amount, changeGiven: cashReceived - amount } as PaymentSplitEntry);
const upi = (amount: number, ref?: string, op?: string): PaymentSplitEntry =>
  ({ id: 'u', paymentMode: 'UPI', amount, referenceNumber: ref, operator: op } as PaymentSplitEntry);

describe('getCreditSaleError (G-02)', () => {
  it('allows a sale wholly on credit (no payments)', () => {
    expect(getCreditSaleError(118, [])).toBeNull();
  });
  it('allows part payment that leaves a positive credit portion', () => {
    expect(getCreditSaleError(118, [cash(18, 20)])).toBeNull();
  });
  it('rejects payments that cover the whole bill', () => {
    expect(getCreditSaleError(118, [cash(118)])).toMatch(/nothing is left on credit/);
  });
  it('rejects a zero/negative split', () => {
    expect(getCreditSaleError(118, [cash(0)])).toMatch(/positive amount/);
  });
  it('still applies tender field rules', () => {
    expect(getCreditSaleError(118, [cash(18, 10)])).toMatch(/Cash received/);
    expect(getCreditSaleError(118, [upi(18)])).toMatch(/Reference number/);
    expect(getCreditSaleError(118, [upi(18, 'UTR1', 'Asha')])).toBeNull();
  });
  it('rejects a zero grand total', () => {
    expect(getCreditSaleError(0, [])).toMatch(/positive grand total/);
  });
});
