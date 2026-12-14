// src/components/suppliers/ResolveDiscrepancyDialog.tsx
// C4 Step 2 — manager approval for one disputed supplier-bill line.
// Mirrors components/billing/ManagerApprovalDialog.tsx's email+PIN flow, but
// issues+consumes a Purpose=BillDiscrepancy token for one specific bill line
// (POST /api/supplier-bills/issue-discrepancy-token, then /approve-discrepancy).
// Shared by PostSupplierBillPage (right after posting) and SupplierDetailPage
// (Supplier Bills list, for a bill left Disputed — G-08).

import { useState, type FormEvent } from 'react';
import { supplierBillService } from '../../services/supplierBills/supplierBillService';

const inputStyle: React.CSSProperties = {
  width: '100%',
  padding: '6px 8px',
  borderRadius: 'var(--rs-radius)',
  border: '1px solid var(--rs-neutral-300)',
  fontSize: '13px',
  color: 'var(--rs-neutral-900)',
  background: 'var(--rs-white)',
  boxSizing: 'border-box',
};

export default function ResolveDiscrepancyDialog({
  supplierBillLineItemId,
  onResolved,
  onCancel,
}: {
  supplierBillLineItemId: string;
  onResolved: (result: { state: string; linesApproved: number; linesRemaining: number }) => void;
  onCancel: () => void;
}) {
  const [email, setEmail] = useState('');
  const [pin, setPin] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    setSubmitting(true);
    try {
      const tokenResult = await supplierBillService.issueDiscrepancyToken(
        supplierBillLineItemId,
        email.trim(),
        pin.trim()
      );
      const approveResult = await supplierBillService.approveDiscrepancy(
        supplierBillLineItemId,
        tokenResult.approvalTokenId
      );
      onResolved(approveResult);
    } catch (err: any) {
      const msg = err?.response?.data?.error ?? 'Could not resolve this discrepancy.';
      setError(msg);
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.4)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 1000 }}>
      <form
        onSubmit={handleSubmit}
        role="dialog"
        data-testid="resolve-discrepancy-dialog"
        style={{ background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', padding: '24px', width: '100%', maxWidth: '420px', boxShadow: '0 20px 60px rgba(0,0,0,0.2)', display: 'flex', flexDirection: 'column', gap: '16px' }}
      >
        <h3 style={{ fontSize: '16px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: 0 }}>
          Manager Approval — Bill Discrepancy
        </h3>
        <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: 0 }}>
          Billed quantity/cost differs from the matched goods receipt line. A manager must approve
          this line before the bill can post.
        </p>
        <div>
          <label style={{ display: 'block', fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)', marginBottom: '4px' }}>Manager email</label>
          <input type="email" value={email} onChange={(e) => setEmail(e.target.value)} required autoComplete="off" style={inputStyle} data-testid="discrepancy-email-input" />
        </div>
        <div>
          <label style={{ display: 'block', fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)', marginBottom: '4px' }}>Manager PIN</label>
          <input
            type="password" inputMode="numeric" pattern="\d{4,6}" maxLength={6} value={pin}
            onChange={(e) => setPin(e.target.value.replace(/\D/g, ''))} required autoComplete="off"
            style={{ ...inputStyle, fontFamily: 'monospace', letterSpacing: '0.15em' }}
            data-testid="discrepancy-pin-input"
          />
        </div>
        {error && (
          <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', color: 'var(--rs-danger)', padding: '10px 14px', borderRadius: 'var(--rs-radius)', fontSize: '13px' }}>
            {error}
          </div>
        )}
        <div style={{ display: 'flex', gap: '12px', justifyContent: 'flex-end' }}>
          <button type="button" onClick={onCancel} disabled={submitting} style={{ padding: '8px 16px', fontSize: '13px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', color: 'var(--rs-neutral-900)', background: 'var(--rs-white)', cursor: submitting ? 'not-allowed' : 'pointer' }}>
            Cancel
          </button>
          <button type="submit" disabled={submitting} style={{ padding: '8px 16px', fontSize: '13px', border: 'none', borderRadius: 'var(--rs-radius)', color: 'var(--rs-white)', background: 'var(--rs-primary)', cursor: submitting ? 'not-allowed' : 'pointer', opacity: submitting ? 0.6 : 1 }}>
            {submitting ? 'Approving...' : 'Approve Line'}
          </button>
        </div>
      </form>
    </div>
  );
}
