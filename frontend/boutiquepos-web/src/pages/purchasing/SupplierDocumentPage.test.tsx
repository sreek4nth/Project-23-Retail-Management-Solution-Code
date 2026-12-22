// W3 slice 5 (check W3-03): the document screen shows the processing log and the problems, approves
// the exact draft version shown, asks for a new approval after an edit, and posts only when approved.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import SupplierDocumentPage, { draftTotal } from './SupplierDocumentPage';
import type { SupplierDocument } from '../../types/supplierDocument';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const get = vi.fn(), saveDraft = vi.fn(), approve = vi.fn(), post = vi.fn(), reject = vi.fn(), review = vi.fn();
vi.mock('../../services/purchasing/supplierDocumentService', async (orig) => {
  const real = await orig<typeof import('../../services/purchasing/supplierDocumentService')>();
  return {
    ...real,
    supplierDocumentService: {
      get: (...a: unknown[]) => get(...a), saveDraft: (...a: unknown[]) => saveDraft(...a), approve: (...a: unknown[]) => approve(...a),
      post: (...a: unknown[]) => post(...a), reject: (...a: unknown[]) => reject(...a), file: () => Promise.reject(new Error('no file in test')),
      review: (...a: unknown[]) => review(...a),
    },
  };
});
const readDocument = vi.fn();
vi.mock('../../services/purchasing/supplierTemplateService', () => ({
  supplierTemplateService: { list: () => Promise.resolve([]), readDocument: (...a: unknown[]) => readDocument(...a) },
}));
vi.mock('../../services/supplier/supplierService', () => ({
  supplierService: { getAll: () => Promise.resolve([{ supplierId: 'sup1', supplierCode: 'SUP-1', name: 'Demo Paint Distributors', isActive: true }]) },
}));
vi.mock('../../services/stock/stockPlacesService', async (orig) => {
  const real = await orig<typeof import('../../services/stock/stockPlacesService')>();
  return { ...real, stockPlacesService: { places: () => Promise.resolve({ data: [] }) } };
});
vi.mock('../../components/catalog/VariantPicker', () => ({
  variantLabel: (v: { productName: string; sku: string }) => `${v.productName} — ${v.sku}`,
  default: ({ onSelect }: { onSelect: (i: unknown) => void }) => (
    <button type="button" onClick={() => onSelect({ productVariantId: 'v1', productName: 'Demo emulsion 4L', sku: 'EMU-4L' })}>pick emulsion</button>
  ),
}));

const doc = (over: Partial<SupplierDocument> = {}): SupplierDocument => ({
  documentId: 'd1', fileName: 'spd-501.pdf', contentType: 'application/pdf', sizeBytes: 2048, pageCount: 1, sha256: 'ab'.repeat(32),
  status: 'ReviewRequired', extractionMethod: 'Manual', draftVersion: 3, approvedVersion: null, isDuplicate: false, createdAt: '2026-12-22T04:00:00Z',
  draft: {
    supplierId: 'sup1', billNumber: 'SPD/501', billDate: '2026-12-21', billDiscountAmount: 0, freightAmount: 0, otherChargesAmount: 0, roundingAmount: 0,
    lines: [{ supplierItemText: 'EMULSION WHITE 4LTR', productVariantId: 'v1', productLabel: 'Demo emulsion 4L — EMU-4L', quantity: 10, freeQuantity: 0, unitCost: 100, lineDiscountAmount: 0, taxRate: 18, taxAmount: 180 }],
    uncertainFields: [],
  },
  problems: [], events: [{ occurredAt: '2026-12-22T04:00:00Z', event: 'Received', message: 'application/pdf, 2048 bytes, 1 page(s)', durationMs: 4, draftVersion: 1 }],
  ...over,
});

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { [get, saveDraft, approve, post, reject, review].forEach(f => f.mockReset()); review.mockRejectedValue(new Error('no review')); box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); });
afterEach(() => { act(() => root.unmount()); box.remove(); });

async function render() {
  await act(async () => {
    root.render(<MemoryRouter initialEntries={['/supplier-documents/d1']}><Routes><Route path="/supplier-documents/:documentId" element={<SupplierDocumentPage />} /></Routes></MemoryRouter>);
  });
}
const button = (text: string) => Array.from(box.querySelectorAll('button')).find(b => b.textContent?.includes(text)) as HTMLButtonElement | undefined;

describe('SupplierDocumentPage', () => {
  it('works out the bill total of a draft', () => {
    expect(draftTotal({ ...doc().draft, freightAmount: 20, roundingAmount: -0.4 })).toBe(1199.6);
  });

  it('approves the version shown and then offers posting', async () => {
    get.mockResolvedValue(doc());
    approve.mockResolvedValue(doc({ status: 'Approved', approvedVersion: 3 }));
    await render();
    expect(box.querySelector('[data-testid="sd-log"]')?.textContent).toContain('Received');
    expect(box.querySelector('[data-testid="sd-total"]')?.textContent).toContain('1,180.00');
    await act(async () => { button('Approve version 3')!.click(); });
    expect(approve).toHaveBeenCalledWith('d1', 3);
    expect(button('Post purchase')).toBeDefined();
    expect(post).not.toHaveBeenCalled();
  });

  it('shows the problems and does not allow approval', async () => {
    get.mockResolvedValue(doc({ problems: ['Line 1: choose our item (not matched yet).'] }));
    await render();
    expect(box.querySelector('[data-testid="sd-problems"]')?.textContent).toContain('choose our item');
    expect(button('Approve version 3')!.disabled).toBe(true);
  });

  it('an edit must be saved before posting, with the version it was loaded at', async () => {
    get.mockResolvedValue(doc({ status: 'Approved', approvedVersion: 3 }));
    saveDraft.mockResolvedValue(doc({ draftVersion: 4 }));
    await render();
    const bill = box.querySelector('#sd-bill') as HTMLInputElement;
    await act(async () => {
      const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
      setter.call(bill, 'SPD/502');
      bill.dispatchEvent(new Event('input', { bubbles: true }));
    });
    expect(button('Post purchase')!.disabled).toBe(true);
    await act(async () => { button('Save draft')!.click(); });
    expect(saveDraft).toHaveBeenCalledWith('d1', 3, expect.objectContaining({ billNumber: 'SPD/502' }));
    expect(button('Approve version 4')).toBeDefined();
  });

  it('reads the PDF into a new draft version with the matching template (W3 slice 6)', async () => {
    get.mockResolvedValue(doc({ extractedText: 'Invoice No: SPD/501' }));
    readDocument.mockResolvedValue(doc({ draftVersion: 4, extractionMethod: 'Template', templateName: 'Demo bill', templateVersion: 2 }));
    await render();
    expect(box.querySelector('[data-testid="sd-text"]')?.textContent).toContain('Invoice No: SPD/501');
    await act(async () => { button('Read into draft')!.click(); });
    expect(readDocument).toHaveBeenCalledWith('d1', undefined);
    expect(box.querySelector('[data-testid="sd-state"]')?.textContent).toContain('template "Demo bill" version 2');
  });

  it('a photo read by OCR shows the unsure words and can be read again (W3 slice 7)', async () => {
    get.mockResolvedValue(doc({ contentType: 'image/png', fileName: 'scan.png', textSource: 'Ocr', extractionMethod: 'OCR+Template', templateName: 'Demo bill', templateVersion: 1,
      unsureWords: ['1O0.00'], extractedText: 'EMULSION WHITE 4LTR 10 1O0.00 18 180.00' }));
    await render();
    expect(box.querySelector('[data-testid="sd-state"]')?.textContent).toContain('scan read by OCR');
    expect(box.querySelector('[data-testid="sd-unsure"]')?.textContent).toContain('1O0.00');
    expect(box.textContent).toContain('Text read from the scan (OCR)');
    expect(button('Read into draft')).toBeDefined();
  });

  it('shows the review workspace and lets the person pick a suggested item (W3 slice 8)', async () => {
    get.mockResolvedValue(doc({ draft: { ...doc().draft, printedTotal: 1500, uncertainFields: ['lines[0].unitCost'],
      lines: [{ ...doc().draft.lines[0], productVariantId: null, productLabel: null }] } }));
    review.mockResolvedValue({ documentId: 'd1', draftVersion: 3, status: 'ReviewRequired', matchedLines: 0, notMatchedLines: 1, valuesToCheck: 1,
      linesTotal: 1180, billDiscountAmount: 0, charges: 0, roundingAmount: 0, serverTotal: 1180, printedTotal: 1500, difference: 320,
      costingPolicy: 'charges_allocation=not_set', costingStatus: 'Preview (not saved): Not allocated: costing rule not set', costingIsPreview: true, problems: [],
      lines: [{ index: 0, supplierItemText: 'EMULSION WHITE 4LTR', match: 'NotMatched', paidQuantity: 10, freeQuantity: 0, unitCost: 100, lineDiscountAmount: 0,
        taxAmount: 180, lineTotal: 1180, suggestions: [{ productVariantId: 'v9', label: 'Demo emulsion 4L — EMU-4L' }] }] });
    await render();
    const ws = box.querySelector('[data-testid="review-workspace"]')!;
    expect(ws.querySelector('[data-testid="review-chips"]')?.textContent).toContain('1 not matched');
    expect(ws.querySelector('[data-testid="review-totals"]')?.textContent).toContain('320.00 – does not agree');
    expect(ws.querySelector('[data-testid="review-costing"]')?.textContent).toContain('Preview (not saved)');
    expect(ws.textContent).not.toMatch(/[−-]\s*₹?0\.00/);   // W3-10 manual check: no minus on a zero discount
    expect((box.querySelector('input[aria-label="Cost 1"]') as HTMLInputElement).getAttribute('aria-invalid')).toBe('true');
    expect(box.querySelector('[data-testid="sd-total"]')?.textContent).toContain('not the printed total');
    await act(async () => { button('Use Demo emulsion 4L')!.click(); });
    expect(box.textContent).toContain('Demo emulsion 4L — EMU-4L');
    expect(box.textContent).toContain('You have unsaved changes');
    expect(saveDraft).not.toHaveBeenCalled();   // picking only changes the draft on screen; the person saves it
  });

  it('a posted document is read-only and links to the bill', async () => {
    get.mockResolvedValue(doc({ status: 'Posted', approvedVersion: 3, postedSupplierBillId: 'b1', postedPurchaseOrderId: 'p1' }));
    await render();
    expect(button('Save draft')).toBeUndefined();
    expect(button('Reject')).toBeUndefined();
    expect(box.querySelector('a[href="/supplier-bills/b1/costing"]')).not.toBeNull();
  });
});
