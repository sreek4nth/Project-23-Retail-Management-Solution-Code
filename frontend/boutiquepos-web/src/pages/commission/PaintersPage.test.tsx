// W5 slice 1 (NR-19; check W5-01): painters page and the counter's painter picker.
// The rule is a mechanism only: with no rule the page says nothing is earned; a payout is manual and its
// lost answer becomes "Result not confirmed" (never a success).
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import PaintersPage from './PaintersPage';
import PainterPicker from '../../components/commission/PainterPicker';
import { UncertainResult } from '../../services/operations/operationKey';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let role = 'BoutiqueOwner';
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ user: { role } }) }));
vi.mock('../../shop/ShopContext', () => ({ useShop: () => ({ currentShop: { shopId: 's1' } }) }));
const svc = { painters: vi.fn(), rules: vi.fn(), statement: vi.fn(), pay: vi.fn(), setRule: vi.fn(), savePainter: vi.fn(), link: vi.fn() };
vi.mock('../../services/commission/commissionService', async (orig) => ({
  ...(await orig<typeof import('../../services/commission/commissionService')>()),
  commissionService: new Proxy({}, { get: (_t, k: string) => (...a: unknown[]) => (svc as Record<string, (...x: unknown[]) => unknown>)[k](...a) }),
}));

let box: HTMLDivElement; let root: Root;
beforeEach(() => { box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); Object.values(svc).forEach((f) => f.mockReset()); role = 'BoutiqueOwner'; });
afterEach(() => { act(() => root.unmount()); box.remove(); });
const flush = async () => { await act(async () => { await new Promise((r) => setTimeout(r, 0)); }); };
const button = (text: string) => Array.from(box.querySelectorAll('button')).find((b) => b.textContent === text) as HTMLButtonElement;
const setValue = (el: HTMLInputElement, v: string) => {
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, v);
  el.dispatchEvent(new Event('input', { bubbles: true }));
};
const setSelect = (el: HTMLSelectElement, v: string) => {
  Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')!.set!.call(el, v);
  el.dispatchEvent(new Event('change', { bubbles: true }));
};
const ravi = { painterId: 'p1', name: 'Synthetic Painter Ravi', isActive: true, earned: 20, adjusted: -5, paid: 0, balance: 15, linkedBills: 2 };
const statement = {
  painter: ravi, moreEntries: false, unearnedBills: 1, currentRule: null,
  entries: [
    { entryId: 'e2', kind: 'ReturnAdjustment', occurredAt: '2026-12-23T10:00:00Z', document: 'INV/26-27/0017', ruleVersion: 1, baseAmount: 250, amount: -5 },
    { entryId: 'e1', kind: 'Earned', occurredAt: '2026-12-23T09:00:00Z', document: 'INV/26-27/0017', ruleVersion: 1, baseAmount: 1000, amount: 20 },
  ],
};

describe('Painters and commission (W5 slice 1)', () => {
  it('says nothing is earned without a rule; the owner saves a rule as a new version from now', async () => {
    svc.painters.mockResolvedValue([ravi]);
    svc.rules.mockResolvedValue([]);
    svc.setRule.mockResolvedValue({ ruleId: 'r1', version: 1, basis: 'TaxableValue', ratePercent: 2, effectiveFrom: '2026-12-23T09:00:00Z', setBy: 'Owner' });
    await act(async () => { root.render(<MemoryRouter><PaintersPage /></MemoryRouter>); });
    await flush();
    expect(box.querySelector('[data-testid="no-rule"]')?.textContent).toContain('No commission is earned');
    expect(button('Save as a new version (from now)').disabled).toBe(true);
    await act(async () => { setValue(box.querySelector('input[aria-label="Commission percent"]') as HTMLInputElement, '2'); });
    await act(async () => { button('Save as a new version (from now)').click(); });
    await flush();
    expect(svc.setRule).toHaveBeenCalledWith('TaxableValue', 2, undefined);
    expect(box.querySelector('[role="status"]')?.textContent).toContain('version 1');
  });

  it('a manager sees balances and the statement, but cannot set the rule', async () => {
    role = 'StoreManager';
    svc.painters.mockResolvedValue([ravi]);
    svc.rules.mockResolvedValue([{ ruleId: 'r1', version: 1, basis: 'TaxableValue', ratePercent: 2, effectiveFrom: '2026-12-23T09:00:00Z', setBy: 'Owner' }]);
    svc.statement.mockResolvedValue(statement);
    await act(async () => { root.render(<MemoryRouter><PaintersPage /></MemoryRouter>); });
    await flush();
    expect(box.querySelector('select[aria-label="Commission basis"]')).toBeNull();
    expect(box.textContent).toContain('₹15.00');
    await act(async () => { button('Statement').click(); });
    await flush();
    const s = box.querySelector('[data-testid="painter-statement"]')!.textContent!;
    expect(s).toContain('Taken back: return');
    expect(s).toContain('−₹5.00');
    expect(box.querySelector('[data-testid="unearned-bills"]')).not.toBeNull();
  });

  it('a UPI payout needs a reference; a lost answer shows "not confirmed", not a success', async () => {
    svc.painters.mockResolvedValue([ravi]);
    svc.rules.mockResolvedValue([]);
    svc.statement.mockResolvedValue(statement);
    svc.pay.mockRejectedValue(new UncertainResult('op-key-123'));
    await act(async () => { root.render(<MemoryRouter><PaintersPage /></MemoryRouter>); });
    await flush();
    await act(async () => { button('Statement').click(); });
    await flush();
    await act(async () => { setValue(box.querySelector('input[aria-label="Payout amount"]') as HTMLInputElement, '10'); });
    await act(async () => { setSelect(box.querySelector('select[aria-label="Payout mode"]') as HTMLSelectElement, 'UPI'); });
    expect(button('Record payout').disabled).toBe(true);
    await act(async () => { setValue(box.querySelector('input[aria-label="Payout reference"]') as HTMLInputElement, 'UPI-SYN-PAY'); });
    await act(async () => { button('Record payout').click(); });
    await flush();
    expect(svc.pay).toHaveBeenCalledWith('p1', { amount: 10, paymentMode: 'UPI', reference: 'UPI-SYN-PAY', shopId: 's1' });
    expect(box.textContent).toContain('op-key-123');
    expect(box.querySelector('[role="status"]')).toBeNull();
  });

  it('the counter picker lists active painters only and hides itself when there are none', async () => {
    svc.painters.mockResolvedValue([ravi, { painterId: 'p2', name: 'Old Painter', isActive: false }]);
    const onChange = vi.fn();
    await act(async () => { root.render(<PainterPicker value="" onChange={onChange} />); });
    await flush();
    const select = box.querySelector('select[aria-label="Painter (optional)"]') as HTMLSelectElement;
    expect(Array.from(select.options).map((o) => o.textContent)).toEqual(['None', 'Synthetic Painter Ravi']);
    await act(async () => { setSelect(select, 'p1'); });
    expect(onChange).toHaveBeenCalledWith('p1', 'Synthetic Painter Ravi');
    svc.painters.mockResolvedValue([]);
    await act(async () => { root.unmount(); });
    root = createRoot(box);
    await act(async () => { root.render(<PainterPicker value="" onChange={onChange} />); });
    await flush();
    expect(box.querySelector('[data-testid="pos-painter"]')).toBeNull();
  });
});
