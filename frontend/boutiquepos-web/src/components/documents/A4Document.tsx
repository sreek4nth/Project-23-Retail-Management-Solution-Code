// W2 slice 9 (NR-21; check W2-04): A4 page frame for printed / PDF documents. "Print / Save as PDF"
// opens the browser's print dialog, where "Save as PDF" makes the PDF. The buttons are not printed.
// Printing reads saved data only: it never changes a bill, an estimate or stock.
import type { ReactNode } from 'react';

export const inr = (n: number) => `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;

export const cell = { padding: '4px 6px', borderBottom: '1px solid #ddd', verticalAlign: 'top' as const };
export const num = { ...cell, textAlign: 'right' as const, whiteSpace: 'nowrap' as const };

// W5 slice 3: an invoice page may record the copy first (onPrint) and add its own controls (actions).
export default function A4Document({ title, children, onPrint, actions, printDisabled = false }: {
  title: string; children: ReactNode; onPrint?: () => void; actions?: ReactNode; printDisabled?: boolean;
}) {
  return (
    <div className="a4-shell">
      <style>{`
        .a4-shell { background: #e5e7eb; min-height: 100vh; padding: 16px 0; }
        .a4-page { background: #fff; color: #111; width: 210mm; min-height: 297mm; margin: 0 auto; padding: 14mm;
                   box-sizing: border-box; font: 11pt/1.4 Arial, Helvetica, sans-serif; }
        .a4-page table { width: 100%; border-collapse: collapse; font-size: 10pt; }
        .a4-page th { text-align: left; border-bottom: 2px solid #333; padding: 4px 6px; }
        .a4-actions { width: 210mm; margin: 0 auto 12px; display: flex; gap: 8px; }
        @page { size: A4; margin: 0; }
        @media print {
          .a4-shell { background: none; padding: 0; }
          .a4-actions { display: none; }
          .a4-page { margin: 0; width: auto; min-height: auto; }
        }
      `}</style>
      <div className="a4-actions">
        {actions}
        <button type="button" className="rms-button" disabled={printDisabled} onClick={() => (onPrint ? onPrint() : window.print())}>Print / Save as PDF</button>
        <button type="button" className="rms-button" onClick={() => window.close()}>Close</button>
      </div>
      <div className="a4-page" aria-label={title}>{children}</div>
    </div>
  );
}
