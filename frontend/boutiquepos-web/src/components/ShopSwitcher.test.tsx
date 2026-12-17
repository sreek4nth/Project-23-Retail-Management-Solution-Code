import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import ShopSwitcher from './ShopSwitcher';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let billOpen = false;
const shops = [
  { shopId: 's1', legalEntityName: 'Sample', code: 'S1', name: 'Main' },
  { shopId: 's2', legalEntityName: 'Sample', code: 'S2', name: 'City' },
];

vi.mock('../shop/ShopContext', () => ({
  useShop: () => ({ scope: { allShops: true, shops }, currentShop: shops[0], error: '', billOpen }),
}));

let root: Root;
let box: HTMLDivElement;

beforeEach(() => {
  box = document.createElement('div');
  root = createRoot(box);
});

afterEach(() => act(() => root.unmount()));

describe('ShopSwitcher', () => {
  it('lets the user change shop when no bill is open', () => {
    billOpen = false;
    act(() => root.render(<ShopSwitcher />));
    expect(box.querySelector('select')!.disabled).toBe(false);
  });

  it('locks the shop and says why while a bill is open', () => {
    billOpen = true;
    act(() => root.render(<ShopSwitcher />));
    expect(box.querySelector('select')!.disabled).toBe(true);
    expect(box.textContent).toContain('Finish, hold or clear the bill to change shop.');
  });
});