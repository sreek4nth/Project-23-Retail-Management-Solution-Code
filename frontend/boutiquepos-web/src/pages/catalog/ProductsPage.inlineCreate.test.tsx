import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { AxiosError, type AxiosResponse } from 'axios';
import { categoryService } from '../../services/catalog/categoryService';
import { brandService } from '../../services/catalog/brandService';
import ProductsPage from './ProductsPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../../services/catalog/productService', () => ({
  productService: { getPage: () => Promise.resolve({ data: { items: [], totalCount: 0, page: 1, totalPages: 1 } }) },
}));
vi.mock('../../services/catalog/categoryService', () => ({ categoryService: { getAll: vi.fn(), create: vi.fn() } }));
vi.mock('../../services/catalog/brandService', () => ({ brandService: { getAll: vi.fn(), create: vi.fn() } }));
vi.mock('../../services/settings/settingsService', () => ({ settingsService: { getEffective: () => Promise.resolve({ data: [] }) } }));

let root: Root;
let box: HTMLDivElement;
const button = (text: string) => Array.from(box.querySelectorAll('button')).find((b) => b.textContent?.trim() === text)!;
// Only the product form's lists (the page also has filter lists with the same names).
const selectWith = (optionText: string) =>
  Array.from(box.querySelector('form')!.querySelectorAll('select')).find((s) => Array.from(s.options).some((o) => o.text === optionText))!;

const typeName = async (label: string, text: string) => {
  const input = box.querySelector<HTMLInputElement>(`input[aria-label="${label}"]`)!;
  const setValue = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
  await act(async () => {
    setValue.call(input, text);
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });
};

beforeEach(async () => {
  vi.mocked(categoryService.getAll).mockReset().mockResolvedValue({ data: [{ id: 'c1', name: 'Paints' }] } as never);
  vi.mocked(brandService.getAll).mockReset().mockResolvedValue({ data: [] } as never);
  vi.mocked(categoryService.create).mockReset().mockResolvedValue({ data: { id: 'c2', name: 'Adhesives' } } as never);
  vi.mocked(brandService.create).mockReset().mockResolvedValue({ data: { id: 'b9', name: 'Fevicol' } } as never);
  box = document.createElement('div');
  document.body.appendChild(box);
  root = createRoot(box);
  await act(async () => root.render(<MemoryRouter><ProductsPage /></MemoryRouter>));
  await act(async () => button('+ Add Product').click());
});

afterEach(() => {
  act(() => root.unmount());
  box.remove();
});

describe('ProductsPage: add a category or brand inside the product form', () => {
  it('adds a category and selects it', async () => {
    await act(async () => button('+ New category').click());
    await typeName('New category name', '  Adhesives ');
    await act(async () => button('Add').click());
    expect(categoryService.create).toHaveBeenCalledWith({ name: 'Adhesives' });
    expect(selectWith('Adhesives').value).toBe('c2');
    expect(box.querySelector('input[aria-label="New category name"]')).toBeNull();
  });

  it('adds a brand and selects it', async () => {
    await act(async () => button('+ New brand').click());
    await typeName('New brand name', 'Fevicol');
    await act(async () => button('Add').click());
    expect(brandService.create).toHaveBeenCalledWith({ name: 'Fevicol' });
    expect(selectWith('Fevicol').value).toBe('b9');
  });

  it('shows the server error and keeps the box open', async () => {
    const response = { status: 400, data: { error: "A brand named 'Fevicol' already exists." } } as AxiosResponse;
    vi.mocked(brandService.create).mockRejectedValue(new AxiosError('400', '400', undefined, undefined, response));
    await act(async () => button('+ New brand').click());
    await typeName('New brand name', 'Fevicol');
    await act(async () => button('Add').click());
    expect(box.textContent).toContain("A brand named 'Fevicol' already exists.");
    expect(box.querySelector('input[aria-label="New brand name"]')).not.toBeNull();
  });

  it('does not save an empty name', async () => {
    await act(async () => button('+ New category').click());
    await act(async () => button('Add').click());
    expect(categoryService.create).not.toHaveBeenCalled();
    expect(box.textContent).toContain('Enter a category name.');
  });
});
