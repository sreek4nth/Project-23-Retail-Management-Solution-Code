// W5.1-0d (F-73): the bill whose answer was lost. Shows what is known, the operation ID, and only the actions
// that are safe in that state: "Check status" (asks the server by the same ID); "Start next bill" once the bill
// is known to be saved; the manual clear only while the result is still not known.
export type PendingSaleKind = 'uncertain' | 'saved' | 'processing' | 'not_saved' | 'unknown';

interface Props {
  message: string;
  operationKey: string | null;
  kind: PendingSaleKind;
  checking: boolean;
  onCheck: () => void;
  onStartNext: () => void;
  onDismiss: () => void;
}

const btn = { padding: '6px 14px', borderRadius: 'var(--rs-radius)', border: 'none', fontSize: '12px', fontWeight: 600, cursor: 'pointer' } as const;

export default function PendingSaleNotice({ message, operationKey, kind, checking, onCheck, onStartNext, onDismiss }: Props) {
  const tone = kind === 'saved' || kind === 'not_saved' ? 'var(--rs-warning, #b7791f)' : 'var(--rs-danger)';
  return (
    <div role="alert" data-testid="pending-sale-notice"
      style={{ marginBottom: '16px', padding: '12px 16px', borderRadius: 'var(--rs-radius)', border: `1px solid ${tone}`, background: '#fff5f5', display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '12px' }}>
      <div style={{ fontSize: '13px', color: tone, fontWeight: 600 }}>
        <span data-testid="pending-sale-message">{message}</span>
        {operationKey && <div style={{ fontWeight: 400, marginTop: '4px' }}>Operation ID: <code>{operationKey}</code></div>}
      </div>
      <div style={{ display: 'flex', gap: '8px', flexShrink: 0 }}>
        {kind !== 'saved' && (
          <button type="button" onClick={onCheck} disabled={checking} style={{ ...btn, background: 'var(--rs-primary)', color: 'var(--rs-white)' }}>
            {checking ? 'Checking…' : 'Check status'}
          </button>
        )}
        {kind === 'saved' && (
          <button type="button" onClick={onStartNext} style={{ ...btn, background: 'var(--rs-primary)', color: 'var(--rs-white)' }}>Start next bill</button>
        )}
        {(kind === 'uncertain' || kind === 'processing' || kind === 'unknown') && (
          <button type="button" onClick={onDismiss} style={{ ...btn, background: 'var(--rs-danger)', color: 'var(--rs-white)' }}>Dismiss</button>
        )}
      </div>
    </div>
  );
}
