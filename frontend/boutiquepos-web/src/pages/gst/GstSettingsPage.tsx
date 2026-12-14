// src/pages/gst/GstSettingsPage.tsx
// Phase 7 — Module 7.1: Tenant-level GST configuration.
// Admin and Manager only. Cashier role cannot access this page.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.

import { useEffect, useState } from 'react';
import { useAuth } from '../../auth/useAuth';
import { gstConfigService } from '../../services/gst/gstService';
import type { GstConfiguration, SetupGstConfigRequest, GstType } from '../../types/gst';

const GSTIN_REGEX = /^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z]{1}[1-9A-Z]{1}Z[0-9A-Z]{1}$/;

const card: React.CSSProperties = {
  background: 'var(--rs-white)',
  borderRadius: 'var(--rs-radius)',
  padding: '24px',
  border: '1px solid var(--rs-neutral-300)',
  marginBottom: '20px',
};

const label: React.CSSProperties = {
  display: 'block',
  fontSize: '13px',
  fontWeight: 600,
  color: 'var(--rs-neutral-900)',
  marginBottom: '6px',
};

const input: React.CSSProperties = {
  width: '100%',
  padding: '9px 12px',
  fontSize: '14px',
  border: '1px solid var(--rs-neutral-300)',
  borderRadius: 'var(--rs-radius)',
  outline: 'none',
  boxSizing: 'border-box',
  background: 'var(--rs-white)',
  color: 'var(--rs-neutral-900)',
};

const select: React.CSSProperties = { ...input };

const btn = (color = 'var(--rs-primary)'): React.CSSProperties => ({
  padding: '9px 20px',
  background: color,
  color: 'var(--rs-white)',
  border: 'none',
  borderRadius: 'var(--rs-radius)',
  fontSize: '14px',
  fontWeight: 500,
  cursor: 'pointer',
});

const errorStyle: React.CSSProperties = {
  fontSize: '12px',
  color: 'var(--rs-danger)',
  marginTop: '4px',
};

export default function GstSettingsPage() {
  const { user } = useAuth();

  const [config, setConfig] = useState<GstConfiguration | null>(null);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [saved, setSaved] = useState(false);
  const [error, setError] = useState('');

  // Form state
  const [gstin, setGstin] = useState('');
  const [legalName, setLegalName] = useState('');
  const [isInterState, setIsInterState] = useState(false);
  const [defaultGstType, setDefaultGstType] = useState<GstType>('Intrastate');

  // Validation errors
  const [gstinErr, setGstinErr] = useState('');
  const [nameErr, setNameErr] = useState('');

  useEffect(() => {
    load();
  }, []);

  const load = async () => {
    setLoading(true);
    try {
      const data = await gstConfigService.get();
      setConfig(data);
      if (data) {
        setGstin(data.gstRegistrationNumber);
        setLegalName(data.legalBusinessName);
        setIsInterState(data.isInterStateEnabled);
        setDefaultGstType(data.defaultGstType);
      }
    } catch {
      setError('Failed to load GST configuration.');
    } finally {
      setLoading(false);
    }
  };

  const validate = () => {
    let valid = true;
    setGstinErr('');
    setNameErr('');

    if (!gstin.trim()) {
      setGstinErr('GSTIN is required.');
      valid = false;
    } else if (!GSTIN_REGEX.test(gstin.trim().toUpperCase())) {
      setGstinErr('Invalid GSTIN format. Must be 15 alphanumeric characters (e.g. 29ABCDE1234F1Z5).');
      valid = false;
    }

    if (!legalName.trim()) {
      setNameErr('Legal business name is required.');
      valid = false;
    }

    return valid;
  };

  const handleSave = async () => {
    if (!validate()) return;

    setSaving(true);
    setError('');
    setSaved(false);

    const request: SetupGstConfigRequest = {
      gstRegistrationNumber: gstin.trim().toUpperCase(),
      legalBusinessName: legalName.trim(),
      isInterStateEnabled: isInterState,
      defaultGstType,
    };

    try {
      if (config) {
        const updated = await gstConfigService.update(request);
        setConfig(updated);
      } else {
        const created = await gstConfigService.setup(request);
        setConfig(created);
      }
      setSaved(true);
      setTimeout(() => setSaved(false), 3000);
    } catch {
      setError('Failed to save GST configuration. Please try again.');
    } finally {
      setSaving(false);
    }
  };

  // Role guard — only Admin and Manager
  if (user?.role === 'Cashier') {
    return (
      <div style={{ padding: '32px' }}>
        <div style={{ ...card, borderLeft: '4px solid var(--rs-danger)', background: 'var(--rs-danger-bg)' }}>
          <p style={{ color: 'var(--rs-danger)', margin: 0, fontWeight: 500 }}>
            Access Denied — GST Settings are restricted to Admin and Manager roles.
          </p>
        </div>
      </div>
    );
  }

  if (loading) {
    return (
      <div style={{ padding: '32px', color: 'var(--rs-neutral-600)' }}>Loading GST configuration…</div>
    );
  }

  return (
    <div style={{ padding: '32px', maxWidth: '640px' }}>
      {/* Header */}
      <div style={{ marginBottom: '24px' }}>
        <h2 style={{ fontSize: '22px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: '0 0 4px 0' }}>
          GST Configuration
        </h2>
        <p style={{ color: 'var(--rs-neutral-600)', fontSize: '14px', margin: 0 }}>
          Configure your tenant's GST registration details and tax mode. These settings appear on
          all GST invoices and receipts.
        </p>
      </div>

      {/* Status banner */}
      {!config && (
        <div style={{ ...card, background: 'var(--rs-warning-bg)', borderLeft: '4px solid var(--rs-warning)' }}>
          <p style={{ color: 'var(--rs-warning)', margin: 0, fontSize: '13px' }}>
            ⚠️ GST is not yet configured for this store. Fill in the details below to enable
            GST invoice generation.
          </p>
        </div>
      )}

      {saved && (
        <div style={{ ...card, background: 'var(--rs-success-bg)', borderLeft: '4px solid var(--rs-success)' }}>
          <p style={{ color: 'var(--rs-success)', margin: 0, fontSize: '13px' }}>
            ✅ GST configuration saved successfully.
          </p>
        </div>
      )}

      {error && (
        <div style={{ ...card, background: 'var(--rs-danger-bg)', borderLeft: '4px solid var(--rs-danger)' }}>
          <p style={{ color: 'var(--rs-danger)', margin: 0, fontSize: '13px' }}>{error}</p>
        </div>
      )}

      {/* Form */}
      <div style={card}>
        <h3 style={{ fontSize: '15px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: '0 0 20px 0' }}>
          GST Registration Details
        </h3>

        <div style={{ marginBottom: '16px' }}>
          <label style={label}>
            GSTIN (GST Identification Number) <span style={{ color: 'var(--rs-danger)' }}>*</span>
          </label>
          <input
            style={{ ...input, borderColor: gstinErr ? 'var(--rs-danger)' : 'var(--rs-neutral-300)' }}
            value={gstin}
            onChange={e => { setGstin(e.target.value.toUpperCase()); setGstinErr(''); }}
            placeholder="e.g. 29ABCDE1234F1Z5"
            maxLength={15}
          />
          {gstinErr && <p style={errorStyle}>{gstinErr}</p>}
        </div>

        <div style={{ marginBottom: '16px' }}>
          <label style={label}>
            Legal Business Name <span style={{ color: 'var(--rs-danger)' }}>*</span>
          </label>
          <input
            style={{ ...input, borderColor: nameErr ? 'var(--rs-danger)' : 'var(--rs-neutral-300)' }}
            value={legalName}
            onChange={e => { setLegalName(e.target.value); setNameErr(''); }}
            placeholder="As per GST registration"
          />
          {nameErr && <p style={errorStyle}>{nameErr}</p>}
        </div>
      </div>

      <div style={card}>
        <h3 style={{ fontSize: '15px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: '0 0 20px 0' }}>
          Tax Mode
        </h3>

        <div style={{ marginBottom: '16px' }}>
          <label style={label}>Default GST Type</label>
          <select
            style={select}
            value={defaultGstType}
            onChange={e => {
              const val = e.target.value as GstType;
              setDefaultGstType(val);
              setIsInterState(val === 'Interstate');
            }}
          >
            <option value="Intrastate">Intrastate — CGST + SGST applies</option>
            <option value="Interstate">Interstate — IGST applies</option>
          </select>
          <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginTop: '6px' }}>
            Intrastate: Sales within the same state. Interstate: Sales across state borders.
          </p>
        </div>

        <div style={{ display: 'flex', alignItems: 'center', gap: '10px' }}>
          <input
            type="checkbox"
            id="interState"
            checked={isInterState}
            onChange={e => setIsInterState(e.target.checked)}
            style={{ width: '16px', height: '16px', cursor: 'pointer' }}
          />
          <label htmlFor="interState" style={{ fontSize: '14px', color: 'var(--rs-neutral-900)', cursor: 'pointer' }}>
            Enable inter-state (IGST) transaction support
          </label>
        </div>
      </div>

      {/* Save button */}
      <div style={{ display: 'flex', gap: '12px' }}>
        <button style={btn()} onClick={handleSave} disabled={saving}>
          {saving ? 'Saving…' : config ? 'Update GST Configuration' : 'Save GST Configuration'}
        </button>
      </div>

      {/* Current config read-only display */}
      {config && (
        <div style={{ ...card, marginTop: '24px', background: 'var(--rs-neutral-100)' }}>
          <h3 style={{ fontSize: '14px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: '0 0 12px 0' }}>
            Current Active Configuration
          </h3>
          <div style={{ fontSize: '13px', display: 'flex', flexDirection: 'column', gap: '6px' }}>
            <Row label="GSTIN" value={config.gstRegistrationNumber} />
            <Row label="Legal Name" value={config.legalBusinessName} />
            <Row label="Tax Type" value={config.defaultGstType} />
            <Row label="Inter-State Enabled" value={config.isInterStateEnabled ? 'Yes' : 'No'} />
            <Row label="Last Updated" value={new Date(config.updatedAt).toLocaleString()} />
          </div>
        </div>
      )}
    </div>
  );
}

function Row({ label: l, value }: { label: string; value: string }) {
  return (
    <div style={{ display: 'flex', gap: '12px' }}>
      <span style={{ color: 'var(--rs-neutral-600)', minWidth: '160px' }}>{l}:</span>
      <span style={{ color: 'var(--rs-neutral-900)', fontWeight: 500 }}>{value}</span>
    </div>
  );
}