// W5 slice 3 (W5-03): print, reprint, test print and manual share.
//   - opening the print page records nothing; "Print" records one numbered copy and then opens the print dialog;
//   - a reprint shows its copy number, and needs a reason when the owner's setting says so; 58 mm paper is used;
//   - a lost answer is "not confirmed", never a success;
//   - share opens WhatsApp with the text (the user sends it) or copies it; nothing is "delivered";
//   - the receipt marks a void invoice, the footer from the profile, and a test print as "not a bill".
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { renderToStaticMarkup } from 'react-dom/server';
import ReceiptPrintPage from './ReceiptPrintPage';
import TestPrintPage from './TestPrintPage';
import ShareInvoiceButtons, { whatsappLink } from '../../components/printing/ShareInvoiceButtons';
import ThermalReceipt from '../../components/printing/ThermalReceipt';
import { UncertainResult } from '../../services/operations/operationKey';
import type { GstInvoiceSummary } from '../../types/gst';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const svc = { getGstInvoice: vi.fn(), printInvoice: vi.fn(), getHistory: vi.fn(), profile: vi.fn(), testPrint: vi.fn(), share: vi.fn() };
vi.mock('../../services/gst/gstService', () => ({
  gstInvoiceService: { getGstInvoice: (...a: unknown[]) => svc.getGstInvoice(...a) },
  printService: {
    printInvoice: (...a: unknown[]) => svc.printInvoice(...a),
    getHistory: (...a: unknown[]) => svc.getHistory(...a),
    profile: (...a: unknown[]) => svc.profile(...a),
    testPrint: (...a: unknown[]) => svc.testPrint(...a),
    share: (...a: unknown[]) => svc.share(...a),
  },
}));

const invoice: GstInvoiceSummary = {
  saleId: 'sale-1', invoiceNumber: 'INV/26-27/0031', invoiceDate: '2026-12-23', postedAt: '2026-12-23T06:00:00Z',
  gstType: 'Intrastate', supplierGstin: '32ABCDE1234F1Z5', legalBusinessName: 'Synthetic Paints',
  items: [], subTotal: 1180, itemDiscountTotal: 0, invoiceDiscountAmount: 0, taxableTotal: 1000, totalCgst: 90, totalSgst: 90,
  totalIgst: 0, totalGst: 180, grandTotal: 1180, payments: [],
};
const profile = (over: Record<string, unknown> = {}) => ({ defaultFormat: 'thermal', receiptWidth: '80mm', footerText: '', reprintReasonRequired: false, shopId: null, counterId: null, ...over });

let box: HTMLDivElement; let root: Root;
const printSpy = vi.fn();
beforeEach(() => {
  box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box);
  Object.values(svc).forEach((f) => f.mockReset());
  printSpy.mockReset();
  window.print = printSpy;
  vi.useFakeTimers({ shouldAdvanceTime: true });
});
afterEach(() => { act(() => root.unmount()); box.remove(); vi.useRealTimers(); });
const flush = async () => { await act(async () => { await new Promise((r) => setTimeout(r, 0)); }); };
const button = (text: string) => Array.from(box.querySelectorAll('button')).find((b) => b.textContent === text) as HTMLButtonElement;
const setValue = (el: HTMLInputElement, v: string) => {
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, v);
  el.dispatchEvent(new Event('input', { bubbles: true }));
};
const renderPrint = async () => {
  await act(async () => {
    root.render(<MemoryRouter initialEntries={['/receipts/sale-1/print']}><Routes><Route path="/receipts/:saleId/print" element={<ReceiptPrintPage />} /></Routes></MemoryRouter>);
  });
  await flush();
};

describe('Print and share (W5 slice 3)', () => {
  it('records nothing on opening; Print records the original and then opens the print dialog', async () => {
    svc.getGstInvoice.mockResolvedValue(invoice);
    svc.getHistory.mockResolvedValue([]);
    svc.profile.mockResolvedValue(profile());
    svc.printInvoice.mockResolvedValue({ printLogId: 'l1', printType: 'Original', copyNumber: 1, receiptFormat: 'Thermal', profile: profile(), invoice });
    await renderPrint();
    expect(svc.printInvoice).not.toHaveBeenCalled();
    expect(box.querySelector('[data-testid="print-status"]')?.textContent).toContain('this will be the original');
    expect(box.querySelector('input[aria-label="Reason for reprint"]')).toBeNull();
    await act(async () => { button('Print').click(); });
    await flush();
    expect(svc.printInvoice).toHaveBeenCalledWith('sale-1', 'Thermal', undefined);
    expect(box.querySelector('[data-testid="print-status"]')?.textContent).toContain('copy 1 recorded (Original)');
    await act(async () => { vi.advanceTimersByTime(400); });
    expect(printSpy).toHaveBeenCalledTimes(1);
  });

  it('a reprint needs the reason when the setting says so, shows its copy number and uses 58 mm paper', async () => {
    svc.getGstInvoice.mockResolvedValue(invoice);
    svc.getHistory.mockResolvedValue([{ id: 'h1' }]);
    svc.profile.mockResolvedValue(profile({ reprintReasonRequired: true, receiptWidth: '58mm', footerText: 'Synthetic footer' }));
    svc.printInvoice.mockResolvedValue({ printLogId: 'l2', printType: 'Reprint', copyNumber: 2, receiptFormat: 'Thermal', profile: profile({ reprintReasonRequired: true, receiptWidth: '58mm', footerText: 'Synthetic footer' }), invoice });
    await renderPrint();
    expect(box.querySelector('[data-testid="print-status"]')?.textContent).toContain('reprint copy 2');
    expect(button('Print').disabled).toBe(true);
    await act(async () => { setValue(box.querySelector('input[aria-label="Reason for reprint"]') as HTMLInputElement, 'Customer lost the bill'); });
    await act(async () => { button('Print').click(); });
    await flush();
    expect(svc.printInvoice).toHaveBeenCalledWith('sale-1', 'Thermal', 'Customer lost the bill');
    expect(box.textContent).toContain('REPRINT · COPY 2');
    expect(box.textContent).toContain('Synthetic footer');
    expect(box.textContent).toContain('Paper: 58mm');
    expect(box.innerHTML).toContain('size: 58mm auto');
  });

  it('a lost answer is "not confirmed" and opens no print dialog', async () => {
    svc.getGstInvoice.mockResolvedValue(invoice);
    svc.getHistory.mockResolvedValue([]);
    svc.profile.mockResolvedValue(profile());
    svc.printInvoice.mockRejectedValue(new UncertainResult('key-123'));
    await renderPrint();
    await act(async () => { button('Print').click(); });
    await flush();
    await act(async () => { vi.advanceTimersByTime(400); });
    expect(box.textContent).toContain('key-123');
    expect(box.textContent).not.toContain('recorded (');
    expect(printSpy).not.toHaveBeenCalled();
  });

  it('share opens WhatsApp with the text for the user to send, or copies it', async () => {
    const open = vi.spyOn(window, 'open').mockReturnValue(null);
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true });
    svc.share.mockResolvedValue({ text: 'Invoice INV/26-27/0031 dated 23-12-2026 from Synthetic Paints. Total: Rs 1180.00. Thank you.', phone: '919000000001', invoiceNumber: 'INV/26-27/0031' });
    await act(async () => { root.render(<ShareInvoiceButtons saleId="sale-1" />); });
    await act(async () => { button('Share on WhatsApp').click(); });
    await flush();
    expect(svc.share).toHaveBeenCalledWith('sale-1', 'whatsapp');
    expect(open.mock.calls[0][0]).toBe(whatsappLink('919000000001', 'Invoice INV/26-27/0031 dated 23-12-2026 from Synthetic Paints. Total: Rs 1180.00. Thank you.'));
    expect(String(open.mock.calls[0][0])).toContain('https://wa.me/919000000001?text=Invoice%20INV%2F26-27%2F0031');
    expect(box.textContent).toContain('press send yourself');
    expect(box.textContent).not.toMatch(/delivered|sent successfully/i);
    await act(async () => { button('Copy text').click(); });
    await flush();
    expect(writeText).toHaveBeenCalledWith(expect.stringContaining('INV/26-27/0031'));
    open.mockRestore();
  });

  it('the receipt marks a void invoice, a test print and the profile footer', () => {
    const voided = renderToStaticMarkup(<ThermalReceipt invoice={{ ...invoice, cancelledAt: '2026-12-23T08:00:00Z' }} printType="Reprint" copyNumber={3} />);
    expect(voided).toContain('VOID - CANCELLED');
    expect(voided).toContain('REPRINT · COPY 3');
    expect(voided).toContain('DUPLICATE COPY 3');
    const test = renderToStaticMarkup(<ThermalReceipt invoice={invoice} printType="Original" testPrint footerText="Synthetic footer" />);
    expect(test).toContain('TEST PRINT - NOT A BILL');
    expect(test).toContain('Synthetic footer');
    expect(test).not.toContain('Goods once sold');
    const plain = renderToStaticMarkup(<ThermalReceipt invoice={invoice} printType="Original" />);
    expect(plain).toContain('Goods once sold will not be returned');   // no footer set: today's receipt
    expect(plain).toContain('size: 80mm auto');
  });

  it('test print shows a sample marked "not a bill" and prints after it is recorded', async () => {
    svc.profile.mockResolvedValue(profile({ receiptWidth: '58mm' }));
    svc.testPrint.mockResolvedValue({ profile: profile({ receiptWidth: '58mm' }), format: 'Thermal', printedAt: '2026-12-23T07:00:00Z', shopLabel: 'A1 · Shop A', printedBy: 'Demo Cashier' });
    await act(async () => { root.render(<MemoryRouter><TestPrintPage /></MemoryRouter>); });
    await flush();
    expect(box.querySelector('[data-testid="test-thermal"]')?.textContent).toContain('TEST PRINT - NOT A BILL');
    expect(box.textContent).toContain('nothing is recorded until you print');
    await act(async () => { button('Print test page').click(); });
    await flush();
    expect(svc.testPrint).toHaveBeenCalledWith('Thermal');
    await act(async () => { vi.advanceTimersByTime(400); });
    expect(printSpy).toHaveBeenCalledTimes(1);
    expect(box.textContent).toContain('A1 · Shop A');
  });
});
