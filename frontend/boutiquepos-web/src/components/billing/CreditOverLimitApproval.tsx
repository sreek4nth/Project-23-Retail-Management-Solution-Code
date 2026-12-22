// W4 slice 7 (CTL-07, CTL-09; W4-06): a credit sale above the customer's approved limit. Another owner or manager
// (not the person selling) enters their email and PIN; the server issues a 60-second approval bound to this
// customer, this credit amount, the balance after the sale and the limit. The sale is then sent again with it.
import { useState, type FormEvent } from 'react';
import { creditLimitService } from '../../services/customer/creditLimitService';
import { getApiError } from '../../api/apiError';

const inr = (n: number) => '₹' + n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

export default function CreditOverLimitApproval({ customerId, creditAmount, onApproved, onCancel }: {
  customerId: string; creditAmount: number; onApproved: (tokenId: string) => void; onCancel: () => void;
}) {
  const [email, setEmail] = useState('');
  const [pin, setPin] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    if (!email.trim() || !pin.trim()) { setError('The approving owner or manager enters their email and PIN.'); return; }
    setBusy(true); setError('');
    try {
      const r = await creditLimitService.approveOverLimit(customerId, creditAmount, email.trim(), pin.trim());
      onApproved(r.approvalTokenId);
    } catch (err) { setError(getApiError(err, 'Approval was refused.').message); }
    finally { setPin(''); setBusy(false); }
  };

  return (
    <div role="dialog" aria-label="Approve credit above the limit" data-testid="credit-over-limit"
      style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.35)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 50 }}>
      <form onSubmit={submit} style={{ background: 'var(--rs-white)', padding: '20px', borderRadius: 'var(--rs-radius)', width: '360px' }}>
        <h3 style={{ marginTop: 0, fontSize: '16px' }}>Credit above the limit</h3>
        <p style={{ fontSize: '13px' }}>
          {inr(creditAmount)} on credit takes this customer above the approved limit. Another owner or manager must approve this sale.
        </p>
        <label style={{ fontSize: '13px', display: 'block' }}>Approver email
          <input aria-label="Approver email" value={email} onChange={e => setEmail(e.target.value)} autoComplete="off" style={{ width: '100%' }} />
        </label>
        <label style={{ fontSize: '13px', display: 'block', marginTop: '8px' }}>Approver PIN
          <input aria-label="Approver PIN" type="password" inputMode="numeric" value={pin} onChange={e => setPin(e.target.value)} autoComplete="off" style={{ width: '100%' }} />
        </label>
        {error && <p role="alert" style={{ color: 'var(--rs-danger)', fontSize: '13px' }}>{error}</p>}
        <div style={{ display: 'flex', gap: '8px', marginTop: '12px' }}>
          <button type="submit" disabled={busy}>Approve and finish the sale</button>
          <button type="button" disabled={busy} onClick={onCancel}>Cancel</button>
        </div>
      </form>
    </div>
  );
}
