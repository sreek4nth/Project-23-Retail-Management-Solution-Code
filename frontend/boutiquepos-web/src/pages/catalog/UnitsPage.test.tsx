import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { AuthContext } from '../../auth/AuthContext';
import { unitService } from '../../services/catalog/unitService';
import UnitsPage from './UnitsPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../../services/catalog/unitService', () => ({
  unitService: { getAll: vi.fn(), create: vi.fn(), update: vi.fn(), setActive: vi.fn() },
}));

const units = [
  { id: 'u1', code: 'BOX', name: 'Box', decimalPlaces: 0, isActive: true },
  { id: 'u2', code: 'KG', name: 'Kilogram', decimalPlaces: 3, isActive: false },
];

let root: Root;
let box: HTMLDivElement;

beforeEach(() => {
  vi.mocked(unitService.getAll).mockReset().mockResolvedValue({ data: units } as never);
  vi.mocked(unitService.create).mockReset().mockResolvedValue({ data: { ...units[0], id: 'u3', code: 'PCS' } } as never);
  vi.mocked(unitService.update).mockReset().mockResolvedValue({ data: units[0] } as never);
  vi.mocked(unitService.setActive).mockReset().mockResolvedValue({ data: units[1] } as never);
  box = document.createElement('div');
  root = createRoot(box);
});

afterEach(() => act(() => root.unmount()));

const showAs = (role: string) =>
  act(async () => {
    const user = { userId: 'u1', email: '', fullName: '', role, token: '' };
    root.render(
      <AuthContext.Provider value={{ user, login: () => {}, logout: () => {}, isAuthenticated: true }}>
        <UnitsPage />
      </AuthContext.Provider>,
    );
  });

const button = (text: string, index = 0) => Array.from(box.querySelectorAll('button')).filter((b) => b.textContent === text)[index];
const input = (placeholder: string) => box.querySelector<HTMLInputElement>(`input[placeholder="${placeholder}"]`)!;
const type = async (el: HTMLInputElement, text: string) => {
  const setValue = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
  await act(async () => {
    setValue.call(el, text);
    el.dispatchEvent(new Event('input', { bubbles: true }));
  });
};

describe('UnitsPage', () => {
  it('lists active and inactive units', async () => {
    await showAs('StoreManager');
    expect(unitService.getAll).toHaveBeenCalledWith();
    expect(box.textContent).toContain('BOX');
    expect(box.textContent).toContain('Inactive');
    expect(button('Activate')).toBeDefined();
  });

  it('adds a unit', async () => {
    await showAs('BoutiqueOwner');
    await type(input('e.g. BOX'), 'pcs');
    await type(input('e.g. Box'), 'Pieces');
    await act(async () => box.querySelector('form')!.requestSubmit());
    expect(unitService.create).toHaveBeenCalledWith({ code: 'pcs', name: 'Pieces', decimalPlaces: 0 });
    expect(box.textContent).toContain('Unit PCS added.');
  });

  it('edits the name but not the code', async () => {
    await showAs('BoutiqueOwner');
    await act(async () => button('Edit').click());
    expect(input('e.g. BOX').disabled).toBe(true);
    await type(input('e.g. Box'), 'Carton box');
    await act(async () => box.querySelector('form')!.requestSubmit());
    expect(unitService.update).toHaveBeenCalledWith('u1', { name: 'Carton box', decimalPlaces: 0 });
  });

  it('shows only the list to a cashier', async () => {
    await showAs('Cashier');
    expect(box.querySelector('form')).toBeNull();
    expect(button('Edit')).toBeUndefined();
    expect(box.textContent).toContain('BOX');
  });
});
