// W5.1-4 (F-47 display, found in the W5.1 manual check): a return on a bill still owed on shows the goods value,
// what it took off the dues and the money to pay back (0), says no money is paid back, and offers no refund form.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, Route, Routes } from 'react-router-dom';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const getReturnById = vi.fn();
vi.mock('../../services/returns/returnsService', () => ({ returnsService: { getReturnById: (...a: unknown[]) => getReturnById(...a) } }));
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ user: { userId: 'o1', role: 'BoutiqueOwner', fullName: 'Demo Owner' } }) }));

import ReturnDetailPage from './ReturnDetailPage';

const detail = (duesLowered: number, moneyRefundable: number, reservations: unknown[] = []) => ({
  saleReturnId: 'r1', originalSaleId: 's1', invoiceNumber: 'INV/26-27/0105', returnDate: '2026-12-24T07:05:00Z',
  status: moneyRefundable > 0 ? 'Pending' : 'Completed', returnReason: 'Customer changed mind', totalRefundableAmount: 1200,
  duesLowered, moneyRefundable, isExchange: false, items: [], refunds: [], reservations, refundedAmount: 0,
  exchangeCreditAppliedAmount: 0, pendingConfirmationAmount: 0, outstandingRefundAmount: moneyRefundable, ledgerEntries: [],
});

let box: HTMLDivElement; let root: Root;
const flush = async () => { for (let i = 0; i < 5; i++) await act(async () => { await new Promise((r) => setTimeout(r, 0)); }); };
beforeEach(() => { getReturnById.mockReset(); box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); });
afterEach(() => { act(() => root.unmount()); box.remove(); });

const show = async () => {
  await act(async () => {
    root.render(
      <MemoryRouter initialEntries={[{ pathname: '/returns/r1', state: { justCreated: true } }]}>
        <Routes><Route path="/returns/:id" element={<ReturnDetailPage />} /></Routes>
      </MemoryRouter>,
    );
  });
  await flush();
};

describe('return detail on a bill still owed on (W5.1-4)', () => {
  it('all goods value lowered the dues: no money back, no refund form', async () => {
    getReturnById.mockResolvedValue(detail(1200, 0));
    await show();
    expect(box.querySelector('[data-testid="return-done-dues"]')?.textContent).toContain('no money is paid back');
    expect(box.textContent).not.toContain('Record a refund below');
    const d = box.querySelector('[data-testid="return-detail-dues"]')!.textContent!;
    expect(d).toContain('Lowered the dues still owed: ₹1,200.00');
    expect(d).toContain('Money to pay back₹0.00');
  });

  it('a return with no dues lowered keeps the old view', async () => {
    getReturnById.mockResolvedValue(detail(0, 1200));
    await show();
    expect(box.textContent).toContain('Record a refund below');
    expect(box.querySelector('[data-testid="return-detail-dues"]')).toBeNull();
    expect(box.textContent).toContain('Refundable amount');
  });
});
