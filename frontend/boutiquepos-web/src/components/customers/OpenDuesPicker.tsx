// W4 slice 2 (NR-16; UX-05): choose which open dues a receipt pays. "Oldest first" is the default (C4 rule,
// DEC-07c); "Choose dues" lets the operator tick dues and type the amount for each. Only dues in the books of
// the current shop's legal entity can be chosen; the server checks the same rules again.
// W4 slice 3: also used for the supplier bills a payment pays (rows are plain "open items").

/** One open item: a customer due or a supplier bill. */
export interface OpenItem {
  id: string;
  reference: string;
  postedAt: string;
  ageDays: number;
  open: number;
}

const fmt = (n: number) => '₹' + n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

export interface DuePick { [id: string]: string }

interface Props {
  dues: OpenItem[];
  /** Words for the screen: "due"/"dues" or "bill"/"bills". */
  noun?: { one: string; many: string };
  mode: 'oldest' | 'choose';
  picks: DuePick;
  onMode: (m: 'oldest' | 'choose') => void;
  onPicks: (p: DuePick) => void;
  /** Money received so far; a ticked item starts at what is still unallocated (W4 slice 9a, F-02). */
  received?: number;
}

export function picksTotal(picks: DuePick): number {
  return Object.values(picks).reduce((s, v) => s + (Number(v) || 0), 0);
}

/** A problem with the picks, or null. */
export function picksProblem(dues: OpenItem[], picks: DuePick, received: number): string | null {
  for (const [id, text] of Object.entries(picks)) {
    const due = dues.find(d => d.id === id);
    const v = Number(text);
    if (!due) return 'A chosen item is no longer open.';
    if (!Number.isFinite(v) || v <= 0) return 'Each amount chosen must be more than zero.';
    if (v > due.open) return `${fmt(v)} is more than the ${fmt(due.open)} still open on ${due.reference}.`;
  }
  if (Object.keys(picks).length === 0) return 'Tick at least one, or use "Oldest first".';
  if (picksTotal(picks) > received) return `The amounts chosen (${fmt(picksTotal(picks))}) are more than the money received (${fmt(received)}).`;
  return null;
}

/** What a newly ticked item starts at: what is open, but not more than the money not yet given to other items. */
export function startAmount(open: number, received: number | undefined, picks: DuePick): number {
  if (received === undefined || !Number.isFinite(received) || received <= 0) return open;
  const left = Math.round((received - picksTotal(picks)) * 100) / 100;
  return left > 0 ? Math.min(open, left) : open;
}

export default function OpenDuesPicker({ dues, noun = { one: 'due', many: 'dues' }, mode, picks, onMode, onPicks, received }: Props) {
  const toggle = (d: OpenItem) => {
    const next = { ...picks };
    if (next[d.id] !== undefined) delete next[d.id];
    else next[d.id] = startAmount(d.open, received, picks).toFixed(2);
    onPicks(next);
  };
  return (
    <div data-testid="open-dues">
      <div style={{ display: 'flex', gap: '16px', fontSize: '13px', marginBottom: '6px' }}>
        <label><input type="radio" name="due-mode" checked={mode === 'oldest'} onChange={() => onMode('oldest')} /> Oldest first</label>
        <label><input type="radio" name="due-mode" checked={mode === 'choose'} onChange={() => onMode('choose')} disabled={dues.length === 0} /> Choose {noun.many}</label>
      </div>
      {dues.length === 0 ? (
        <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: 0 }}>No open {noun.many} in these books.</p>
      ) : (
        <table style={{ width: '100%', fontSize: '12px', borderCollapse: 'collapse' }}>
          <thead>
            <tr style={{ textAlign: 'left', color: 'var(--rs-neutral-600)' }}>
              {mode === 'choose' && <th />}
              <th style={{ textTransform: 'capitalize' }}>{noun.one}</th><th>Date</th><th style={{ textAlign: 'right' }}>Age</th><th style={{ textAlign: 'right' }}>Open</th>
              {mode === 'choose' && <th style={{ textAlign: 'right' }}>Pay now</th>}
            </tr>
          </thead>
          <tbody>
            {dues.map(d => {
              const on = picks[d.id] !== undefined;
              return (
                <tr key={d.id} data-testid={`due-${d.reference}`}>
                  {mode === 'choose' && (
                    <td><input type="checkbox" aria-label={`Pay ${d.reference}`} checked={on} onChange={() => toggle(d)} /></td>
                  )}
                  <td>{d.reference}</td>
                  <td>{new Date(d.postedAt).toLocaleDateString('en-IN')}</td>
                  <td style={{ textAlign: 'right' }}>{d.ageDays} d</td>
                  <td style={{ textAlign: 'right' }}>{fmt(d.open)}</td>
                  {mode === 'choose' && (
                    <td style={{ textAlign: 'right' }}>
                      {on && (
                        <input type="number" min="0.01" step="0.01" aria-label={`Amount for ${d.reference}`} value={picks[d.id]}
                          onChange={e => onPicks({ ...picks, [d.id]: e.target.value })}
                          style={{ width: '90px', textAlign: 'right' }} />
                      )}
                    </td>
                  )}
                </tr>
              );
            })}
          </tbody>
        </table>
      )}
    </div>
  );
}
