// W6-5: a bill the server says is "Sale not found." (it does not exist, or it belongs to a shop this user cannot see)
// shows a clear message and offers no Void button. Other load failures keep the Void button (C4 P0-B: voiding stays
// independent of the invoice view). The server still decides every void; this only stops offering a dead action.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import GstInvoicePage from './GstInvoicePage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const getGstInvoice = vi.fn();
vi.mock('../../services/gst/gstService', () => ({
  gstInvoiceService: { getGstInvoice: (...a: unknown[]) => getGstInvoice(...a) },
  printService: { getHistory: vi.fn().mockResolvedValue([]), profile: vi.fn().mockResolvedValue({}), share: vi.fn() },
}));

let box: HTMLDivElement; let root: Root;
beforeEach(() => { box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); getGstInvoice.mockReset(); });
afterEach(() => { act(() => root.unmount()); box.remove(); });
const flush = async () => { await act(async () => { await new Promise((r) => setTimeout(r, 0)); }); };
const render = async () => {
  await act(async () => {
    root.render(<MemoryRouter initialEntries={['/invoices/sale-b']}><Routes><Route path="/invoices/:saleId" element={<GstInvoicePage />} /></Routes></MemoryRouter>);
  });
  await flush();
};
const voidButton = () => Array.from(box.querySelectorAll('button')).find((b) => b.textContent?.startsWith('Void sale'));

describe('W6-5 GST invoice page and the Void button', () => {
  it('a bill of another shop (server: Sale not found.) shows a clear message and no Void button', async () => {
    getGstInvoice.mockRejectedValue({ response: { status: 404, data: { error: 'Sale not found.' } } });
    await render();
    expect(box.textContent).toContain('This bill was not found, or it belongs to a shop you cannot see.');
    expect(voidButton()).toBeUndefined();
  });

  it('a bill whose invoice cannot be shown for another reason still offers Void (C4 P0-B)', async () => {
    getGstInvoice.mockRejectedValue({ response: { status: 404, data: { error: 'Invoice not generated for this sale.' } } });
    await render();
    expect(box.textContent).toContain('Failed to load GST invoice');
    expect(voidButton()).toBeDefined();
  });
});
