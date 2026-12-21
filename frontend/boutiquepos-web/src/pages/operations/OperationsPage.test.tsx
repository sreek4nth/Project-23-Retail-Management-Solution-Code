// W2 slice 7 (check W2-08): the status page shows posted / failed / uncertain apart, with the
// reference, the safe error and the trace, and sends the filters to the server.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import OperationsPage from './OperationsPage';
import { dayRange } from '../../services/operations/operationsService';
import type { OperationItem } from '../../types/operations';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const base: Omit<OperationItem, 'operationKey' | 'status' | 'guidance'> = {
  operationType: 'CompleteSale', typeName: 'Sale', startedAt: '2026-12-21T10:00:00Z', lastAttemptAt: '2026-12-21T10:00:00Z',
  attemptCount: 1, userId: 'u1', userName: 'Demo Cashier', approvals: [],
};
const items: OperationItem[] = [
  { ...base, operationKey: 'k-post', status: 'Posted', guidance: 'Posted. Do not enter it again.', correlationId: 'corr-1',
    reference: 'Invoice INV/26-27/0012', recordKind: 'sale', recordId: 's12', approvals: ['SaleDiscount approved by Demo Manager'] },
  { ...base, operationKey: 'k-fail', status: 'Failed', guidance: 'Not posted. Fix the reason and try again.', errorCode: 'payment_mismatch',
    errorMessage: 'Payments do not add up to the bill total.' },
  { ...base, operationKey: 'k-lost', status: 'Uncertain', guidance: 'The result was not recorded, and nothing was posted with this key. It is safe to try again.', attemptCount: 2 },
];

const list = vi.fn();
vi.mock('../../services/operations/operationsService', async (importOriginal) => {
  const real = await importOriginal<typeof import('../../services/operations/operationsService')>();
  return { ...real, operationsService: { list: (...a: unknown[]) => list(...a) } };
});

let root: Root;
let box: HTMLDivElement;
beforeEach(() => {
  list.mockReset();
  list.mockResolvedValue({ data: { items, totalCount: 3, page: 1, pageSize: 25 } });
  box = document.createElement('div');
  root = createRoot(box);
});
afterEach(() => act(() => root.unmount()));

const open = () => act(async () => { root.render(<MemoryRouter><OperationsPage /></MemoryRouter>); });
const row = (key: string) => box.querySelector(`[data-testid="operation-${key}"]`)!;

function choose(label: string, value: string) {
  const el = box.querySelector<HTMLInputElement | HTMLSelectElement>(`[aria-label="${label}"]`)!;
  const proto = el instanceof HTMLSelectElement ? HTMLSelectElement.prototype : HTMLInputElement.prototype;
  Object.getOwnPropertyDescriptor(proto, 'value')!.set!.call(el, value);
  el.dispatchEvent(new Event(el instanceof HTMLSelectElement ? 'change' : 'input', { bubbles: true }));
}

describe('OperationsPage (W2 slice 7)', () => {
  it('shows each status with its reference, error and trace', async () => {
    await open();
    expect(row('k-post').textContent).toContain('Posted');
    expect(row('k-post').querySelector('a')!.getAttribute('href')).toBe('/invoices/s12');
    expect(row('k-post').textContent).toContain('SaleDiscount approved by Demo Manager');
    expect(row('k-post').textContent).toContain('ID: corr-1');
    expect(row('k-fail').textContent).toContain('Payments do not add up to the bill total.');
    expect(row('k-fail').textContent).toContain('Code: payment_mismatch');
    expect(row('k-lost').textContent).toContain('safe to try again');
    expect(row('k-lost').textContent).toContain('2 tries');
  });

  it('sends status, type, key and the day range', async () => {
    await open();
    await act(async () => {
      choose('Status', 'Failed');
      choose('Type', 'ProcessReturn');
      choose('Operation key or correlation ID', ' corr-1 ');
      choose('From date', '2026-12-20');
      choose('To date', '2026-12-21');
    });
    // The test container is not in the document, so the form is submitted directly.
    await act(async () => { box.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })); });
    expect(list).toHaveBeenLastCalledWith({
      ...dayRange('2026-12-20', '2026-12-21'),
      status: 'Failed', operationType: 'ProcessReturn', search: 'corr-1', page: 1, pageSize: 25,
    });
  });

  it('turns local days into a UTC range that ends after the last day', () => {
    const r = dayRange('2026-12-20', '2026-12-21');
    expect(new Date(r.to!).getTime() - new Date(r.from!).getTime()).toBe(2 * 24 * 60 * 60 * 1000);
  });
});
