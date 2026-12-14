// C3 DEC-06: manager approval dialog.
// Cashier asks the manager to enter their email + PIN. On success, the backend
// issues a single-use approval token bound to the calling cashier; the dialog
// passes the token id to onApprove, which the caller includes in the sale post.
//
// The dialog does NOT validate the PIN locally - that's server-side. Wrong PIN,
// locked manager, manager-has-no-PIN all come back as distinct errors.

import { useState, type FormEvent } from 'react';
import { managerApprovalService } from '../../services/billing/managerApprovalService';
import type { VerifyManagerPinCartItem } from '../../types/managerApproval';

interface ManagerApprovalDialogProps {
  reason: string;
  onApprove: (approvalTokenId: string) => void;
  onCancel: () => void;
  // C3 Item 2b: financial payload the manager is approving. Forwarded to the
  // backend so the resulting token is bound to this exact cart.
  cartPayload?: {
    items: VerifyManagerPinCartItem[];
    invoiceDiscountType?: string;
    invoiceDiscountValue?: number;
    acknowledgedGrandTotal: number;
  };
}

const inputStyle: React.CSSProperties = {
  width: '100%',
  padding: '8px 12px',
  borderRadius: 'var(--rs-radius)',
  border: '1px solid var(--rs-neutral-300)',
  fontSize: '14px',
  color: 'var(--rs-neutral-900)',
  background: 'var(--rs-white)',
  boxSizing: 'border-box',
};

export default function ManagerApprovalDialog({
  reason,
  onApprove,
  onCancel,
  cartPayload,
}: ManagerApprovalDialogProps) {
  const [email, setEmail] = useState('');
  const [pin, setPin] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    setSubmitting(true);
    try {
      const res = await managerApprovalService.verifyPin({
        managerEmail: email.trim(),
        pin: pin.trim(),
        ...(cartPayload ?? {}),
      });
      onApprove(res.data.approvalTokenId);
    } catch (err: any) {
      const msg = err?.response?.data?.error ?? 'Could not verify manager PIN.';
      setError(msg);
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div
      style={{
        position: 'fixed',
        inset: 0,
        background: 'rgba(0,0,0,0.4)',
        display: 'flex',
        alignItems: 'center',
        justifyContent: 'center',
        zIndex: 1000,
      }}
    >
      <form
        onSubmit={handleSubmit}
        role="dialog"
        aria-labelledby="manager-approval-title"
        data-testid="manager-approval-dialog"
        style={{
          background: 'var(--rs-white)',
          borderRadius: 'var(--rs-radius)',
          padding: '24px',
          width: '100%',
          maxWidth: '440px',
          boxShadow: '0 20px 60px rgba(0,0,0,0.2)',
          display: 'flex',
          flexDirection: 'column',
          gap: '16px',
        }}
      >
        <h3
          id="manager-approval-title"
          style={{ fontSize: '16px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: 0 }}
        >
          Manager Approval Required
        </h3>

        <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: 0 }}>
          {reason}
        </p>

        <div>
          <label style={{ display: 'block', fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)', marginBottom: '4px' }}>
            Manager email
          </label>
          <input
            type="email"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            placeholder="manager@example.com"
            autoComplete="off"
            required
            data-testid="manager-email-input"
            style={inputStyle}
          />
        </div>

        <div>
          <label style={{ display: 'block', fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)', marginBottom: '4px' }}>
            Manager PIN
          </label>
          <input
            type="password"
            inputMode="numeric"
            pattern="\d{4,6}"
            value={pin}
            onChange={(e) => setPin(e.target.value.replace(/\D/g, ''))}
            placeholder="4-6 digits"
            maxLength={6}
            autoComplete="off"
            required
            data-testid="manager-pin-input"
            style={{ ...inputStyle, fontFamily: 'monospace', letterSpacing: '0.15em' }}
          />
        </div>

        {error && (
          <div
            data-testid="manager-approval-error"
            style={{
              background: 'var(--rs-danger-bg)',
              border: '1px solid var(--rs-danger)',
              color: 'var(--rs-danger)',
              padding: '10px 14px',
              borderRadius: 'var(--rs-radius)',
              fontSize: '13px',
            }}
          >
            {error}
          </div>
        )}

        <div style={{ display: 'flex', gap: '12px', justifyContent: 'flex-end', paddingTop: '4px' }}>
          <button
            type="button"
            onClick={onCancel}
            disabled={submitting}
            data-testid="manager-approval-cancel"
            style={{
              padding: '8px 16px',
              fontSize: '13px',
              border: '1px solid var(--rs-neutral-300)',
              borderRadius: 'var(--rs-radius)',
              color: 'var(--rs-neutral-900)',
              background: 'var(--rs-white)',
              cursor: submitting ? 'not-allowed' : 'pointer',
            }}
          >
            Cancel
          </button>
          <button
            type="submit"
            disabled={submitting}
            data-testid="manager-approval-confirm"
            style={{
              padding: '8px 16px',
              fontSize: '13px',
              border: 'none',
              borderRadius: 'var(--rs-radius)',
              color: 'var(--rs-white)',
              background: 'var(--rs-primary)',
              cursor: submitting ? 'not-allowed' : 'pointer',
              opacity: submitting ? 0.6 : 1,
            }}
          >
            {submitting ? 'Verifying...' : 'Approve'}
          </button>
        </div>
      </form>
    </div>
  );
}