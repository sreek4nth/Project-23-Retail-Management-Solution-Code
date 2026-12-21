// W3 slice 2: supplier bills are sent with an Idempotency-Key; a retry after a lost answer reuses it.
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { supplierBillService, pendingSupplierBillKey } from './supplierBillService';

const post = vi.fn();
vi.mock('../../api/apiClient', () => ({ default: { post: (...a: unknown[]) => post(...a), get: vi.fn() } }));

const bill = { supplierId: 'sup1', billNumber: 'DPD/1', billDate: '2026-12-21', lines: [] } as never;
const keyOf = (call: number) => (post.mock.calls[call][2] as { headers: Record<string, string> }).headers['Idempotency-Key'];

describe('supplierBillService.postBill key (W3 slice 2)', () => {
  beforeEach(() => { post.mockReset(); sessionStorage.clear(); });

  it('reuses the key after a lost answer, clears it after success or a refusal', async () => {
    post.mockRejectedValueOnce({ response: { status: 502 } });
    await expect(supplierBillService.postBill(bill)).rejects.toBeTruthy();
    post.mockResolvedValueOnce({ data: { state: 'Posted', isReplay: true } });
    await supplierBillService.postBill(bill);
    expect(keyOf(1)).toBe(keyOf(0));
    expect(sessionStorage.getItem(pendingSupplierBillKey('sup1', 'DPD/1'))).toBeNull();

    post.mockRejectedValueOnce({ response: { status: 400 } });
    await expect(supplierBillService.postBill(bill)).rejects.toBeTruthy();
    expect(keyOf(2)).not.toBe(keyOf(0));
    expect(sessionStorage.getItem(pendingSupplierBillKey('sup1', 'DPD/1'))).toBeNull();
  });
});
