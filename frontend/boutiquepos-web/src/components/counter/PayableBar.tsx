// W5.1-1 (POS-14, POS-16): the net payable, always in view and large, with what was received, the change for
// cash and what is still due (or left on credit).
import type { TenderSummary } from '../../services/billing/tenderSummary';

const money = (n: number) => `₹${n.toFixed(2)}`;

export default function PayableBar({ summary, lines, quantity, creditMode }: { summary: TenderSummary; lines: number; quantity: number; creditMode: boolean }) {
  const cell = (label: string, value: string, testId: string, strong = false) => (
    <div style={{ display: 'flex', flexDirection: 'column', alignItems: 'flex-end', minWidth: '110px' }}>
      <span style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', textTransform: 'uppercase', letterSpacing: '0.04em' }}>{label}</span>
      <span data-testid={testId} style={{ fontSize: strong ? '18px' : '15px', fontWeight: 700, color: 'var(--rs-neutral-900)', fontVariantNumeric: 'tabular-nums' }}>{value}</span>
    </div>
  );
  return (
    <div data-testid="counter-payable-bar" style={{ display: 'flex', alignItems: 'center', gap: '18px', padding: '10px 16px', borderRadius: 'var(--rs-radius)', background: 'var(--rs-neutral-900, #111827)', color: 'var(--rs-white)' }}>
      <div style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
        <span style={{ fontSize: '12px', opacity: 0.8 }}>NET PAYABLE · {lines} line{lines === 1 ? '' : 's'} · qty {quantity}</span>
        <span data-testid="counter-net-payable" style={{ fontSize: '40px', fontWeight: 800, lineHeight: 1.1, fontVariantNumeric: 'tabular-nums' }}>{money(summary.payable)}</span>
      </div>
      <div style={{ display: 'flex', gap: '14px', background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', padding: '8px 12px' }}>
        {cell('Received', money(summary.received), 'counter-received')}
        {cell('Change', money(summary.change), 'counter-change', summary.change > 0)}
        {creditMode
          ? cell('On credit', money(summary.onCredit), 'counter-on-credit', summary.onCredit > 0)
          : cell('Still due', money(summary.due), 'counter-due', summary.due > 0)}
      </div>
    </div>
  );
}
