// W5.1-0d (F-73): a bill whose answer was lost is looked up by its operation ID, and the state decides what is safe.
import { describe, it, expect, vi, beforeEach } from 'vitest';

const get = vi.fn();
const post = vi.fn();
vi.mock('../../api/apiClient', () => ({ default: { get: (...a: unknown[]) => get(...a), post: (...a: unknown[]) => post(...a) } }));

import { checkPendingSale, pendingSaleText } from './pendingSale';
import { salesService } from './salesService';

const reject = (status: number, data: unknown = {}) => Promise.reject({ response: { status, data } });
const sale = { items: [{ productVariantId: 'v1', quantity: 1 }], payments: [{ paymentMode: 'Cash', amount: 118 }], acknowledgedGrandTotal: 118 } as never;

describe('lost answer of a bill (W5.1-0d)', () => {
  beforeEach(() => { get.mockReset(); post.mockReset(); sessionStorage.clear(); salesService.startNextBill(); });

  it('saved: gives the invoice number from the stored result, whatever the letter case', async () => {
    get.mockResolvedValue({ data: { SaleId: 's-1', InvoiceNumber: 'INV-SYN-7' } });
    const state = await checkPendingSale('key-1');
    expect(get).toHaveBeenCalledWith('/sales/by-idempotency-key/key-1');
    expect(state).toEqual({ kind: 'saved', invoiceNumber: 'INV-SYN-7', saleId: 's-1' });
    expect(pendingSaleText(state)).toContain('invoice INV-SYN-7');
  });

  it('processing, not saved, no access and no answer are told apart', async () => {
    get.mockImplementationOnce(() => reject(409, { code: 'operation_key_pending' }));
    expect((await checkPendingSale('k')).kind).toBe('processing');
    get.mockImplementationOnce(() => reject(404, { code: 'not_seen' }));
    expect((await checkPendingSale('k')).kind).toBe('not_saved');
    get.mockImplementationOnce(() => reject(403, { code: 'outside_your_shops' }));
    expect((await checkPendingSale('k')).kind).toBe('unknown');
    get.mockImplementationOnce(() => Promise.reject(new Error('Network Error')));
    const lost = await checkPendingSale('k');
    expect(lost.kind).toBe('unknown');
    expect(pendingSaleText(lost)).toContain('Not known whether this bill was saved');
  });

  it('a bill sent again after "not saved" goes with the same operation ID as the lost one', async () => {
    post.mockImplementationOnce(() => Promise.reject({ message: 'timeout' }));   // answer lost: no response
    await expect(salesService.completeSale(sale)).rejects.toBeTruthy();
    const lostKey = salesService.getPendingOperationKey();
    expect(lostKey).toBeTruthy();

    get.mockImplementationOnce(() => reject(404, { code: 'not_seen' }));
    expect((await checkPendingSale(lostKey!)).kind).toBe('not_saved');

    post.mockResolvedValueOnce({ data: { saleId: 's-2', invoiceNumber: 'INV-SYN-8' } });
    await salesService.completeSale(sale);
    const keyOf = (call: number) => (post.mock.calls[call][2] as { headers: Record<string, string> }).headers['Idempotency-Key'];
    expect(keyOf(1)).toBe(lostKey);
    expect(keyOf(0)).toBe(lostKey);
    expect(salesService.getPendingOperationKey()).toBeNull();
  });
});
