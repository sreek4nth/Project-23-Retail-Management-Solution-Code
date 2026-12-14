// src/pages/integrations/ProviderConfigurePage.tsx
// Phase 10 — Configure/edit credentials for a single integration provider.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.

import { useEffect, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { integrationProviderService } from '../../services/integrations/integrationProviderService';
import type { IntegrationProviderType } from '../../types/integrations';

// Credential field sets per provider — kept in the UI layer since the backend
// stores credentials as a generic key/value dictionary (no schema change needed
// to add a field here).
const CREDENTIAL_FIELDS: Record<IntegrationProviderType, { key: string; label: string; secret?: boolean }[]> = {
  Shopify: [
    { key: 'ShopDomain', label: 'Shop Domain (e.g. my-store.myshopify.com)' },
    { key: 'AdminApiAccessToken', label: 'Admin API Access Token', secret: true },
    { key: 'LocationId', label: 'Location ID (for inventory sync)' },
  ],
  WooCommerce: [
    { key: 'StoreUrl', label: 'Store URL' },
    { key: 'ConsumerKey', label: 'Consumer Key', secret: true },
    { key: 'ConsumerSecret', label: 'Consumer Secret', secret: true },
  ],
  Razorpay: [
    { key: 'KeyId', label: 'Key ID' },
    { key: 'KeySecret', label: 'Key Secret', secret: true },
  ],
  WhatsApp: [
    { key: 'BusinessPhoneNumber', label: 'Business Phone Number' },
  ],
};

export default function ProviderConfigurePage() {
  const navigate = useNavigate();
  const { providerId } = useParams();
  const [searchParams] = useSearchParams();
  const providerType = (searchParams.get('type') || 'Shopify') as IntegrationProviderType;

  const [displayName, setDisplayName] = useState<string>(providerType);
  const [isEnabled, setIsEnabled] = useState(true);
  const [credentials, setCredentials] = useState<Record<string, string>>({});
  const [configuredKeys, setConfiguredKeys] = useState<string[]>([]);
  const [loadingExisting, setLoadingExisting] = useState(false);
  const [saving, setSaving] = useState(false);
  const [testResult, setTestResult] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const fields = CREDENTIAL_FIELDS[providerType] || [];
  const isEditing = Boolean(providerId);

  // When editing an existing provider (came here via "Manage"), load its current
  // display name / enabled flag / which credential keys are already set.
  // Credential VALUES are never returned by the API (by design), so those fields
  // stay blank — leaving one blank on save keeps the existing encrypted value
  // untouched rather than wiping it out.
  useEffect(() => {
    if (!providerId) return;

    setLoadingExisting(true);
    integrationProviderService.getAll()
      .then((providers) => {
        const existing = providers.find((p) => p.integrationProviderId === providerId);
        if (existing) {
          setDisplayName(existing.displayName);
          setIsEnabled(existing.isEnabled);
          setConfiguredKeys(existing.configuredCredentialKeys);
        }
      })
      .catch(() => setError('Failed to load existing provider configuration.'))
      .finally(() => setLoadingExisting(false));
  }, [providerId]);

  const handleSave = async () => {
    try {
      setSaving(true);
      setError(null);

      // Only send credential fields the user actually typed something into.
      // Blank fields on an edit are intentionally omitted so the backend leaves
      // the existing encrypted value alone instead of overwriting it with "".
      const credentialsToSend = Object.fromEntries(
        Object.entries(credentials).filter(([, value]) => value.trim().length > 0)
      );

      const result = await integrationProviderService.configure({
        providerType,
        displayName,
        isEnabled,
        credentials: credentialsToSend,
      });
      navigate(`/integrations/${result.integrationProviderId}/mappings`);
    } catch (err: any) {
      setError(err?.response?.data?.message || 'Failed to save provider configuration.');
    } finally {
      setSaving(false);
    }
  };

  const handleTest = async () => {
    if (!providerId) {
      setTestResult('Save the configuration first, then test the connection.');
      return;
    }
    const result = await integrationProviderService.testConnection(providerId);
    setTestResult(result.message);
  };

  const inputStyle: React.CSSProperties = {
    display: 'block', width: '100%', padding: '8px 12px',
    border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)',
    marginTop: '4px', boxSizing: 'border-box', fontSize: '14px',
    background: 'var(--rs-white)', color: 'var(--rs-neutral-900)',
  };

  return (
    <div style={{ padding: '24px', maxWidth: '560px' }}>
      <Link to="/integrations" style={{ fontSize: '13px', color: 'var(--rs-primary)', display: 'inline-block', marginBottom: '12px' }}>
        ← Back to Providers
      </Link>
      <h1 style={{ fontSize: '22px', fontWeight: 600, marginBottom: '16px', color: 'var(--rs-neutral-900)' }}>
        {isEditing ? `Manage ${providerType}` : `Connect ${providerType}`}
      </h1>

      {loadingExisting && <p style={{ color: 'var(--rs-neutral-600)' }}>Loading existing configuration...</p>}
      {error && <p style={{ color: 'var(--rs-danger)' }}>{error}</p>}
      {testResult && <p style={{ color: 'var(--rs-success)' }}>{testResult}</p>}

      <label style={{ display: 'block', marginBottom: '12px' }}>
        <span style={{ fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)' }}>Display Name</span>
        <input
          value={displayName}
          onChange={(e) => setDisplayName(e.target.value)}
          style={inputStyle}
        />
      </label>

      {fields.map((f) => {
        const alreadySet = configuredKeys.includes(f.key);
        return (
          <label key={f.key} style={{ display: 'block', marginBottom: '12px' }}>
            <span style={{ fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)' }}>{f.label}</span>
            <input
              type={f.secret ? 'password' : 'text'}
              value={credentials[f.key] || ''}
              onChange={(e) => setCredentials((prev) => ({ ...prev, [f.key]: e.target.value }))}
              placeholder={alreadySet ? 'Already set — leave blank to keep current value' : ''}
              style={inputStyle}
            />
          </label>
        );
      })}

      <label style={{ display: 'flex', alignItems: 'center', gap: '8px', marginBottom: '20px' }}>
        <input type="checkbox" checked={isEnabled} onChange={(e) => setIsEnabled(e.target.checked)} style={{ accentColor: 'var(--rs-primary)' }} />
        <span style={{ fontSize: '13px', color: 'var(--rs-neutral-900)' }}>Enabled</span>
      </label>

      <div style={{ display: 'flex', gap: '12px' }}>
        <button
          onClick={handleSave}
          disabled={saving}
          style={{ background: 'var(--rs-primary)', color: 'var(--rs-white)', padding: '8px 16px', borderRadius: 'var(--rs-radius)', border: 'none', fontSize: '14px', cursor: saving ? 'not-allowed' : 'pointer', opacity: saving ? 0.6 : 1 }}
        >
          {saving ? 'Saving...' : 'Save Configuration'}
        </button>
        <button
          onClick={handleTest}
          style={{ background: 'var(--rs-white)', color: 'var(--rs-primary)', padding: '8px 16px', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-primary)', fontSize: '14px', cursor: 'pointer' }}
        >
          Test Connection
        </button>
      </div>
    </div>
  );
}