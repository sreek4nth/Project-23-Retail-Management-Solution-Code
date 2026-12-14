// C4 P0-5 (DEC-06 #7): void a whole sale with a reason and a manager's PIN.
// The server decides eligibility (shift still open, nothing returned yet) and
// shows what must be handed back; this dialog only collects the inputs.
import { useState } from 'react';
import { saleVoidService, type SaleVoidResponse } from '../../services/billing/saleVoidService';
import { getApiError } from '../../api/apiError';

interface Props {
  saleId: string;
  invoiceNumber?: string;
  grandTotal?: number;
  onVoided: (result: SaleVoidResponse) => void;
  onCancel: () => void;
}

const input: React.CSSProperties = { width: '100%', padding: '8px 10px', border: '1px solid #d1d5db', borderRadius: '8px', fontSize: '14px', boxSizing: 'border-box' };
const label: React.CSSProperties = { display: 'block', fontSize: '13px', fontWeight: 500, color: '#111827', margin: '10px 0 4px' };

export default function VoidSaleDialog({ saleId, invoiceNumber, grandTotal, onVoided, onCancel }: Props) {
  const [reason, setReason] = useState('');
  const [managerEmail, setManagerEmail] = useState('');
  const [pin, setPin] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const submit = async () => {
    const r = reason.trim();
    if (!r) { setError('Enter the reason for voiding this sale.'); return; }
    if (!managerEmail.trim() || !pin.trim()) { setError('A manager must enter their email and PIN.'); return; }
    setBusy(true);
    setError(null);
    try {
      const token = await saleVoidService.requestToken(saleId, r, managerEmail.trim(), pin.trim());
      const result = await saleVoidService.voidSale(saleId, r, token.approvalTokenId);
      onVoided(result);
    } catch (err) {
      setError(getApiError(err, 'Could not void the sale.').message);
    } finally {
      setPin('');
      setBusy(false);
    }
  };

  return (
    <div role="dialog" aria-modal="true" aria-labelledby="void-title"
      style={{ position: 'fixed', inset: 0, background: 'rgba(17,24,39,0.45)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 50 }}>
      <div style={{ background: 'white', borderRadius: '12px', padding: '24px', width: '420px', maxWidth: '92vw' }}>
        <h3 id="void-title" style={{ margin: 0, fontSize: '17px' }}>Void sale {invoiceNumber || '(invoice details unavailable)'}</h3>
        <p style={{ fontSize: '13px', color: '#4b5563' }}>
          This reverses the whole sale{grandTotal !== undefined && <> of INR {grandTotal.toFixed(2)}</>}: stock goes back on the shelf and the payment is handed back.
          It can only be done while the shift that took the sale is still open. A manager must approve.
        </p>
        <label style={label} htmlFor="void-reason">Reason</label>
        <input id="void-reason" style={input} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
        <label style={label} htmlFor="void-mgr-email">Manager email</label>
        <input id="void-mgr-email" style={input} autoComplete="off" value={managerEmail} onChange={(e) => setManagerEmail(e.target.value)} />
        <label style={label} htmlFor="void-mgr-pin">Manager PIN</label>
        <input id="void-mgr-pin" style={input} type="password" inputMode="numeric" autoComplete="off" value={pin} onChange={(e) => setPin(e.target.value)} />
        {error && (
          <div role="alert" style={{ marginTop: '12px', padding: '10px 12px', border: '1px solid #fecaca', background: '#fef2f2', color: '#dc2626', borderRadius: '8px', fontSize: '13px' }}>
            {error}
          </div>
        )}
        <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '8px', marginTop: '16px' }}>
          <button onClick={onCancel} disabled={busy} style={{ padding: '8px 14px', background: 'white', border: '1px solid #d1d5db', borderRadius: '8px', cursor: 'pointer' }}>
            Cancel
          </button>
          <button onClick={submit} disabled={busy} style={{ padding: '8px 14px', background: '#dc2626', color: 'white', border: 'none', borderRadius: '8px', fontWeight: 600, cursor: 'pointer' }}>
            {busy ? 'Voiding…' : 'Void sale'}
          </button>
        </div>
      </div>
    </div>
  );
}
