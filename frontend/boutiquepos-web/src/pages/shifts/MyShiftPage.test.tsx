import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import MyShiftPage from './MyShiftPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const open = vi.fn();
type Shop = { shopId: string; legalEntityId: string; legalEntityName: string; code: string; name: string;
              capabilities: string[]; counters: { counterId: string; code: string; name: string }[] };
let currentShop: Shop;

vi.mock('../../shop/ShopContext', () => ({
  useShop: () => ({ scope: { allShops: false, shops: [currentShop] }, currentShop }),
}));
vi.mock('../../services/shifts/shiftsService', () => ({
  shiftsService: { getCurrent: () => Promise.resolve(null), open: (req: unknown) => open(req) },
}));

let root: Root;
let box: HTMLDivElement;

beforeEach(() => {
  open.mockReset();
  open.mockResolvedValue({});
  box = document.createElement('div');
  root = createRoot(box);
});
afterEach(() => act(() => root.unmount()));

function setValue(el: HTMLInputElement, value: string) {
  const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
  setter.call(el, value);
  el.dispatchEvent(new Event('input', { bubbles: true }));
}

async function render() {
  await act(async () => { root.render(<MemoryRouter><MyShiftPage /></MemoryRouter>); });
}

async function clickOpen() {
  const button = Array.from(box.querySelectorAll("button")).find((b) => b.textContent === 'Open shift')!;
  await act(async () => { button.click(); });
}

describe('MyShiftPage open shift (W2 slice 2a)', () => {
  it("sends the current shop and its only counter", async () => {
    currentShop = { shopId: 's1', legalEntityId: 'e1', legalEntityName: 'Demo Paints', code: 'S1', name: 'Main',
                    capabilities: ['Sell'], counters: [{ counterId: 'c1', code: 'C1', name: 'Counter 1' }] };
    await render();
    expect(box.querySelector('[data-testid="shift-shop-counter"]')!.textContent).toContain('S1 – Main');
    await act(async () => { setValue(box.querySelector('#opening-float') as HTMLInputElement, '1000'); });
    await clickOpen();
    expect(open).toHaveBeenCalledWith({ openingFloat: 1000, shopId: 's1', counterId: 'c1' });
  });

  it('asks for a counter when the shop has several, and does not open without one', async () => {
    currentShop = { shopId: 's1', legalEntityId: 'e1', legalEntityName: 'Demo Paints', code: 'S1', name: 'Main',
                    capabilities: ['Sell'], counters: [
                      { counterId: 'c1', code: 'C1', name: 'Counter 1' },
                      { counterId: 'c2', code: 'C2', name: 'Counter 2' }] };
    await render();
    await act(async () => { setValue(box.querySelector('#opening-float') as HTMLInputElement, '500'); });
    await clickOpen();
    expect(open).not.toHaveBeenCalled();
    expect(box.textContent).toContain('Choose the counter you are working at.');
  });

  it('says when the shop has no counter', async () => {
    currentShop = { shopId: 's1', legalEntityId: 'e1', legalEntityName: 'Demo Paints', code: 'S1', name: 'Main',
                    capabilities: ['Sell'], counters: [] };
    await render();
    expect(box.textContent).toContain('This shop has no active counter.');
  });
});
