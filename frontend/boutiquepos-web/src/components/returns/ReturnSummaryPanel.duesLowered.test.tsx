// W5.1-0c (F-47): a return on a bill the customer still owes on lowers the dues first; the screen shows how much
// lowers the dues and how much money is paid back (the server decides both).
import { describe, it, expect, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import ReturnSummaryPanel from './ReturnSummaryPanel';
import type { ReturnQuote } from '../../types/returns';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { box = document.createElement('div'); root = createRoot(box); });
afterEach(() => act(() => root.unmount()));

const item = { saleItemId: 'i1', productVariantId: 'v1', productName: 'Synthetic paint', sku: 'SYN-1', soldQuantity: 2, alreadyReturnedQuantity: 0, returnableQuantity: 2, unitPrice: 118, maxRefundableAmount: 236 };
const quote = (duesLowered: number, moneyRefundable: number): ReturnQuote => ({
  originalSaleId: 's1', lines: [], totalTaxable: 100, totalGst: 18, totalRefundable: 118, duesLowered, moneyRefundable,
  cashierReturnApprovalLimit: 1000, approvalRequired: false,
});

async function show(q: ReturnQuote) {
  await act(async () => {
    root.render(<ReturnSummaryPanel invoiceNumber="SYN-INV-1" saleDate="2026-12-23" originalTotal={236} items={[item]}
      selected={[{ saleItemId: 'i1', returnQuantity: 1 }]} returnReason="Synthetic" onReasonChange={() => {}}
      notes="" onNotesChange={() => {}} onSubmit={() => {}} submitting={false} quote={q} />);
  });
}

describe('Return summary on a bill still owed on (W5.1-0c)', () => {
  it('shows the dues lowered and the money paid back', async () => {
    await show(quote(118, 0));
    const note = box.querySelector('[data-testid="return-dues-lowered"]')!;
    expect(note.textContent).toContain('Lowers the dues on this bill');
    expect(note.textContent).toContain('₹118.00');
    expect(note.textContent).toContain('Money to pay back');
    expect(note.textContent).toContain('₹0.00');
    expect(box.textContent).toContain('Value of goods returned');   // W5.1-5: not "Refundable amount" when dues are lowered
    expect(box.textContent).not.toContain('Refundable amount');
  });

  it('shows nothing extra on a bill that was paid', async () => {
    await show(quote(0, 118));
    expect(box.querySelector('[data-testid="return-dues-lowered"]')).toBeNull();
    expect(box.textContent).toContain('Refundable amount');   // a paid bill keeps today's wording
  });
});
