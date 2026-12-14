import { describe, it, expect, beforeEach, vi } from 'vitest';
import { salesService } from './salesService';
import apiClient from '../../api/apiClient';

vi.mock('../../api/apiClient', () => ({
  default: { post: vi.fn(), get: vi.fn() },
}));

describe('C2 Correction A (final) — unresolved operation identity', () => {
  beforeEach(() => {
    sessionStorage.clear();
    vi.clearAllMocks();
  });

  const baseRequest: any = {
    items: [{ productVariantId: 'p1', quantity: 1, lineDiscountType: null, lineDiscountValue: null }],
    customerId: undefined,
    invoiceDiscountType: undefined,
    invoiceDiscountValue: undefined,
    payments: [{ paymentMode: 'Cash', amount: 525 }],
  };

  it('lost response (5xx) preserves the original key across a changed cart', async () => {
    // 1. First attempt — 5xx (uncertain outcome)
    (apiClient.post as any).mockRejectedValueOnce({ response: { status: 500 } });
    try {
      await salesService.completeSale({ ...baseRequest });
    } catch {
      // expected
    }

    const firstKey = sessionStorage.getItem('pendingIdempotencyKey');
    expect(firstKey).not.toBeNull();

    // 2. Cashier changes the cart (different signature)
    const changedRequest: any = {
      ...baseRequest,
      items: [{ productVariantId: 'p1', quantity: 2, lineDiscountType: null, lineDiscountValue: null }],
      payments: [{ paymentMode: 'Cash', amount: 1050 }],
    };

    // 3. Second attempt — server responds 200
    (apiClient.post as any).mockResolvedValueOnce({ data: { saleId: 's1', invoiceNumber: 'INV-1' } });
    await salesService.completeSale(changedRequest);

    // 4. The Idempotency-Key header sent must be the SAME as the first attempt.
    const secondCallHeaders = (apiClient.post as any).mock.calls[1][2].headers;
    expect(secondCallHeaders['Idempotency-Key']).toBe(firstKey);
  });

  it('lost response (network error) preserves the original key across a changed cart', async () => {
    // 1. First attempt — network error (no response object)
    (apiClient.post as any).mockRejectedValueOnce(new Error('Network Error'));
    try {
      await salesService.completeSale({ ...baseRequest });
    } catch {
      // expected
    }

    const firstKey = sessionStorage.getItem('pendingIdempotencyKey');
    expect(firstKey).not.toBeNull();

    // 2. Changed cart
    const changedRequest: any = {
      ...baseRequest,
      items: [{ productVariantId: 'p1', quantity: 3, lineDiscountType: null, lineDiscountValue: null }],
      payments: [{ paymentMode: 'Cash', amount: 1575 }],
    };

    // 3. Second attempt — success
    (apiClient.post as any).mockResolvedValueOnce({ data: { saleId: 's2', invoiceNumber: 'INV-2' } });
    await salesService.completeSale(changedRequest);

    const secondCallHeaders = (apiClient.post as any).mock.calls[1][2].headers;
    expect(secondCallHeaders['Idempotency-Key']).toBe(firstKey);
  });

  it('after a successful post, the next sale uses a NEW key', async () => {
    // 1. Successful sale
    (apiClient.post as any).mockResolvedValueOnce({ data: { saleId: 's1', invoiceNumber: 'INV-1' } });
    await salesService.completeSale({ ...baseRequest });

    expect(sessionStorage.getItem('pendingIdempotencyKey')).toBeNull();

    // 2. Brand new sale
    (apiClient.post as any).mockResolvedValueOnce({ data: { saleId: 's2', invoiceNumber: 'INV-2' } });
    await salesService.completeSale({ ...baseRequest });

    const firstCallHeaders = (apiClient.post as any).mock.calls[0][2].headers;
    const secondCallHeaders = (apiClient.post as any).mock.calls[1][2].headers;
    expect(secondCallHeaders['Idempotency-Key']).not.toBe(firstCallHeaders['Idempotency-Key']);
  });
});