// W2 slice 2b (GAP-W2-003): a return sends an Idempotency-Key, and a retry after a lost
// response reuses it so the server replays instead of posting a second return.
import { describe, it, expect, beforeEach, vi } from 'vitest';
import { returnsService, PENDING_RETURN_KEY } from './returnsService';
import apiClient from '../../api/apiClient';

vi.mock('../../api/apiClient', () => ({
  default: { post: vi.fn(), get: vi.fn() },
}));

const request: any = {
  originalSaleId: 's1',
  items: [{ saleItemId: 'i1', returnQuantity: 1 }],
  returnReason: 'Wrong shade',
};

const headersOf = (callIndex: number) =>
  (apiClient.post as any).mock.calls[callIndex][2].headers;

describe('returnsService.processReturn idempotency (W2 slice 2b)', () => {
  beforeEach(() => {
    sessionStorage.clear();
    vi.clearAllMocks();
  });

  it('sends an Idempotency-Key header and clears it on success', async () => {
    (apiClient.post as any).mockResolvedValueOnce({ data: { saleReturnId: 'r1' } });
    await returnsService.processReturn(request);
    expect(headersOf(0)['Idempotency-Key']).toBeTruthy();
    expect(sessionStorage.getItem(PENDING_RETURN_KEY)).toBeNull();
  });

  it('lost response (network/5xx) keeps the key and the retry reuses it', async () => {
    (apiClient.post as any).mockRejectedValueOnce(new Error('Network Error'));
    await expect(returnsService.processReturn(request)).rejects.toBeTruthy();
    const firstKey = headersOf(0)['Idempotency-Key'];
    expect(sessionStorage.getItem(PENDING_RETURN_KEY)).toBe(firstKey);

    (apiClient.post as any).mockResolvedValueOnce({ data: { saleReturnId: 'r1' } });
    await returnsService.processReturn(request);
    expect(headersOf(1)['Idempotency-Key']).toBe(firstKey);
    expect(sessionStorage.getItem(PENDING_RETURN_KEY)).toBeNull();
  });

  it('a definite refusal (4xx) clears the key, so the next return gets a new one', async () => {
    (apiClient.post as any).mockRejectedValueOnce({ response: { status: 400 } });
    await expect(returnsService.processReturn(request)).rejects.toBeTruthy();
    expect(sessionStorage.getItem(PENDING_RETURN_KEY)).toBeNull();

    (apiClient.post as any).mockResolvedValueOnce({ data: { saleReturnId: 'r2' } });
    await returnsService.processReturn(request);
    expect(headersOf(1)['Idempotency-Key']).not.toBe(headersOf(0)['Idempotency-Key']);
  });
});
