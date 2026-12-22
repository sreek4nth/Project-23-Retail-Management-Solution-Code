// W4 slice 5 (CTL-04; W4-05): counting the drawer note by note. The total is the counted cash that is sent;
// the server checks again that the notes add up to it. The count does not reveal the expected cash.
export const DENOMINATIONS = [2000, 500, 200, 100, 50, 20, 10, 5, 2, 1] as const;

export interface DenominationLine { value: number; count: number }

export function countLines(counts: Record<number, string>): DenominationLine[] {
  return DENOMINATIONS.map(value => ({ value, count: Math.max(0, Math.floor(Number(counts[value] || 0)) || 0) }))
    .filter(l => l.count > 0);
}

export function countTotal(counts: Record<number, string>): number {
  return countLines(counts).reduce((sum, l) => sum + l.value * l.count, 0);
}

export default function DenominationCount({ counts, onChange }: { counts: Record<number, string>; onChange: (c: Record<number, string>) => void }) {
  const total = countTotal(counts);
  return (
    <div data-testid="denomination-count" style={{ border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '10px', marginTop: '8px' }}>
      <table style={{ width: '100%', fontSize: '13px', borderCollapse: 'collapse' }}>
        <thead><tr style={{ textAlign: 'left' }}><th>Note / coin</th><th>How many</th><th style={{ textAlign: 'right' }}>Amount</th></tr></thead>
        <tbody>
          {DENOMINATIONS.map(value => {
            const n = Math.max(0, Math.floor(Number(counts[value] || 0)) || 0);
            return (
              <tr key={value}>
                <td>₹{value}</td>
                <td>
                  <input aria-label={`Number of ₹${value}`} inputMode="numeric" value={counts[value] ?? ''} style={{ width: '80px' }}
                    onChange={e => onChange({ ...counts, [value]: e.target.value.replace(/[^0-9]/g, '') })} />
                </td>
                <td style={{ textAlign: 'right' }}>₹{(value * n).toFixed(2)}</td>
              </tr>
            );
          })}
        </tbody>
      </table>
      <p style={{ fontSize: '13px', fontWeight: 600, margin: '8px 0 0 0' }} data-testid="denomination-total">Total counted: ₹{total.toFixed(2)}</p>
    </div>
  );
}
