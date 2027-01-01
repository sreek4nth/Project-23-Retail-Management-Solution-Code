import { useState } from 'react';
import type { Customer, CustomerFormData } from '../../types/customer';

interface CustomerFormProps {
  initial?: Customer;
  onSubmit: (data: CustomerFormData) => Promise<void>;
  onCancel: () => void;
  submitting: boolean;
  error: string;
  /** ENH-03: values typed elsewhere (the counter's customer search) for a new customer. */
  prefill?: Partial<CustomerFormData>;
}

export function CustomerForm({ initial, onSubmit, onCancel, submitting, error, prefill }: CustomerFormProps) {
  const [name, setName] = useState(initial?.name ?? prefill?.name ?? '');
  const [mobileNumber, setMobileNumber] = useState(initial?.mobileNumber ?? prefill?.mobileNumber ?? '');
  const [email, setEmail] = useState(initial?.email ?? '');
  const [address, setAddress] = useState(initial?.address ?? '');

  // Same style tokens as CategoryForm.tsx / BrandForm.tsx / ProductForm.tsx /
  // VariantForm.tsx, so every popup form in the app looks and feels identical.
  const fieldStyle: React.CSSProperties = {
    width: '100%',
    padding: '8px 12px',
    borderRadius: 'var(--rs-radius)',
    border: '1px solid var(--rs-neutral-300)',
    fontSize: '13px',
    color: 'var(--rs-neutral-900)',
    background: 'var(--rs-white)',
    boxSizing: 'border-box',
  };

  const labelStyle: React.CSSProperties = {
    display: 'block',
    fontSize: '13px',
    fontWeight: 500,
    color: 'var(--rs-neutral-900)',
    marginBottom: '4px',
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    await onSubmit({
      name: name.trim(),
      mobileNumber: mobileNumber.trim(),
      email: email.trim() || undefined,
      address: address.trim() || undefined,
    });
  };

  return (
    <form onSubmit={handleSubmit}>
      <div style={{ display: 'flex', flexDirection: 'column', gap: '16px' }}>

        <div>
          <label htmlFor="customer-form-name" style={labelStyle}>
            Customer Name <span style={{ color: 'var(--rs-danger)' }}>*</span>
          </label>
          <input
            type="text"
            value={name}
            id="customer-form-name"
            autoFocus={!!prefill && !prefill.name}
            onChange={(e) => setName(e.target.value)}
            placeholder="e.g. Priya Sharma"
            required
            style={fieldStyle}
          />
        </div>

        <div>
          <label htmlFor="customer-form-mobile" style={labelStyle}>
            Mobile Number <span style={{ color: 'var(--rs-danger)' }}>*</span>
          </label>
          <input
            type="tel"
            value={mobileNumber}
            id="customer-form-mobile"
            autoFocus={!!prefill?.name}
            onChange={(e) => setMobileNumber(e.target.value)}
            placeholder="e.g. 9876543210"
            required
            style={fieldStyle}
          />
        </div>

        <div>
          <label style={labelStyle}>Email <span style={{ color: 'var(--rs-neutral-600)', fontWeight: 'normal' }}>(optional)</span></label>
          <input
            type="email"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            placeholder="e.g. priya@email.com"
            style={fieldStyle}
          />
        </div>

        <div>
          <label style={labelStyle}>Address <span style={{ color: 'var(--rs-neutral-600)', fontWeight: 'normal' }}>(optional)</span></label>
          <textarea
            value={address}
            onChange={(e) => setAddress(e.target.value)}
            placeholder="Street, City, State"
            rows={2}
            style={{ ...fieldStyle, resize: 'vertical' }}
          />
        </div>

        {error && (
          <p style={{ color: 'var(--rs-danger)', fontSize: '13px', margin: 0 }}>{error}</p>
        )}

        <div style={{ display: 'flex', gap: '8px', justifyContent: 'flex-end' }}>
          <button
            type="button"
            onClick={onCancel}
            disabled={submitting}
            style={{
              padding: '8px 16px',
              borderRadius: 'var(--rs-radius)',
              border: '1px solid var(--rs-neutral-300)',
              background: 'var(--rs-white)',
              color: 'var(--rs-neutral-900)',
              fontSize: '13px',
              cursor: 'pointer',
            }}
          >
            Cancel
          </button>
          <button
            type="submit"
            disabled={submitting}
            style={{
              padding: '8px 16px',
              borderRadius: 'var(--rs-radius)',
              border: 'none',
              background: submitting ? 'var(--rs-neutral-300)' : 'var(--rs-primary)',
              color: 'var(--rs-white)',
              fontSize: '13px',
              fontWeight: 500,
              cursor: submitting ? 'not-allowed' : 'pointer',
              opacity: submitting ? 0.7 : 1,
            }}
          >
            {submitting ? 'Saving...' : initial ? 'Update Customer' : 'Create Customer'}
          </button>
        </div>
      </div>
    </form>
  );
}