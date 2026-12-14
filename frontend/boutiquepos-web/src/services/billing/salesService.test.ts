import { describe, it, expect, beforeEach, vi } from 'vitest';
import { salesService } from './salesService';
import apiClient from '../../api/apiClient';

vi.mock('../../api/apiClient', () => ({
  default: { post: vi.fn() }
}));

describe('salesService idempotency signature (DEF-C1-07)', () => {
  beforeEach(() => {
    sessionStorage.clear();
    vi.clearAllMocks();
  });

  const baseRequest: any = {
    items: [{ productId: 'p1', qty: 1, price: 100, discount: 0 }],
    customerId: 'walk-in',
    payments: [{ method: 'CASH', amount: 100 }],
    discount: 0,
  };

  const failWithServerError = () => {
    (apiClient.post as any).mockRejectedValueOnce({
      response: { status: 500 },
      message: 'Simulated server error',
    });
  };

  it('reuses the same key even when payment method changes after a failed attempt (C2 Correction A)', async () => {
    failWithServerError();
    try { await salesService.completeSale({ ...baseRequest }); } catch {}
    const firstKey = sessionStorage.getItem('pendingIdempotencyKey');
    expect(firstKey).not.toBeNull();

    failWithServerError();
    try {
      await salesService.completeSale({
        ...baseRequest,
        payments: [{ method: 'CARD', amount: 100 }],
      });
    } catch {}
    const secondKey = sessionStorage.getItem('pendingIdempotencyKey');
    expect(secondKey).not.toBeNull();
    expect(secondKey).toBe(firstKey);
  });

  it('reuses the same key even when item quantity changes after a failed attempt (C2 Correction A)', async () => {
    failWithServerError();
    try { await salesService.completeSale({ ...baseRequest }); } catch {}
    const firstKey = sessionStorage.getItem('pendingIdempotencyKey');

    failWithServerError();
    try {
      await salesService.completeSale({
        ...baseRequest,
        items: [{ productId: 'p1', qty: 2, price: 100, discount: 0 }],
      });
    } catch {}
    const secondKey = sessionStorage.getItem('pendingIdempotencyKey');
    expect(secondKey).toBe(firstKey);
  });

  it('reuses the same key even when a discount changes after a failed attempt (C2 Correction A)', async () => {
    failWithServerError();
    try { await salesService.completeSale({ ...baseRequest }); } catch {}
    const firstKey = sessionStorage.getItem('pendingIdempotencyKey');

    failWithServerError();
    try { await salesService.completeSale({ ...baseRequest, discount: 10 }); } catch {}
    const secondKey = sessionStorage.getItem('pendingIdempotencyKey');
    expect(secondKey).toBe(firstKey);
  });

  it('reuses the same key when the exact same cart is retried after failure', async () => {
    failWithServerError();
    try { await salesService.completeSale({ ...baseRequest }); } catch {}
    const firstKey = sessionStorage.getItem('pendingIdempotencyKey');
    expect(firstKey).not.toBeNull();

    failWithServerError();
    try { await salesService.completeSale({ ...baseRequest }); } catch {}
    const secondKey = sessionStorage.getItem('pendingIdempotencyKey');
    expect(secondKey).toBe(firstKey);
  });

  it('produces the same key regardless of key order', async () => {
    failWithServerError();
    try { await salesService.completeSale({ ...baseRequest }); } catch {}
    const firstKey = sessionStorage.getItem('pendingIdempotencyKey');

    const reordered: any = {
      discount: 0,
      payments: [{ amount: 100, method: 'CASH' }],
      customerId: 'walk-in',
      items: [{ discount: 0, price: 100, qty: 1, productId: 'p1' }],
    };
    failWithServerError();
    try { await salesService.completeSale(reordered); } catch {}
    const secondKey = sessionStorage.getItem('pendingIdempotencyKey');
    expect(secondKey).toBe(firstKey);
  });

  it('clears the key after a successful post', async () => {
    (apiClient.post as any).mockResolvedValueOnce({ data: {} });
    await salesService.completeSale({ ...baseRequest });
    const keyAfterSuccess = sessionStorage.getItem('pendingIdempotencyKey');
    expect(keyAfterSuccess).toBeNull();
  });
});

