// W1 slice 4d: everyone can see settings and change their own; the owner can also set values
// for all shops, a legal entity, a shop or a counter.
import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { useAuth } from '../../auth/useAuth';
import { getApiError } from '../../api/apiError';
import SettingCard from '../../components/settings/SettingCard';
import UpiQrPanel from '../../components/payments/UpiQrPanel';
import { organizationService } from '../../services/organization/organizationService';
import { buildOwnerScopes } from '../../services/settings/settingScopes';
import { settingsService } from '../../services/settings/settingsService';
import { useShop } from '../../shop/ShopContext';
import type { EffectiveSetting, SettingDefinition, SettingScope } from '../../types/settings';

export default function SettingsPage() {
  const { user } = useAuth();
  const { currentShop, scope: shopScope } = useShop();
  const isOwner = user?.role === 'BoutiqueOwner' || user?.role === 'SuperAdmin';

  const [definitions, setDefinitions] = useState<SettingDefinition[]>([]);
  const [ownerScopes, setOwnerScopes] = useState<SettingScope[]>([]);
  const [scopeId, setScopeId] = useState('me');
  const [values, setValues] = useState<EffectiveSetting[] | null>(null);
  const [refresh, setRefresh] = useState(0); // add 1 to load the values again
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');

  const scopes: SettingScope[] = [
    { id: 'me', label: 'Only for me', level: 'User', scopeId: '', shopId: currentShop?.shopId },
    ...ownerScopes,
  ];
  const scope = scopes.find((s) => s.id === scopeId) ?? scopes[0];

  // Load the list of settings, and the places the owner can choose.
  useEffect(() => {
    const load = async () => {
      try {
        const { data } = await settingsService.getDefinitions();
        if (!Array.isArray(data)) throw new Error('Settings could not be loaded.');
        setDefinitions(data);
        if (isOwner) setOwnerScopes(buildOwnerScopes((await organizationService.getStructure()).data));
      } catch (err) {
        setError(getApiError(err).message);
      }
    };
    load();
  }, [isOwner]);

  // Load the values in use at the chosen place.
  useEffect(() => {
    let stale = false; // true when the user already chose another place
    const load = async () => {
      try {
        const { data } = await settingsService.getEffective(scope);
        if (!Array.isArray(data)) throw new Error('Settings could not be loaded.');
        if (!stale) setValues(data);
      } catch (err) {
        if (!stale) setError(getApiError(err).message);
      }
    };
    setValues(null);
    setError('');
    load();
    return () => {
      stale = true;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [scope.id, scope.shopId, refresh]);

  return (
    <div className="ui-page rms-page">
      <h1 className="ui-title">Settings</h1>
            {/* Update this line when more screens use these values. */}
      <p className="rms-muted">Values are saved. Used so far: "Brand is required for products" (Products page) and the rate names (Rates on the Variants page).</p>

      {isOwner && (
        <p className="rms-muted">
          {/* W3 slice 9 */}
          <Link to="/settings/extraction-provider">Optional outside reading provider (default off) →</Link>
        </p>
      )}
      {isOwner && (
        <div className="rms-form">
          <label>
            Change settings for
            <select
              value={scope.id}
              onChange={(e) => {
                setMessage('');
                setScopeId(e.target.value);
              }}
            >
              {scopes.map((s) => <option key={s.id} value={s.id}>{s.label}</option>)}
            </select>
          </label>
        </div>
      )}
      <p className="rms-muted">
        If a setting has many values, this order is used: only for me, counter, shop, legal entity, all shops, system default.
      </p>

      {message && <p className="rms-success" role="status">{message}</p>}
      {error && <p className="rms-error" role="alert">{error}</p>}
      {!values && !error && <p>Loading…</p>}

      {values && definitions.map((d) => {
        const current = values.find((v) => v.key === d.key);
        return current && (
          <SettingCard
            key={d.key}
            definition={d}
            current={current}
            scope={scope}
            onStart={() => setMessage('')}
            onSaved={(text) => {
              setMessage(text);
              setRefresh((n) => n + 1);
            }}
          />
        );
      })}

      {/* W5 slice 0 (W4 review 5.4): the shop's bank-issued UPI QR picture, owner only. */}
      {isOwner && shopScope && shopScope.shops.length > 0 && <UpiQrPanel shops={shopScope.shops} />}
    </div>
  );
}