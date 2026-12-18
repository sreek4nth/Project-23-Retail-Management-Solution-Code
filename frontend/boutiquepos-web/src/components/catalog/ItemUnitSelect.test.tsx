import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { variantUnitService } from '../../services/catalog/variantUnitService';
import ItemUnitSelect from './ItemUnitSelect';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../../services/catalog/variantUnitService', () => ({ variantUnitService: { getAll: vi.fn() } }));

const units = [
  { id: 'r1', unitId: 'u-pcs', code: 'PCS', name: 'Pieces', decimalPlaces: 0, factor: 1, isBase: true },
  { id: 'r2', unitId: 'u-box', code: 'BOX', name: 'Box', decimalPlaces: 1, factor: 12, isBase: false },
];

let root: Root;
let box: HTMLDivElement;

beforeEach(() => {
  vi.mocked(variantUnitService.getAll).mockReset().mockResolvedValue({ data: units } as never);
  box = document.createElement('div');
  root = createRoot(box);
});

afterEach(() => act(() => root.unmount()));

const show = (props: Partial<React.ComponentProps<typeof ItemUnitSelect>> = {}) =>
  act(async () => root.render(
    <ItemUnitSelect productId="p1" variantId="v1" value="" quantity={2} onChange={() => {}} {...props} />,
  ));

describe('ItemUnitSelect', () => {
  it('shows nothing for an item without units', async () => {
    vi.mocked(variantUnitService.getAll).mockResolvedValue({ data: [] } as never);
    await show();
    expect(box.querySelector('select')).toBeNull();
  });

  it('lists the base unit first and the extra units with their factor', async () => {
    await show();
    expect(Array.from(box.querySelector('select')!.options).map((o) => o.text)).toEqual(['PCS (base unit)', 'BOX (1 = 12 PCS)']);
    expect(box.textContent).not.toContain('Cost price is per');
  });

  it('shows the quantity in the base unit for another unit', async () => {
    await show({ value: 'u-box', quantity: 2.5 });
    expect(box.textContent).toContain('= 30 PCS. Cost price is per PCS.');
  });

  it('tells which unit was chosen (null = base unit)', async () => {
    const onChange = vi.fn();
    await show({ onChange });
    const select = box.querySelector('select')!;
    await act(async () => {
      select.value = 'u-box';
      select.dispatchEvent(new Event('change', { bubbles: true }));
    });
    expect(onChange).toHaveBeenLastCalledWith(units[1]);
    await act(async () => {
      select.value = '';
      select.dispatchEvent(new Event('change', { bubbles: true }));
    });
    expect(onChange).toHaveBeenLastCalledWith(null);
  });

  it('chooses the saved unit again when editing a line', async () => {
    const onChange = vi.fn();
    await show({ onChange, restore: { code: 'BOX', quantity: 3 } });
    expect(onChange).toHaveBeenCalledWith(units[1], 3);
  });
});
