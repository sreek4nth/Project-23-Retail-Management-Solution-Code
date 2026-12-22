// W4 slice 4 (NR-18; W4-03): the DayBook keeps drawer cash, non-cash and credit apart, shows a shortage as a
// variance, lists postings made after the close, asks for a note before closing again, and records an expense
// for the chosen shop. Synthetic data.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import DayBookPage from './DayBookPage';
import type { DayBookReport } from '../../types/daybook';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const shops = [{ shopId: 's1', legalEntityId: 'e1', legalEntityName: 'Synthetic Paints A', code: 'C1', name: 'Main', capabilities: [] }];
vi.mock('../../shop/ShopContext', () => ({
  useShop: () => ({ scope: { allShops: true, shops }, currentShop: shops[0], error: '' }),
}));

const get = vi.fn(), close = vi.fn(), recordExpense = vi.fn();
vi.mock('../../services/daybook/daybookService', () => ({
  daybookService: {
    get: (...a: unknown[]) => get(...a), close: (...a: unknown[]) => close(...a), recordExpense: (...a: unknown[]) => recordExpense(...a),
    getTenders: () => Promise.resolve({ shopId: 's1', businessDate: '2026-12-22', items: [], totals: [] }),
  },
}));

const line = (key: string, label: string, amount: number) => ({ key, label, amount });
const base = (over: Partial<DayBookReport> = {}): DayBookReport => ({
  shopId: 's1', shopCode: 'C1', shopName: 'Main', legalEntityId: 'e1', legalEntityName: 'Synthetic Paints A',
  businessDate: '2026-12-22', timezoneId: 'Asia/Kolkata', cutoffLocal: '04:00:00', generatedAt: '2026-12-22T12:00:00Z',
  status: 'Open',
  drawer: [line('OpeningFloat', 'Opening float', 1000), line('CashSales', 'Cash sales', 500), line('ExpensesCash', 'Expenses paid in cash', 80), line('ExpectedCash', 'Expected cash in drawer', 1490)],
  nonCash: [line('SalesUpi', 'Sales by UPI', 300), line('ExpensesNonCash', 'Expenses paid by UPI / card', 40)],
  credit: [line('CreditSales', 'Sales on credit today (added to customer accounts)', 200)],
  expectedCash: 1490, countedCash: 1475, variance: -15, openShifts: 0,
  shifts: [], expenses: [], closes: [], latePostings: [], changes: [],
  ...over,
});

let root: Root;
let box: HTMLDivElement;
beforeEach(() => {
  [get, close, recordExpense].forEach(f => f.mockReset());
  box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box);
});
afterEach(() => { act(() => root.unmount()); box.remove(); });

const render = async () => { await act(async () => { root.render(<DayBookPage />); }); };
const button = (text: string) => Array.from(box.querySelectorAll('button')).find(b => b.textContent === text)!;
const setValue = (el: HTMLInputElement, v: string) => {
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, v);
  el.dispatchEvent(new Event('input', { bubbles: true }));
};

describe('DayBook (W4 slice 4)', () => {
  it('keeps the drawer, non-cash and credit apart, shows the shortage and closes the day', async () => {
    get.mockResolvedValue(base());
    close.mockResolvedValue(base({ status: 'Closed', closes: [{ closeId: 'c1', version: 1, closedAt: '2026-12-22T13:00:00Z', closedBy: 'Demo Manager', note: null, expectedCash: 1490, countedCash: 1475, variance: -15 }] }));
    await render();

    expect(get).toHaveBeenCalledWith('s1', expect.stringMatching(/^\d{4}-\d{2}-\d{2}$/));
    expect(box.querySelector('[data-testid="daybook-drawer"]')!.textContent).toContain('Expected cash in drawer');
    expect(box.querySelector('[data-testid="daybook-drawer"]')!.textContent).not.toContain('Sales by UPI');
    expect(box.querySelector('[data-testid="daybook-noncash"]')!.textContent).toContain('Sales by UPI');
    expect(box.querySelector('[data-testid="daybook-credit"]')!.textContent).toContain('Sales on credit today');
    expect(box.querySelector('[data-testid="daybook-variance"]')!.textContent).toContain('short');
    expect(box.querySelector('[data-testid="daybook-status"]')!.textContent).toBe('Not closed');

    await act(async () => { button('Close day').click(); });
    expect(close).toHaveBeenCalledWith('s1', expect.any(String), '');
    expect(box.querySelector('[data-testid="daybook-status"]')!.textContent).toBe('Closed (version 1)');
  });

  it('shows postings after the close and asks for a note before closing again', async () => {
    get.mockResolvedValue(base({
      status: 'ChangedAfterClose',
      closes: [{ closeId: 'c1', version: 1, closedAt: '2026-12-22T13:00:00Z', closedBy: 'Demo Owner', note: null, expectedCash: 1490, countedCash: 1475, variance: -15 }],
      latePostings: [{ kind: 'Expense', detail: 'Courier (UPI)', amount: -60, at: '2026-12-22T14:00:00Z' }],
      changes: [{ key: 'ExpensesNonCash', label: 'Expenses paid by UPI / card', atClose: 0, now: 60 }],
    }));
    close.mockResolvedValue(base({ status: 'Closed' }));
    await render();

    const after = box.querySelector('[data-testid="daybook-after-close"]')!.textContent!;
    expect(after).toContain('Courier (UPI)');
    expect(after).toContain('Expenses paid by UPI / card');
    expect(box.querySelector('[data-testid="daybook-status"]')!.textContent).toBe('Changed after close (version 1)');

    await act(async () => { button('Close again').click(); });
    expect(close).not.toHaveBeenCalled();
    expect(box.querySelector('[role="alert"]')!.textContent).toContain('Give a note');

    await act(async () => { setValue(box.querySelector('input[aria-label="Note for closing again"]') as HTMLInputElement, 'Courier paid after close'); });
    await act(async () => { button('Close again').click(); });
    expect(close).toHaveBeenCalledWith('s1', expect.any(String), 'Courier paid after close');
  });

  it('cannot close while a shift is open, and records an expense for the chosen shop', async () => {
    get.mockResolvedValue(base({ openShifts: 1, countedCash: null, variance: null }));
    recordExpense.mockResolvedValue({ expenseId: 'x1' });
    await render();

    expect(button('Close day').disabled).toBe(true);
    expect(box.querySelector('[data-testid="daybook-counted"]')!.textContent).toContain('still open');

    await act(async () => {
      setValue(box.querySelector('input[aria-label="Expense category"]') as HTMLInputElement, 'Courier');
      setValue(box.querySelector('input[aria-label="Expense amount"]') as HTMLInputElement, '60');
    });
    await act(async () => { box.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })); });
    expect(recordExpense).toHaveBeenCalledWith(expect.objectContaining({ shopId: 's1', category: 'Courier', amount: 60, paymentMode: 'UPI' }));
    expect(get).toHaveBeenCalledTimes(2);
  });
});
