// src/components/customers/ReverseCollectionDialog.tsx
// C4 Step 2 — customer collection reversal. Manager email + PIN issues a
// 60-second Purpose=CollectionReversal approval token (POST
// /api/collections/{id}/issue-reversal-token), which is immediately consumed
// by POST /api/collections/{id}/reverse. Styling mirrors
// components/billing/ManagerApprovalDialog.tsx.

import { useState, type FormEvent } from 'react';
import { customerService } from '../../services/customer/customerService';
import type { ReverseCollectionResult } from '../../types/customer';

interface ReverseCollectionDialogProps {
  collectionId: string;
  amount: number;
  onReversed: (result: ReverseCollectionResult) => void;
  onCancel: () => void;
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

export default function ReverseCollectionDialog({
  collectionId,
  amount,
  onReversed,
  onCancel,
}: ReverseCollectionDialogProps) {
  const [email, setEmail] = useState('');
  const [pin, setPin] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    setSubmitting(true);
    try {
      // Step 1: issue the token (manager identity + PIN verified server-side).
      const tokenRes = await customerService.issueCollectionReversalToken(
        collectionId,
        email.trim(),
        pin.trim()
      );
      // Step 2: immediately consume it to perform the reversal. If this second
      // call fails (e.g. network drop), the token is still single-use and the
      // manager must re-approve — this dialog does not retry silently with a
      // stale token.
      const reverseRes = await customerService.reverseCollection(
        collectionId,
        tokenRes.data.approvalTokenId
      );
      onReversed(reverseRes.data);
    } catch (err: any) {
      const msg = err?.response?.data?.error ?? 'Could not reverse this collection.';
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
        aria-labelledby="reverse-collection-title"
        data-testid="reverse-collection-dialog"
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
          id="reverse-collection-title"
          style={{ fontSize: '16px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: 0 }}
        >
          Manager Approval Required
        </h3>

        <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: 0 }}>
          Reverse a ₹{amount.toLocaleString('en-IN', { minimumFractionDigits: 2 })} collection. This
          writes a compensating ledger entry; the original record is never edited.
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
            data-testid="reverse-collection-email-input"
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
            data-testid="reverse-collection-pin-input"
            style={{ ...inputStyle, fontFamily: 'monospace', letterSpacing: '0.15em' }}
          />
        </div>

        {error && (
          <div
            data-testid="reverse-collection-error"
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
            data-testid="reverse-collection-cancel"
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
            data-testid="reverse-collection-confirm"
            style={{
              padding: '8px 16px',
              fontSize: '13px',
              border: 'none',
              borderRadius: 'var(--rs-radius)',
              color: 'var(--rs-white)',
              background: 'var(--rs-danger)',
              cursor: submitting ? 'not-allowed' : 'pointer',
              opacity: submitting ? 0.6 : 1,
            }}
          >
            {submitting ? 'Reversing...' : 'Reverse Collection'}
          </button>
        </div>
      </form>
    </div>
  );
}
