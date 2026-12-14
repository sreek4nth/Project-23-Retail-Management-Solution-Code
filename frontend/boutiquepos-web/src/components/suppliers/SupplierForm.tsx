// src/components/suppliers/SupplierForm.tsx
// Phase 8 — Supplier master + contact + classification form (create & edit).
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.

import { useState } from 'react';
import type { SupplierDetail, SupplierFormData, SupplierType, PaymentTerms } from '../../types/supplier';

interface SupplierFormProps {
  initial?: SupplierDetail;
  onSubmit: (data: SupplierFormData) => Promise<void>;
  onCancel: () => void;
  submitting: boolean;
  error: string;
}

const SUPPLIER_TYPES: SupplierType[] = [
  'General', 'Manufacturer', 'Distributor', 'Importer', 'LocalVendor',
];

const PAYMENT_TERMS: { value: PaymentTerms; label: string }[] = [
  { value: 'Immediate', label: 'Immediate' },
  { value: 'Net7',      label: 'Net 7 days' },
  { value: 'Net15',     label: 'Net 15 days' },
  { value: 'Net30',     label: 'Net 30 days' },
  { value: 'Net60',     label: 'Net 60 days' },
];

const GSTIN_REGEX = /^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z]{1}[1-9A-Z]{1}Z[0-9A-Z]{1}$/;

export function SupplierForm({ initial, onSubmit, onCancel, submitting, error }: SupplierFormProps) {
  // Master
  const [name, setName]               = useState(initial?.name ?? '');
  const [isPreferred, setIsPreferred] = useState(initial?.isPreferred ?? false);
  const [supplierType, setSupplierType] = useState<SupplierType>(initial?.supplierType ?? 'General');
  const [remarks, setRemarks]         = useState(initial?.remarks ?? '');

  // Contact
  const [contactPersonName, setContactPersonName] = useState(initial?.contactPersonName ?? '');
  const [phone, setPhone]       = useState(initial?.phone ?? '');
  const [email, setEmail]       = useState(initial?.email ?? '');
  const [gstin, setGstin]       = useState(initial?.gstin ?? '');
  const [addressLine1, setAddressLine1] = useState(initial?.addressLine1 ?? '');
  const [city, setCity]         = useState(initial?.city ?? '');
  const [state, setState]       = useState(initial?.state ?? '');
  const [pincode, setPincode]   = useState(initial?.pincode ?? '');
  const [paymentTerms, setPaymentTerms] = useState<PaymentTerms | ''>(initial?.paymentTerms ?? '');

  const [gstinError, setGstinError] = useState('');

  const fieldStyle: React.CSSProperties = {
    width: '100%',
    padding: '8px 12px',
    borderRadius: 'var(--rs-radius)',
    border: '1px solid var(--rs-neutral-300)',
    fontSize: '14px',
    boxSizing: 'border-box',
    outline: 'none',
    background: 'var(--rs-white)',
    color: 'var(--rs-neutral-900)',
  };

  const labelStyle: React.CSSProperties = {
    display: 'block',
    fontSize: '13px',
    fontWeight: '500',
    color: 'var(--rs-neutral-900)',
    marginBottom: '4px',
  };

  const sectionTitle: React.CSSProperties = {
    fontSize: '13px',
    fontWeight: '600',
    color: 'var(--rs-primary)',
    textTransform: 'uppercase',
    letterSpacing: '0.05em',
    borderBottom: '1px solid var(--rs-neutral-300)',
    paddingBottom: '8px',
    marginBottom: '16px',
    marginTop: '8px',
  };

  const handleGstinChange = (v: string) => {
    const upper = v.toUpperCase();
    setGstin(upper);
    if (upper && !GSTIN_REGEX.test(upper)) {
      setGstinError('Invalid GSTIN format (15-character alphanumeric).');
    } else {
      setGstinError('');
    }
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (gstin && !GSTIN_REGEX.test(gstin)) return;
    await onSubmit({
      name:              name.trim(),
      isPreferred,
      supplierType,
      remarks:           remarks.trim() || undefined,
      contactPersonName: contactPersonName.trim() || undefined,
      phone:             phone.trim() || undefined,
      email:             email.trim() || undefined,
      gstin:             gstin.trim() || undefined,
      addressLine1:      addressLine1.trim() || undefined,
      city:              city.trim() || undefined,
      state:             state.trim() || undefined,
      pincode:           pincode.trim() || undefined,
      paymentTerms:      (paymentTerms as PaymentTerms) || undefined,
    });
  };

  return (
    <form onSubmit={handleSubmit}>
      <div style={{ display: 'flex', flexDirection: 'column', gap: '16px' }}>

        {/* ── Supplier Master ── */}
        <p style={sectionTitle}>Supplier Details</p>

        <div>
          <label style={labelStyle}>Supplier Name <span style={{ color: 'var(--rs-danger)' }}>*</span></label>
          <input
            type="text"
            value={name}
            onChange={e => setName(e.target.value)}
            placeholder="e.g. Sharma Textiles Pvt Ltd"
            required
            maxLength={200}
            style={fieldStyle}
          />
        </div>

        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '12px' }}>
          <div>
            <label style={labelStyle}>Supplier Type</label>
            <select value={supplierType} onChange={e => setSupplierType(e.target.value as SupplierType)} style={fieldStyle}>
              {SUPPLIER_TYPES.map(t => (
                <option key={t} value={t}>{t === 'LocalVendor' ? 'Local Vendor' : t}</option>
              ))}
            </select>
          </div>
          <div style={{ display: 'flex', alignItems: 'center', gap: '8px', paddingTop: '20px' }}>
            <input
              type="checkbox"
              id="isPreferred"
              checked={isPreferred}
              onChange={e => setIsPreferred(e.target.checked)}
              style={{ width: '16px', height: '16px', accentColor: 'var(--rs-primary)' }}
            />
            <label htmlFor="isPreferred" style={{ fontSize: '14px', color: 'var(--rs-neutral-900)', cursor: 'pointer' }}>
              Mark as preferred supplier
            </label>
          </div>
        </div>

        <div>
          <label style={labelStyle}>Remarks <span style={{ color: 'var(--rs-neutral-600)' }}>(optional)</span></label>
          <textarea
            value={remarks}
            onChange={e => setRemarks(e.target.value)}
            placeholder="Any internal notes about this supplier"
            rows={2}
            maxLength={1000}
            style={{ ...fieldStyle, resize: 'vertical' }}
          />
        </div>

        {/* ── Contact Details ── */}
        <p style={sectionTitle}>Contact Details</p>

        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '12px' }}>
          <div>
            <label style={labelStyle}>Contact Person <span style={{ color: 'var(--rs-neutral-600)' }}>(optional)</span></label>
            <input
              type="text"
              value={contactPersonName}
              onChange={e => setContactPersonName(e.target.value)}
              placeholder="e.g. Rajesh Sharma"
              maxLength={200}
              style={fieldStyle}
            />
          </div>
          <div>
            <label style={labelStyle}>Phone <span style={{ color: 'var(--rs-neutral-600)' }}>(optional)</span></label>
            <input
              type="tel"
              value={phone}
              onChange={e => setPhone(e.target.value)}
              placeholder="e.g. 9876543210"
              maxLength={20}
              style={fieldStyle}
            />
          </div>
        </div>

        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '12px' }}>
          <div>
            <label style={labelStyle}>Email <span style={{ color: 'var(--rs-neutral-600)' }}>(optional)</span></label>
            <input
              type="email"
              value={email}
              onChange={e => setEmail(e.target.value)}
              placeholder="e.g. rajesh@sharmafabrics.com"
              maxLength={200}
              style={fieldStyle}
            />
          </div>
          <div>
            <label style={labelStyle}>
              GSTIN <span style={{ color: 'var(--rs-neutral-600)' }}>(optional)</span>
            </label>
            <input
              type="text"
              value={gstin}
              onChange={e => handleGstinChange(e.target.value)}
              placeholder="e.g. 29ABCDE1234F1Z5"
              maxLength={15}
              style={{ ...fieldStyle, borderColor: gstinError ? 'var(--rs-danger)' : 'var(--rs-neutral-300)' }}
            />
            {gstinError && <p style={{ color: 'var(--rs-danger)', fontSize: '12px', margin: '4px 0 0 0' }}>{gstinError}</p>}
          </div>
        </div>

        <div>
          <label style={labelStyle}>Address <span style={{ color: 'var(--rs-neutral-600)' }}>(optional)</span></label>
          <input
            type="text"
            value={addressLine1}
            onChange={e => setAddressLine1(e.target.value)}
            placeholder="Street address"
            maxLength={300}
            style={fieldStyle}
          />
        </div>

        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 1fr', gap: '12px' }}>
          <div>
            <label style={labelStyle}>City</label>
            <input type="text" value={city} onChange={e => setCity(e.target.value)} placeholder="City" maxLength={100} style={fieldStyle} />
          </div>
          <div>
            <label style={labelStyle}>State</label>
            <input type="text" value={state} onChange={e => setState(e.target.value)} placeholder="State" maxLength={100} style={fieldStyle} />
          </div>
          <div>
            <label style={labelStyle}>Pincode</label>
            <input type="text" value={pincode} onChange={e => setPincode(e.target.value)} placeholder="560001" maxLength={10} style={fieldStyle} />
          </div>
        </div>

        <div>
          <label style={labelStyle}>Payment Terms <span style={{ color: 'var(--rs-neutral-600)' }}>(optional)</span></label>
          <select value={paymentTerms} onChange={e => setPaymentTerms(e.target.value as PaymentTerms | '')} style={fieldStyle}>
            <option value="">— Not specified —</option>
            {PAYMENT_TERMS.map(t => (
              <option key={t.value} value={t.value}>{t.label}</option>
            ))}
          </select>
        </div>

        {/* ── Error & Actions ── */}
        {error && (
          <p style={{ color: 'var(--rs-danger)', fontSize: '13px', margin: 0 }}>{error}</p>
        )}

        <div style={{ display: 'flex', gap: '8px', justifyContent: 'flex-end', paddingTop: '8px' }}>
          <button
            type="button"
            onClick={onCancel}
            disabled={submitting}
            style={{ padding: '8px 16px', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)', background: 'var(--rs-white)', fontSize: '14px', cursor: 'pointer', color: 'var(--rs-neutral-900)' }}
          >
            Cancel
          </button>
          <button
            type="submit"
            disabled={submitting || !!gstinError}
            style={{
              padding: '8px 20px',
              borderRadius: 'var(--rs-radius)',
              border: 'none',
              background: (submitting || !!gstinError) ? 'var(--rs-neutral-300)' : 'var(--rs-primary)',
              color: 'var(--rs-white)',
              fontSize: '14px',
              fontWeight: '500',
              cursor: (submitting || !!gstinError) ? 'not-allowed' : 'pointer',
            }}
          >
            {submitting ? 'Saving...' : initial ? 'Update Supplier' : 'Create Supplier'}
          </button>
        </div>
      </div>
    </form>
  );
}