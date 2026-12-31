// W1 slice 4c: the owner gives and removes shop access for managers and cashiers.
import { useCallback, useEffect, useState } from 'react';
import { useAuth } from '../../auth/useAuth';
import { getApiError } from '../../api/apiError';
import GrantAccessForm, { CAPABILITY_LABEL } from '../../components/organization/GrantAccessForm';
import StaffLogins from '../../components/organization/StaffLogins';
import { organizationService } from '../../services/organization/organizationService';
import { useShop } from '../../shop/ShopContext';
import type { ShopGrant, StaffMember } from '../../types/organization';

export default function StaffAccessPage() {
  const { user } = useAuth();
  const { scope } = useShop();
  const isOwner = user?.role === 'BoutiqueOwner' || user?.role === 'SuperAdmin';
  const shops = scope?.shops ?? [];

  const [staff, setStaff] = useState<StaffMember[]>([]);
  const [grants, setGrants] = useState<ShopGrant[] | null>(null);
  const [error, setError] = useState('');
  const [message, setMessage] = useState('');

  const load = useCallback(async () => {
    setError('');
    try {
      const [staffResult, grantsResult] = await Promise.all([
        organizationService.getStaff(),
        organizationService.getGrants(),
      ]);
      if (!Array.isArray(staffResult.data) || !Array.isArray(grantsResult.data))
        throw new Error('Staff access could not be loaded.');
      setStaff(staffResult.data);
      setGrants(grantsResult.data);
    } catch (err) {
      setError(getApiError(err).message);
    }
  }, []);

  useEffect(() => {
    if (isOwner) load();
  }, [isOwner, load]);

  // Inactive staff and shops are not in the lists, but their old access can still be removed.
  const staffName = (id: string) => staff.find((s) => s.id === id)?.fullName ?? 'Inactive staff';
  const shopName = (id: string) => {
    const shop = shops.find((s) => s.shopId === id);
    return shop ? `${shop.code} – ${shop.name}` : 'Inactive shop';
  };

  const handleRemove = async (grant: ShopGrant) => {
    const what = `"${CAPABILITY_LABEL[grant.capability]}" in ${shopName(grant.shopId)}`;
    if (!confirm(`Remove ${what} from ${staffName(grant.userId)}?`)) return;
    setMessage('');
    try {
      await organizationService.revokeAccess(grant.id);
      setMessage('Access removed.');
      await load();
    } catch (err) {
      setError(getApiError(err).message);
    }
  };

  if (!isOwner) return <div className="rms-page">Only the owner can open this page.</div>;

  return (
    <div className="ui-page rms-page">
      <h1 className="ui-title">Staff Access</h1>
      <p className="ui-sub">Choose which shops each manager or cashier can see. Owners always see all shops.</p>
      {/* GAP-W1-021: remove this line when transactions check shop permissions. */}
      <p className="rms-muted">
        Any permission lets the person see that shop. Selling, refunds and stock changes are checked for each shop.
      </p>
      {message && <p className="rms-success" role="status">{message}</p>}
      {error && (
        <p className="rms-error" role="alert">
          {error} <button type="button" className="rms-button" onClick={load}>Try again</button>
        </p>
      )}
      {(!grants || !scope) && !error && <p>Loading…</p>}

      {/* W6-C06: switch staff logins off / on and change their role (a switched-on login gives back its shop access). */}
      <StaffLogins onChanged={load} />

      {grants && scope && (
        <>
          {/* A new try clears the old success message. */}
          <section className="rms-card" onSubmit={() => setMessage('')}>
            <h3>Give access</h3>
            {staff.length === 0 && <p>No active manager or cashier found.</p>}
            {shops.length === 0 && <p>No shop yet. Add a shop first in Shops &amp; Counters.</p>}
            {staff.length > 0 && shops.length > 0 && (
              <GrantAccessForm
                staff={staff}
                shops={shops}
                onSaved={() => {
                  setMessage('Access given.');
                  load();
                }}
              />
            )}
          </section>

          <section className="rms-card rms-table-wrap">
            <h3>Current access</h3>
            {grants.length === 0 ? (
              <p>No staff access given yet.</p>
            ) : (
              <table className="rms-table">
                <thead>
                  <tr><th>Staff</th><th>Shop</th><th>Permission</th><th>Expires</th><th>Action</th></tr>
                </thead>
                <tbody>
                  {grants.map((g) => (
                    <tr key={g.id}>
                      <td>{staffName(g.userId)}</td>
                      <td>{shopName(g.shopId)}</td>
                      <td>{CAPABILITY_LABEL[g.capability]}</td>
                      <td>{g.expiresAt ? new Date(g.expiresAt).toLocaleDateString('en-IN') : 'No expiry'}</td>
                      <td>
                        <button type="button" className="rms-button" onClick={() => handleRemove(g)}>Remove</button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </section>
        </>
      )}
    </div>
  );
}