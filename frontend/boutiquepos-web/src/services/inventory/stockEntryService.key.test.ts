// W6-0a (GAP-W6-003, cross-track F-01 class): every stock entry is sent with an Idempotency-Key; the same entry
// sent again after a lost answer or a server error reuses it (the server returns the first entry); success or a
// refusal clears it; a changed entry gets a new key.
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { stockEntryService } from './stockEntryService';

const post = vi.fn();
vi.mock('../../api/apiClient', () => ({ default: { post: (...a: unknown[]) => post(...a), get: vi.fn() } }));

const entry = { productVariantId: 'v1', quantity: 5, costPrice: 60, entryDate: '2026-12-24' };
const keyOf = (call: number) => (post.mock.calls[call][2] as { headers: Record<string, string> }).headers['Idempotency-Key'];

describe('stockEntryService key (W6-0a)', () => {
  beforeEach(() => { post.mockReset(); sessionStorage.clear(); });

  it('reuses the key for the same entry after a lost answer, then a new entry gets a new key', async () => {
    post.mockRejectedValueOnce(new Error('Network Error'));
    await expect(stockEntryService.addStockEntry(entry as never)).rejects.toThrow();
    expect(keyOf(0)).toBeTruthy();

    post.mockResolvedValueOnce({ data: { stockEntryId: 's1', isReplay: true } });
    await stockEntryService.addStockEntry(entry as never);
    expect(keyOf(1)).toBe(keyOf(0));

    post.mockResolvedValueOnce({ data: { stockEntryId: 's2' } });
    await stockEntryService.addStockEntry(entry as never);
    expect(keyOf(2)).not.toBe(keyOf(0));
  });

  it('keeps the key after a server error, clears it after a refusal, and a changed entry gets a new key', async () => {
    post.mockRejectedValueOnce({ response: { status: 503 } });
    await expect(stockEntryService.addStockEntry(entry as never)).rejects.toBeTruthy();
    post.mockRejectedValueOnce({ response: { status: 400 } });
    await expect(stockEntryService.addStockEntry(entry as never)).rejects.toBeTruthy();
    expect(keyOf(1)).toBe(keyOf(0));

    post.mockRejectedValueOnce(new Error('Network Error'));
    await expect(stockEntryService.addStockEntry(entry as never)).rejects.toThrow();
    expect(keyOf(2)).not.toBe(keyOf(1));   // cleared by the refusal

    post.mockResolvedValueOnce({ data: { stockEntryId: 's3' } });
    await stockEntryService.addStockEntry({ ...entry, quantity: 6 } as never);
    expect(keyOf(3)).not.toBe(keyOf(2));   // a changed entry is a new request
  });
});
