// W5.1-2a (HW-07, HW-08): the receipt as plain text for a dot-matrix printer (40 or 80 characters a line).
// Printed through the browser like the other receipts; the browser's hand-off to the printer is not proof that
// paper came out, and the paper alignment needs the actual printer (W5.1-02).
import type { GstInvoiceSummary } from '../../types/gst';
import { textReceiptLines, type TextColumns, type TextReceiptOptions } from '../../services/printing/textReceipt';

export default function TextReceipt({ invoice, columns, ...o }: { invoice: GstInvoiceSummary; columns: TextColumns } & TextReceiptOptions) {
  return (
    <>
      <style>{`
        @media print {
          @page { size: auto; margin: 0; }
          body { margin: 0; }
          .no-print { display: none !important; }
        }
        .text-receipt { font-family: 'Courier New', Courier, monospace; font-size: 10pt; line-height: 1.25; margin: 0 auto; white-space: pre; width: ${columns}ch; color: #000; background: #fff; }
      `}</style>
      <pre className="text-receipt" data-testid="text-receipt" data-columns={columns}>{textReceiptLines(invoice, columns, o).join('\n')}</pre>
    </>
  );
}
