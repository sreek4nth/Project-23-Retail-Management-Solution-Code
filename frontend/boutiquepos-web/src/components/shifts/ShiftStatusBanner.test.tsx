import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import ShiftStatusBanner from './ShiftStatusBanner';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const shops = [
  { shopId: 's1', legalEntityId: 'e1', legalEntityName: 'Demo Paints', code: 'S1', name: 'Main', capabilities: ['Sell'] },
  { shopId: 's2', legalEntityId: 'e1', legalEntityName: 'Demo Paints', code: 'S2', name: 'Town', capabilities: ['Sell'] },
];
let shopList = shops;
let currentShop = shops[0];
let current: unknown = null;

vi.mock('../../shop/ShopContext', () => ({
  useShop: () => ({ scope: { allShops: false, shops: shopList }, currentShop }),
}));
vi.mock('../../services/shifts/shiftsService', () => ({
  shiftsService: { getCurrent: () => Promise.resolve(current) },
}));

let root: Root;
let box: HTMLDivElement;

beforeEach(() => {
  box = document.createElement('div');
  root = createRoot(box);
  shopList = shops;
  currentShop = shops[0];
});
afterEach(() => act(() => root.unmount()));

async function show() {
  await act(async () => {
    root.render(<MemoryRouter><ShiftStatusBanner /></MemoryRouter>);
  });
}

describe('ShiftStatusBanner (W2 slice 2a)', () => {
  it('with shops, says billing needs a shift at a shop and counter', async () => {
    current = null;
    await show();
    expect(box.textContent).toContain('Open your shift at a shop and counter before billing.');
  });

  it('without shops, keeps the C4 cash-only message', async () => {
    shopList = [];
    current = null;
    await show();
    expect(box.textContent).toContain('Cash payments are blocked until you open your shift.');
  });

  it("shows the shift's shop and counter, and warns when the chosen shop differs", async () => {
    current = { shiftId: 'x', storeId: 'st', shopId: 's2', shopName: 'S2 – Town', counterId: 'c9', counterName: 'C1 – Counter 1',
                openedAt: '2026-12-21T05:00:00Z', businessDate: '2026-12-21', openingFloat: 0, status: 'Open' };
    await show();
    const text = box.querySelector('[data-testid="shift-billing-location"]')!.textContent;
    expect(text).toContain('S2 – Town');
    expect(text).toContain('C1 – Counter 1');
    expect(text).toContain("your shift's shop, not the shop chosen at the top");
  });

  it('warns when the open shift was opened before shops were set up', async () => {
    current = { shiftId: 'x', storeId: 'st', shopId: null, openedAt: '2026-12-21T05:00:00Z', businessDate: '2026-12-21',
                openingFloat: 0, status: 'Open' };
    await show();
    expect(box.textContent).toContain('Your shift has no shop.');
  });
});
