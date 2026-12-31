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
  // W6 F-84: the legal entity whose name / GSTIN is being edited (owner).
  const [editing, setEditing] = useState<{ id: string; name: string; gstin: string } | null>(null);
  const [editError, setEditError] = useState('');
  const [saving, setSaving] = useState(false);

  const saveEntity = async () => {
    if (!editing) return;
    setSaving(true);
    setEditError('');
    try {
      await organizationService.updateEntity(editing.id, editing.name, editing.gstin);
      setEditing(null);
      setMessage('Business details saved. New bills of its shops use them; bills already made keep their details.');
      load();
    } catch (err) {
      setEditError(getApiError(err).message);
    } finally {
      setSaving(false);
    }
  };

  const entityDetails = (entity: LegalEntityNode) => {
    if (editing?.id === entity.id)
      return (
        <div className="rms-form" aria-label="Edit business details">
          <label>
            Business name (printed on bills)
            <input value={editing.name} maxLength={150} onChange={(e) => setEditing({ ...editing, name: e.target.value })} />
          </label>
          <label>
            GSTIN
            <input value={editing.gstin} maxLength={15} onChange={(e) => setEditing({ ...editing, gstin: e.target.value.toUpperCase() })} />
          </label>
          <p className="rms-muted">
            New bills of this business&apos;s shops will show these details. Bills already made keep their saved details.
            The main business&apos;s bills use the GST settings page.
          </p>
          {editError && <p className="rms-error" role="alert">{editError}</p>}
          <button type="button" className="rms-button" disabled={saving || !editing.name.trim()} onClick={saveEntity}>Save</button>
          <button type="button" className="rms-button" disabled={saving} onClick={() => setEditing(null)}>Cancel</button>
        </div>
      );
    return (
      <>
        <p className="rms-muted">GSTIN: {entity.gstin ?? 'not entered'}</p>
        {isOwner && (
          <button
            type="button"
            className="rms-button"
            onClick={() => {
              setMessage('');
              setEditError('');
              setEditing({ id: entity.id, name: entity.name, gstin: entity.gstin ?? '' });
            }}
          >
            Edit name / GSTIN
          </button>
        )}
      </>
    );
  };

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
    <div className="ui-page rms-page">
      <h1 className="ui-title">Shops &amp; Counters</h1>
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
          {entityDetails(entity)}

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