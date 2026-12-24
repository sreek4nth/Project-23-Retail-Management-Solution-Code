// W5.1-2a (W5.1-02; HW-07, HW-08; Set 02 09 "approved driver mode"): the receipt as plain text lines of a fixed width,
// for a dot-matrix printer printing text (40 or 80 characters a line). The same content as the thermal receipt:
// business name, GSTIN, copy mark, invoice number, date and time, lines, totals, GST, payments, footer.
// "Rs." is used instead of the rupee sign, which many dot-matrix character sets do not have.
// Physical paper alignment is not proven by this: it needs the actual printer and paper (W5.1-02, DEC-09).
import type { GstInvoiceSummary } from '../../types/gst';
import { quantityLabel } from '../billing/quantityLabel';
import { receiptTime } from '../../components/printing/ThermalReceipt';

export type TextColumns = 40 | 80;

export function textColumns(receiptWidth: string | undefined | null): TextColumns | null {
  if (receiptWidth === 'text-40') return 40;
  if (receiptWidth === 'text-80') return 80;
  return null;
}

const money = (n: number) => `Rs.${n.toFixed(2)}`;

function wrap(text: string, width: number): string[] {
  const words = text.replace(/\s+/g, ' ').trim().split(' ');
  const lines: string[] = [];
  let line = '';
  for (const w of words) {
    if (w.length > width) {
      if (line) { lines.push(line); line = ''; }
      for (let i = 0; i < w.length; i += width) lines.push(w.slice(i, i + width));
      continue;
    }
    if (!line) line = w;
    else if (line.length + 1 + w.length <= width) line += ' ' + w;
    else { lines.push(line); line = w; }
  }
  if (line) lines.push(line);
  return lines.length ? lines : [''];
}

const center = (text: string, width: number) => wrap(text, width).map((l) => {
  const pad = Math.max(0, Math.floor((width - l.length) / 2));
  return (' '.repeat(pad) + l).padEnd(width);
});

/** Left text and right text on one line; the left text is cut when both do not fit. */
export function leftRight(left: string, right: string, width: number): string {
  const room = width - right.length - 1;
  const l = left.length > room ? left.slice(0, Math.max(0, room)) : left;
  return l + ' '.repeat(Math.max(1, width - l.length - right.length)) + right;
}

export interface TextReceiptOptions {
  printType: 'Original' | 'Reprint';
  copyNumber?: number;
  footerText?: string;
  testPrint?: boolean;
}

export function textReceiptLines(invoice: GstInvoiceSummary, width: TextColumns, o: TextReceiptOptions): string[] {
  const rule = '-'.repeat(width);
  const intra = invoice.gstType === 'Intrastate';
  const inter = invoice.gstType === 'Interstate';
  const out: string[] = [];
  out.push(...center(invoice.legalBusinessName, width));
  out.push(...center(`GSTIN: ${invoice.supplierGstin}`, width));
  out.push(...center(o.testPrint ? 'TEST PRINT - NOT A BILL'
    : o.printType === 'Reprint' ? (o.copyNumber ? `*** REPRINT - COPY ${o.copyNumber} ***` : '*** REPRINT ***') : 'RECEIPT', width));
  if (invoice.cancelledAt) out.push(...center(`VOID - CANCELLED ${new Date(invoice.cancelledAt).toLocaleDateString('en-IN')}`, width));
  out.push(rule);
  out.push(leftRight(`Invoice: ${invoice.invoiceNumber}`, new Date(invoice.invoiceDate).toLocaleDateString('en-IN'), width));
  out.push(leftRight(invoice.postedAt ? `Time: ${receiptTime(invoice.postedAt)}` : '', `Tax: ${intra ? 'CGST+SGST' : inter ? 'IGST' : 'Jurisdiction unavailable'}`, width));
  if (invoice.customerName) out.push(...wrap(`Customer: ${invoice.customerName}`, width));
  out.push(rule);
  for (const item of invoice.items) {
    out.push(...wrap(`${item.productName}${item.hsnCode ? ` [${item.hsnCode}]` : ''} ${item.sku}`, width));
    out.push(leftRight(`  ${quantityLabel(item)} x ${money(item.unitPrice)}`, money(item.lineTotal), width));
    if (item.lineDiscountAmount > 0) out.push(leftRight('  Discount', `-${money(item.lineDiscountAmount)}`, width));
    out.push(leftRight(`  Taxable ${money(item.taxableAmount)}`,
      intra ? `CGST ${item.cgstRate}% + SGST ${item.sgstRate}%` : inter ? `IGST ${item.igstRate}%` : `GST ${money(item.totalGstAmount)}`, width));
  }
  out.push(rule);
  out.push(leftRight('Sub Total', money(invoice.subTotal), width));
  if (invoice.itemDiscountTotal > 0) out.push(leftRight('Item Discount', `-${money(invoice.itemDiscountTotal)}`, width));
  if (invoice.invoiceDiscountAmount > 0) out.push(leftRight('Invoice Discount', `-${money(invoice.invoiceDiscountAmount)}`, width));
  out.push(leftRight('Taxable Value', money(invoice.taxableTotal), width));
  if (intra) { out.push(leftRight('CGST', money(invoice.totalCgst), width)); out.push(leftRight('SGST', money(invoice.totalSgst), width)); }
  else if (inter) out.push(leftRight('IGST', money(invoice.totalIgst), width));
  out.push(leftRight('Total GST', money(invoice.totalGst), width));
  out.push(rule);
  out.push(leftRight('GRAND TOTAL', money(invoice.grandTotal), width));
  out.push(rule);
  for (const p of invoice.payments) out.push(leftRight(p.paymentMode, money(p.amount), width));
  out.push(rule);
  const footer = (o.footerText ?? '').trim();
  if (footer) for (const part of footer.split(/\r?\n/)) out.push(...center(part, width));
  else { out.push(...center('Thank you for shopping!', width)); out.push(...center('Goods once sold will not be returned', width)); }
  if (o.printType === 'Reprint') out.push(...center(`*** DUPLICATE COPY${o.copyNumber ? ` ${o.copyNumber}` : ''} ***`, width));
  return out.map((l) => l.replace(/\s+$/, ''));
}
