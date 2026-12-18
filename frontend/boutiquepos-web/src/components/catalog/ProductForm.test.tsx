import { describe, it, expect, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { ProductForm } from './ProductForm';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let root: Root;
let box: HTMLDivElement;

const brandSelect = async (brandRequired?: boolean) => {
  box = document.createElement('div');
  document.body.appendChild(box);
  root = createRoot(box);
  await act(async () => root.render(
    <ProductForm
      categories={[{ id: 'c1', name: 'Paints' }] as never}
      brands={[{ id: 'b1', name: 'Asian' }] as never}
      brandRequired={brandRequired}
      onSubmit={async () => {}}
      onCancel={() => {}}
    />,
  ));
  return Array.from(box.querySelectorAll('select')).find((s) => s.value === '' && s.options[1]?.text === 'Asian')!;
};

afterEach(() => {
  act(() => root.unmount());
  box.remove();
});

describe('ProductForm brand', () => {
  it('is optional by default', async () => {
    const select = await brandSelect();
    expect(select.required).toBe(false);
    expect(select.options[0].text).toBe('No brand');
  });

  it('is required when the company setting is on', async () => {
    const select = await brandSelect(true);
    expect(select.required).toBe(true);
    expect(select.options[0].text).toBe('Select brand...');
    expect(select.closest('div')!.querySelector('label')!.textContent).toContain('*');
  });
});