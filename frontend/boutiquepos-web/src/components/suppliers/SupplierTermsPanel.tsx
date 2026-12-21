// W3 slice 4 (NR-17): purchase terms of a supplier. They are copied onto each bill when it posts,
// so a change here does not alter bills already posted.
import { useEffect, useState } from 'react';
import { supplierBillService } from '../../services/supplierBills/supplierBillService';

const box: React.CSSProperties = { background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '16px 20px', marginBottom: '20px' };
const input: React.CSSProperties = { width: '100%', padding: '6px 8px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', fontSize: '13px', boxSizing: 'border-box' };
const text = (v?: number | null) => (v == null ? '' : String(v));

export default function SupplierTermsPanel({ supplierId }: { supplierId: string }) {
  const [creditDays, setCreditDays] = useState('');
  const [percent, setPercent] = useState('');
  const [days, setDays] = useState('');
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    let active = true;
    supplierBillService.getTerms(supplierId)
      .then(t => { if (!active) return; setCreditDays(text(t.creditDays)); setPercent(text(t.cashDiscountPercent)); setDays(text(t.cashDiscountDays)); })
      .catch(() => { if (active) setError('Terms could not be loaded.'); });
    return () => { active = false; };
  }, [supplierId]);

  const save = async () => {
    setError(''); setMessage('');
    const num = (v: string) => (v.trim() === '' ? null : Number(v));
    const terms = { creditDays: num(creditDays), cashDiscountPercent: num(percent), cashDiscountDays: num(days) };
    if ([terms.creditDays, terms.cashDiscountDays].some(v => v != null && (!Number.isInteger(v) || v < 0 || v > 365))) {
      setError('Days must be whole numbers from 0 to 365.'); return;
    }
    if (terms.cashDiscountPercent != null && !(terms.cashDiscountPercent >= 0 && terms.cashDiscountPercent <= 100)) {
      setError('Cash discount % must be from 0 to 100.'); return;
    }
    if ((terms.cashDiscountPercent != null && terms.cashDiscountPercent > 0) !== (terms.cashDiscountDays != null)) {
      setError('Give both the cash discount % and its days, or neither.'); return;
    }
    setSaving(true);
    try {
      await supplierBillService.setTerms(supplierId, terms);
      setMessage('Terms saved. New bills will use them; posted bills keep their own.');
    } catch (err: any) {
      setError(err?.response?.data?.error ?? 'Terms could not be saved.');
    } finally {
      setSaving(false);
    }
  };

  return (
    <div style={box}>
      <p style={{ fontSize: '14px', fontWeight: 600, margin: '0 0 8px 0' }}>Purchase terms</p>
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(3, minmax(120px, 1fr)) auto', gap: '12px', alignItems: 'end' }}>
        <label style={{ fontSize: '13px' }}>Credit days<input aria-label="Credit days" type="number" min={0} max={365} value={creditDays} onChange={e => setCreditDays(e.target.value)} style={input} /></label>
        <label style={{ fontSize: '13px' }}>Cash discount %<input aria-label="Cash discount %" type="number" min={0} max={100} step={0.01} value={percent} onChange={e => setPercent(e.target.value)} style={input} /></label>
        <label style={{ fontSize: '13px' }}>…if paid within days<input aria-label="Cash discount days" type="number" min={0} max={365} value={days} onChange={e => setDays(e.target.value)} style={input} /></label>
        <button type="button" className="rms-button" disabled={saving} onClick={save}>{saving ? 'Saving…' : 'Save terms'}</button>
      </div>
      {error && <div role="alert" style={{ color: 'var(--rs-danger)', fontSize: '13px', marginTop: '8px' }}>{error}</div>}
      {message && <div role="status" style={{ color: 'var(--rs-success)', fontSize: '13px', marginTop: '8px' }}>{message}</div>}
    </div>
  );
}
