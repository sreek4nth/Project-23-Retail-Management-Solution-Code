// W3 slice 6 (check W3-03): the templates screen tries rules on a document without saving, saves an
// edit as a new version of the same template, and adds an item match for the supplier.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import SupplierTemplatesPage from './SupplierTemplatesPage';
import type { SupplierDocumentTemplate } from '../../types/supplierDocument';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const save = vi.fn(), tryOn = vi.fn(), addAlias = vi.fn();
const template: SupplierDocumentTemplate = {
  templateId: 't1', familyId: 'f1', version: 1, isCurrent: true, isActive: true, supplierId: 'sup1', supplierName: 'Demo Paint Distributors',
  name: 'Demo bill', createdAt: '2026-12-22T04:00:00Z',
  rules: { matchText: '29AAAAA0000A1Z5', billNumberPattern: 'Invoice No:\\s*(?<v>\\S+)', dateFormats: ['dd-MM-yyyy'], linePattern: '(?<item>.+) (?<qty>\\d+) (?<rate>[\\d.]+)' },
};
vi.mock('../../services/purchasing/supplierTemplateService', async (orig) => {
  const real = await orig<typeof import('../../services/purchasing/supplierTemplateService')>();
  return {
    ...real,
    supplierTemplateService: {
      list: () => Promise.resolve([template]), versions: () => Promise.resolve([]), aliases: () => Promise.resolve([]),
      save: (...a: unknown[]) => save(...a), tryOn: (...a: unknown[]) => tryOn(...a), addAlias: (...a: unknown[]) => addAlias(...a),
      setActive: () => Promise.resolve(template), removeAlias: () => Promise.resolve(),
    },
  };
});
vi.mock('../../services/purchasing/supplierDocumentService', async (orig) => {
  const real = await orig<typeof import('../../services/purchasing/supplierDocumentService')>();
  return { ...real, supplierDocumentService: { list: () => Promise.resolve({ items: [{ documentId: 'd1', fileName: 'demo.pdf', status: 'ReviewRequired', extractionMethod: 'Manual', draftVersion: 1, createdAt: '' }], totalCount: 1, page: 1, pageSize: 25 }) } };
});
vi.mock('../../services/supplier/supplierService', () => ({
  supplierService: { getAll: () => Promise.resolve([{ supplierId: 'sup1', supplierCode: 'SUP-1', name: 'Demo Paint Distributors', isActive: true }]) },
}));
vi.mock('../../components/catalog/VariantPicker', () => ({
  variantLabel: (v: { productName: string; sku: string }) => `${v.productName} — ${v.sku}`,
  default: ({ onSelect }: { onSelect: (i: unknown) => void }) => (
    <button type="button" onClick={() => onSelect({ productVariantId: 'v1', productName: 'Demo emulsion 4L', sku: 'EMU-4L' })}>pick emulsion</button>
  ),
}));

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { [save, tryOn, addAlias].forEach(f => f.mockReset()); box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); });
afterEach(() => { act(() => root.unmount()); box.remove(); });

const button = (text: string) => Array.from(box.querySelectorAll('button')).find(b => b.textContent?.includes(text)) as HTMLButtonElement;
async function change(el: HTMLInputElement | HTMLSelectElement, value: string) {
  const proto = el instanceof HTMLSelectElement ? HTMLSelectElement.prototype : HTMLInputElement.prototype;
  await act(async () => {
    Object.getOwnPropertyDescriptor(proto, 'value')!.set!.call(el, value);
    el.dispatchEvent(new Event(el instanceof HTMLSelectElement ? 'change' : 'input', { bubbles: true }));
  });
}

describe('SupplierTemplatesPage', () => {
  it('tries without saving, then saves the edit as the next version', async () => {
    await act(async () => { root.render(<MemoryRouter><SupplierTemplatesPage /></MemoryRouter>); });
    await change(box.querySelector('#tpl-supplier') as HTMLSelectElement, 'sup1');
    expect(box.querySelector('[data-testid="tpl-list"]')?.textContent).toContain('Demo bill');
    await act(async () => { button('Edit').click(); });
    expect(box.textContent).toContain('saving makes version 2');

    tryOn.mockResolvedValue({ ruleProblems: [], matchTextFound: true, notes: [], printedTotal: 1180,
      draft: { billNumber: 'SPD/501', billDate: '2026-12-20', lines: [{ supplierItemText: 'EMULSION WHITE 4LTR', productLabel: null, quantity: 10, freeQuantity: 0, unitCost: 100, lineDiscountAmount: 0, taxRate: 18, taxAmount: 180 }],
        uncertainFields: [], billDiscountAmount: 0, freightAmount: 0, otherChargesAmount: 0, roundingAmount: 0 } });
    await change(box.querySelector('select[aria-label="Document to try on"]') as HTMLSelectElement, 'd1');
    await act(async () => { button('Try').click(); });
    expect(tryOn).toHaveBeenCalledWith('sup1', 'd1', expect.objectContaining({ matchText: '29AAAAA0000A1Z5' }));
    expect(save).not.toHaveBeenCalled();
    expect(box.querySelector('[data-testid="tpl-preview"]')?.textContent).toContain('EMULSION WHITE 4LTR');

    save.mockResolvedValue({ ...template, version: 2, templateId: 't2' });
    await change(box.querySelector('#tpl-freightPattern') as HTMLInputElement, 'Freight\\s+(?<v>[\\d.]+)');
    await act(async () => { button('Save as new version').click(); });
    expect(save).toHaveBeenCalledWith(expect.objectContaining({ familyId: 'f1', expectedVersion: 1, supplierId: 'sup1',
      rules: expect.objectContaining({ freightPattern: 'Freight\\s+(?<v>[\\d.]+)' }) }));
    expect(box.textContent).toContain('Saved as version 2');
  });

  it('adds an item match for the supplier', async () => {
    addAlias.mockResolvedValue({});
    await act(async () => { root.render(<MemoryRouter><SupplierTemplatesPage /></MemoryRouter>); });
    await change(box.querySelector('#tpl-supplier') as HTMLSelectElement, 'sup1');
    await change(box.querySelector('input[aria-label="Text on supplier bill"]') as HTMLInputElement, 'EMULSION WHITE 4LTR');
    await act(async () => { button('pick emulsion').click(); });
    await act(async () => { button('Add match').click(); });
    expect(addAlias).toHaveBeenCalledWith('sup1', 'EMULSION WHITE 4LTR', 'v1');
  });
});
