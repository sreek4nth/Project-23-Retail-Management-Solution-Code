// W3 slice 1 (check W3-01: a receipt adds stock once): every goods receipt is sent with an
// Idempotency-Key; after a lost answer the retry reuses it (the server replays); success or a
// definite refusal clears it, so the next receipt gets a new key.
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { goodsReceiptService, pendingReceiptKey } from './goodsReceiptService';

const post = vi.fn();
vi.mock('../../api/apiClient', () => ({ default: { post: (...a: unknown[]) => post(...a), get: vi.fn() } }));

const data = { receivedDate: '2026-12-21', lineItems: [{ purchaseOrderLineItemId: 'l1', receivedQuantity: 5, actualCostPrice: 100 }] };
const keyOf = (call: number) => (post.mock.calls[call][2] as { headers: Record<string, string> }).headers['Idempotency-Key'];

describe('goodsReceiptService.create key (W3 slice 1)', () => {
  beforeEach(() => { post.mockReset(); sessionStorage.clear(); });

  it('reuses the key after a lost answer and clears it after success', async () => {
    post.mockRejectedValueOnce(new Error('Network Error'));
    await expect(goodsReceiptService.create('po1', data)).rejects.toThrow();
    expect(sessionStorage.getItem(pendingReceiptKey('po1'))).toBe(keyOf(0));

    post.mockResolvedValueOnce({ data: { goodsReceiptId: 'gr1', isReplay: true } });
    await goodsReceiptService.create('po1', data);
    expect(keyOf(1)).toBe(keyOf(0));
    expect(sessionStorage.getItem(pendingReceiptKey('po1'))).toBeNull();

    post.mockResolvedValueOnce({ data: { goodsReceiptId: 'gr2' } });
    await goodsReceiptService.create('po1', data);
    expect(keyOf(2)).not.toBe(keyOf(0));
  });

  it('clears the key after a refusal and keeps keys apart per purchase order', async () => {
    post.mockRejectedValueOnce({ response: { status: 403 } });
    await expect(goodsReceiptService.create('po1', data)).rejects.toBeTruthy();
    expect(sessionStorage.getItem(pendingReceiptKey('po1'))).toBeNull();

    post.mockRejectedValueOnce({ response: { status: 503 } });
    await expect(goodsReceiptService.create('po2', data)).rejects.toBeTruthy();
    expect(sessionStorage.getItem(pendingReceiptKey('po2'))).toBe(keyOf(1));
    expect(sessionStorage.getItem(pendingReceiptKey('po1'))).toBeNull();
  });
});
