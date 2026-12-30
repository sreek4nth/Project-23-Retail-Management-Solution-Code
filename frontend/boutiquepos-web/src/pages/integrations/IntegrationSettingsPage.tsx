// src/pages/integrations/IntegrationSettingsPage.tsx
// Phase 10 — Provider directory: Shopify, WooCommerce, Razorpay, WhatsApp.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.

import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { integrationProviderService } from '../../services/integrations/integrationProviderService';
import type { IntegrationProvider } from '../../types/integrations';

const PROVIDERS: Array<{ type: IntegrationProvider['providerType']; label: string; icon: string }> = [
  { type: 'Shopify', label: 'Shopify', icon: 'SH' },
  { type: 'WooCommerce', label: 'WooCommerce', icon: 'WC' },
  { type: 'Razorpay', label: 'Razorpay', icon: 'RP' },
  { type: 'WhatsApp', label: 'WhatsApp', icon: 'WA' },
];

export default function IntegrationSettingsPage() {
  const [providers, setProviders] = useState<IntegrationProvider[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    load();
  }, []);

  const load = async () => {
    try {
      setLoading(true);
      const data = await integrationProviderService.getAll();
      setProviders(data);
    } catch (err: any) {
      setError(err?.response?.data?.message || 'Failed to load integrations.');
    } finally {
      setLoading(false);
    }
  };

  const configuredFor = (type: string) => providers.find((p) => p.providerType === type);

  return (
    <div className="ui-page rms-legacy">
      <h1 className="ui-title">Integrations</h1>
      <p className="ui-sub">
        Connect Shopify, WooCommerce, Razorpay, and WhatsApp as external channels. Retail Management Solution
        remains the system of record — these connections sync data out, not the other way around.
      </p>

      {loading && <p style={{ color: 'var(--rs-neutral-600)' }}>Loading...</p>}
      {error && <p style={{ color: 'var(--rs-danger)' }}>{error}</p>}

      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(260px, 1fr))', gap: '16px' }}>
        {PROVIDERS.map((p) => {
          const configured = configuredFor(p.type);
          return (
            <div
              key={p.type}
              style={{
                border: '1px solid var(--rs-neutral-300)',
                borderRadius: 'var(--rs-radius)',
                padding: '16px',
                background: 'var(--rs-white)',
              }}
            >
              <div aria-hidden="true" style={{ display: 'inline-grid', placeItems: 'center', width: '36px', height: '36px', marginBottom: '8px', borderRadius: '8px', background: 'var(--rs-primary-light, #e6f0f1)', color: 'var(--rs-primary)', fontSize: '13px', fontWeight: 700 }}>{p.icon}</div>
              <h3 style={{ fontSize: '16px', fontWeight: 600, marginBottom: '4px', color: 'var(--rs-neutral-900)' }}>{p.label}</h3>

              {configured ? (
                <>
                  <span
                    style={{
                      display: 'inline-block',
                      fontSize: '12px',
                      padding: '2px 8px',
                      borderRadius: '999px',
                      background: configured.isEnabled ? 'var(--rs-success-bg)' : 'var(--rs-neutral-100)',
                      color: configured.isEnabled ? 'var(--rs-success)' : 'var(--rs-neutral-600)',
                      marginBottom: '8px',
                    }}
                  >
                    {configured.isEnabled ? 'Enabled' : 'Disabled'}
                  </span>
                  <div>
                    <Link
                      to={`/integrations/${configured.integrationProviderId}/configure?type=${p.type}`}
                      style={{ fontSize: '13px', color: 'var(--rs-primary)', marginRight: '12px' }}
                    >
                      Manage
                    </Link>
                    <Link
                      to={`/integrations/${configured.integrationProviderId}/mappings`}
                      style={{ fontSize: '13px', color: 'var(--rs-primary)' }}
                    >
                      Product Mapping
                    </Link>
                  </div>
                </>
              ) : (
                <Link to={`/integrations/new?type=${p.type}`} style={{ fontSize: '13px', color: 'var(--rs-primary)' }}>
                  + Connect {p.label}
                </Link>
              )}
            </div>
          );
        })}
      </div>
    </div>
  );
}