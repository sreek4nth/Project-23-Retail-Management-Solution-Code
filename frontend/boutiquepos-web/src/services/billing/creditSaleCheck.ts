// W4 slice 9a (manual check F-01): what the POS screen says about a credit sale before it is sent.
// A credit above the customer's available credit is NOT a screen error: the sale is sent, the server refuses it
// with credit_limit_exceeded, and the "Credit above the limit" box asks a second owner or manager to approve
// this exact sale (W4 slice 7). Before this fix the screen greyed out Complete Sale, so the box never opened.
import type { PaymentSplitEntry } from '../../types/billing';
import type { CreditCheckResult } from '../../types/creditLimit';
import { getCreditSaleError } from './paymentValidator';

export interface CreditSaleCheck {
  /** Stops the sale on the screen (no customer, no limit, bad payment lines). */
  error: string | null;
  /** The credit is above the available credit: the sale goes on to the second-person approval. */
  overLimit: boolean;
  creditPortion: number;
}

export function checkCreditSale(
  sellOnCredit: boolean,
  hasCustomer: boolean,
  creditInfo: CreditCheckResult | null,
  grandTotal: number,
  splits: PaymentSplitEntry[],
): CreditSaleCheck {
  const tendered = Math.round(splits.reduce((s, p) => s + p.amount, 0) * 100) / 100;
  const creditPortion = Math.round((grandTotal - tendered) * 100) / 100;
  if (!sellOnCredit) return { error: null, overLimit: false, creditPortion };
  const error = !hasCustomer ? 'Select a customer for a credit sale.'
    : !creditInfo ? 'Checking the customer\'s credit...'
    : !creditInfo.creditEnabled ? 'This customer has no approved credit limit. Set one on the customer page first.'
    : getCreditSaleError(grandTotal, splits);
  const overLimit = !error && !!creditInfo?.creditEnabled && creditPortion > creditInfo.availableCredit + 0.005;
  return { error, overLimit, creditPortion };
}
