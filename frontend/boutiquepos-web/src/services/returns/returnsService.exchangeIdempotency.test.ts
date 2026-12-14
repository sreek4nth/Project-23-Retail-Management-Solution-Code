// C4 runbook Step 5.4 — exchange retry safety from the normal React request.
// Mirrors services/billing/salesService.recovery.test.ts.
import { describe, it, expect, beforeEach, vi } from 'vitest';
import { returnsService, PENDING_EXCHANGE_KEY } from './returnsService';
import apiClient from '../../api/apiClient';

vi.mock('../../api/apiClient', () => ({
  default: { post: vi.fn(), get: vi.fn() },
}));

const request: any = {
  originalSaleId: 's1',
  returnItems: [{ saleItemId: 'i1', returnQuantity: 1 }],
  replacementItems: [{ productVariantId: 'v2', quantity: 1 }],
};

const headersOf = (callIndex: number) =>
  (apiClient.post as any).mock.calls[callIndex][2].headers;

describe('returnsService.processExchange idempotency (C4 Step 5.4)', () => {
  beforeEach(() => {
    sessionStorage.clear();
    vi.clearAllMocks();
  });

  it('sends an Idempotency-Key header', async () => {
    (apiClient.post as any).mockResolvedValueOnce({ data: { saleReturnId: 'r1' } });
    await returnsService.processExchange(request);
    expect(headersOf(0)['Idempotency-Key']).toBeTruthy();
  });

  it('lost response (5xx) keeps the key and the retry reuses it', async () => {
    (apiClient.post as any).mockRejectedValueOnce({ response: { status: 503 } });
    await expect(returnsService.processExchange(request)).rejects.toBeTruthy();
    const firstKey = headersOf(0)['Idempotency-Key'];
    expect(sessionStorage.getItem(PENDING_EXCHANGE_KEY)).toBe(firstKey);

    (apiClient.post as any).mockResolvedValueOnce({ data: { saleReturnId: 'r1' } });
    await returnsService.processExchange(request);
    expect(headersOf(1)['Idempotency-Key']).toBe(firstKey);
    expect(sessionStorage.getItem(PENDING_EXCHANGE_KEY)).toBeNull();
  });

  it('network failure (no response) keeps the key', async () => {
    (apiClient.post as any).mockRejectedValueOnce(new Error('Network Error'));
    await expect(returnsService.processExchange(request)).rejects.toBeTruthy();
    expect(sessionStorage.getItem(PENDING_EXCHANGE_KEY)).toBe(headersOf(0)['Idempotency-Key']);
  });

  it('definite rejection (4xx) clears the key so the next attempt is new', async () => {
    (apiClient.post as any).mockRejectedValueOnce({ response: { status: 400 } });
    await expect(returnsService.processExchange(request)).rejects.toBeTruthy();
    expect(sessionStorage.getItem(PENDING_EXCHANGE_KEY)).toBeNull();

    (apiClient.post as any).mockResolvedValueOnce({ data: { saleReturnId: 'r2' } });
    await returnsService.processExchange(request);
    expect(headersOf(1)['Idempotency-Key']).not.toBe(headersOf(0)['Idempotency-Key']);
  });

  it('does not touch the pending sale key', async () => {
    sessionStorage.setItem('pendingIdempotencyKey', 'sale-key');
    (apiClient.post as any).mockResolvedValueOnce({ data: { saleReturnId: 'r1' } });
    await returnsService.processExchange(request);
    expect(sessionStorage.getItem('pendingIdempotencyKey')).toBe('sale-key');
  });
});
