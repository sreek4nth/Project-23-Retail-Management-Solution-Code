import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { AxiosError, type AxiosResponse } from 'axios';
import { unitService } from '../../services/catalog/unitService';
import { variantUnitService } from '../../services/catalog/variantUnitService';
import VariantUnitsPanel from './VariantUnitsPanel';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../../services/catalog/unitService', () => ({ unitService: { getAll: vi.fn() } }));
vi.mock('../../services/catalog/variantUnitService', () => ({
  variantUnitService: { getAll: vi.fn(), setBase: vi.fn(), add: vi.fn(), changeFactor: vi.fn(), remove: vi.fn() },
}));

const PCS = { id: 'u-pcs', code: 'PCS', name: 'Pieces', decimalPlaces: 0, isActive: true };
const BOX = { id: 'u-box', code: 'BOX', name: 'Box', decimalPlaces: 0, isActive: true };
const basePcs = { id: 'r1', unitId: 'u-pcs', code: 'PCS', name: 'Pieces', decimalPlaces: 0, factor: 1, isBase: true };
const box12 = { id: 'r2', unitId: 'u-box', code: 'BOX', name: 'Box', decimalPlaces: 0, factor: 12, isBase: false };

let root: Root;
let box: HTMLDivElement;
const button = (text: string) => Array.from(box.querySelectorAll('button')).find((b) => b.textContent === text)!;
const select = () => box.querySelector('form select') as HTMLSelectElement;
const setSelect = async (value: string) => {
  await act(async () => {
    select().value = value;
    select().dispatchEvent(new Event('change', { bubbles: true }));
  });
};
const typeIn = async (input: HTMLInputElement, text: string) => {
  const setValue = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
  await act(async () => {
    setValue.call(input, text);
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });
};

const show = (canChange = true) =>
  act(async () => root.render(
    <VariantUnitsPanel productId="p1" variantId="v1" sku="PR1-1L" canChange={canChange} onClose={() => {}} />,
  ));

beforeEach(() => {
  vi.mocked(unitService.getAll).mockReset().mockResolvedValue({ data: [PCS, BOX] } as never);
  vi.mocked(variantUnitService.getAll).mockReset().mockResolvedValue({ data: [] } as never);
  vi.mocked(variantUnitService.setBase).mockReset().mockResolvedValue({ data: [basePcs] } as never);
  vi.mocked(variantUnitService.add).mockReset().mockResolvedValue({ data: [basePcs, box12] } as never);
  box = document.createElement('div');
  document.body.appendChild(box);
  root = createRoot(box);
});

afterEach(() => {
  act(() => root.unmount());
  box.remove();
});

describe('VariantUnitsPanel', () => {
  it('sets the base unit first', async () => {
    await show();
    expect(unitService.getAll).toHaveBeenCalledWith(true); // active units only
    expect(box.textContent).toContain('No base unit yet');
    await setSelect('u-pcs');
    await act(async () => button('Set base unit').click());
    expect(variantUnitService.setBase).toHaveBeenCalledWith('p1', 'v1', 'u-pcs');
    expect(box.textContent).toContain('(base unit)');
  });

  it('adds an extra unit with its factor', async () => {
    vi.mocked(variantUnitService.getAll).mockResolvedValue({ data: [basePcs] } as never);
    await show();
    expect(Array.from(select().options).map((o) => o.text)).toEqual(['Choose a unit...', 'BOX – Box']); // PCS already used
    await setSelect('u-box');
    await typeIn(box.querySelector('input[placeholder="e.g. 12"]')!, '12');
    await act(async () => button('Add unit').click());
    expect(variantUnitService.add).toHaveBeenCalledWith('p1', 'v1', 'u-box', 12);
    expect(box.textContent).toContain('1 BOX = 12 PCS');
  });

  it('shows the server reason when a factor is refused', async () => {
    vi.mocked(variantUnitService.getAll).mockResolvedValue({ data: [basePcs] } as never);
    const response = { status: 400, data: { error: '1 of this unit would be 12.5 PCS, but PCS allows 0 decimal places.' } } as AxiosResponse;
    vi.mocked(variantUnitService.add).mockRejectedValue(new AxiosError('400', '400', undefined, undefined, response));
    await show();
    await setSelect('u-box');
    await typeIn(box.querySelector('input[placeholder="e.g. 12"]')!, '12.5');
    await act(async () => button('Add unit').click());
    expect(box.textContent).toContain('PCS allows 0 decimal places');
  });

  it('shows units without change buttons to a cashier', async () => {
    vi.mocked(variantUnitService.getAll).mockResolvedValue({ data: [basePcs, box12] } as never);
    await show(false);
    expect(box.textContent).toContain('1 BOX = 12 PCS');
    expect(box.querySelector('form')).toBeNull();
    expect(button('Remove')).toBeUndefined();
  });
});
