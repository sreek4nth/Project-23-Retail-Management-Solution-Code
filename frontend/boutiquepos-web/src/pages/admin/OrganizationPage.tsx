// W1 slice 4b: legal entities, shops, godowns and counters.
// Owner: view and add. Manager: view only (the server sends only the manager's shops).
import { useCallback, useEffect, useState } from 'react';
import { useAuth } from '../../auth/useAuth';
import { getApiError } from '../../api/apiError';
import AddOrganizationForm from '../../components/organization/AddOrganizationForm';
import { organizationService } from '../../services/organization/organizationService';
import { useShop } from '../../shop/ShopContext';
import type { LegalEntityNode, LocationNode, OrganizationKind } from '../../types/organization';

export default function OrganizationPage() {
  const { user } = useAuth();
  const { reload: reloadShopSwitcher } = useShop();
  const isOwner = user?.role === 'BoutiqueOwner' || user?.role === 'SuperAdmin';
  const canView = isOwner || user?.role === 'StoreManager';

  const [entities, setEntities] = useState<LegalEntityNode[] | null>(null);
  const [error, setError] = useState('');
  const [message, setMessage] = useState('');
  // Which form is open: the kind to add, and under which parent.
  const [adding, setAdding] = useState<{ kind: OrganizationKind; parentId: string } | null>(null);

  const load = useCallback(async () => {
    setError('');
    try {
      const { data } = await organizationService.getStructure();
      if (!Array.isArray(data)) throw new Error('The shop list could not be loaded.');
      setEntities(data);
    } catch (err) {
      setError(getApiError(err).message);
    }
  }, []);

  useEffect(() => {
    if (canView) load();
  }, [canView, load]);

  const handleSaved = (text: string) => {
    if (adding?.kind === 'shop') reloadShopSwitcher();
    setAdding(null);
    setMessage(text);
    load();
  };

  // Shows the "Add ..." button, or the form when that button was clicked. Owner only.
  const addArea = (kind: OrganizationKind, parentId: string, label: string) => {
    if (!isOwner) return null;
    if (adding?.kind === kind && adding.parentId === parentId)
      return (
        <AddOrganizationForm
          kind={kind}
          parentId={parentId}
          onSaved={handleSaved}
          onCancel={() => setAdding(null)}
        />
      );
    return (
      <button
        type="button"
        className="rms-button"
        onClick={() => {
          setMessage('');
          setAdding({ kind, parentId });
        }}
      >
        {label}
      </button>
    );
  };

  const locationList = (title: string, items: LocationNode[]) => (
    <>
      <h4>{title}</h4>
      {items.length === 0 ? (
        <p className="rms-muted">None yet</p>
      ) : (
        <ul>
          {items.map((i) => (
            <li key={i.id}>{i.code} – {i.name}</li>
          ))}
        </ul>
      )}
    </>
  );

  if (!canView) return <div className="rms-page">Only owners and managers can open this page.</div>;

  return (
    <div className="rms-page">
      <h2>Shops &amp; Counters</h2>
      {message && <p className="rms-success" role="status">{message}</p>}
      {error && (
        <p className="rms-error" role="alert">
          {error} <button type="button" className="rms-button" onClick={load}>Try again</button>
        </p>
      )}
      {!entities && !error && <p>Loading…</p>}
      {entities && addArea('entity', '', 'Add legal entity')}
      {entities?.length === 0 && (
        <p>{isOwner ? 'No legal entity yet. Add one to start.' : 'No shop assigned to you. Ask the owner for access.'}</p>
      )}

      {entities?.map((entity) => (
        <section key={entity.id} className="rms-card">
          <h3>{entity.name}</h3>
          <p className="rms-muted">GSTIN: {entity.gstin ?? 'not entered'}</p>

          {entity.shops.map((shop) => (
            <div key={shop.id} className="rms-shop-block">
              <h3>{shop.code} – {shop.name}</h3>
              <div className="rms-columns">
                <div>
                  {locationList('Godowns', shop.godowns)}
                  {addArea('godown', shop.id, 'Add godown')}
                </div>
                <div>
                  {locationList('Counters', shop.counters)}
                  {addArea('counter', shop.id, 'Add counter')}
                </div>
              </div>
            </div>
          ))}

          {entity.shops.length === 0 && <p>No shop yet.</p>}
          {addArea('shop', entity.id, 'Add shop')}
        </section>
      ))}
    </div>
  );
}