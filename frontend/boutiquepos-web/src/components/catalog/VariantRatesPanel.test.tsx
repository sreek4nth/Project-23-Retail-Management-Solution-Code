import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { variantRateService } from '../../services/catalog/variantRateService';
import VariantRatesPanel from './VariantRatesPanel';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../../services/catalog/variantRateService', () => ({
  variantRateService: { getAll: vi.fn(), save: vi.fn(), getHistory: vi.fn(), getNames: vi.fn() },
}));

const rates = [
  { slot: 1, price: 100 }, { slot: 2, price: null }, { slot: 3, price: 92.5 }, { slot: 4, price: null }, { slot: 5, price: null },
];

let root: Root;
let box: HTMLDivElement;
const inputs = () => Array.from(box.querySelectorAll<HTMLInputElement>('input[type=number]'));

beforeEach(() => {
  vi.mocked(variantRateService.getAll).mockReset().mockResolvedValue({ data: rates } as never);
  vi.mocked(variantRateService.save).mockReset().mockResolvedValue({ data: rates } as never);
  vi.mocked(variantRateService.getHistory).mockReset().mockResolvedValue({
    data: [{ slot: 1, oldPrice: 90, newPrice: 100, changedByUserId: 'u1', changedByName: 'Asha', changedAt: '2026-12-18T08:00:00Z' }],
  } as never);
  vi.mocked(variantRateService.getNames).mockReset().mockResolvedValue(['Retail', 'Wholesale', 'Dealer', 'Rate 4', 'Rate 5']);
  box = document.createElement('div');
  root = createRoot(box);
});

afterEach(() => act(() => root.unmount()));

const show = (canChange = true) =>
  act(async () => root.render(
    <VariantRatesPanel productId="p1" variantId="v1" sku="PR1-1L" canChange={canChange} onClose={() => {}} />,
  ));

describe('VariantRatesPanel', () => {
  it('shows the five rates with the names from settings, and the changes', async () => {
    await show();
    expect(inputs().map((i) => i.value)).toEqual(['100', '', '92.5', '', '']);
    expect(box.textContent).toContain('Wholesale (₹)');
    expect(box.textContent).toContain('₹90.00');
    expect(box.textContent).toContain('Asha');
  });

  it('saves all five slots; an empty rate is sent as none', async () => {
    await show();
    const setValue = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
    await act(async () => {
      setValue.call(inputs()[1], '95');
      inputs()[1].dispatchEvent(new Event('input', { bubbles: true }));
    });
    await act(async () => box.querySelector('form')!.requestSubmit());
    expect(variantRateService.save).toHaveBeenCalledWith('p1', 'v1', [
      { slot: 1, price: 100 }, { slot: 2, price: 95 }, { slot: 3, price: 92.5 }, { slot: 4, price: null }, { slot: 5, price: null },
    ]);
    expect(box.textContent).toContain('Rates saved.');
  });

  it('is read only for a cashier, without the change history', async () => {
    await show(false);
    expect(inputs().every((i) => i.disabled)).toBe(true);
    expect(box.textContent).not.toContain('Save rates');
    expect(variantRateService.getHistory).not.toHaveBeenCalled();
  });
});
