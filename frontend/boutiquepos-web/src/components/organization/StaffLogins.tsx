// W6-C06 (GAP-W6-006, DEC-12): the owner switches a manager's or cashier's login off and on again and changes it
// between manager and cashier. The server checks the owner's right, refuses the owner's own login and other owners,
// and ends every earlier sign-in of the changed login (switching on again does not bring them back). A reason is
// required and kept in the audit log. Shop access (below) is not changed.
import { useCallback, useEffect, useState } from 'react';
import { getApiError } from '../../api/apiError';
import { organizationService } from '../../services/organization/organizationService';
import type { StaffAccount } from '../../types/organization';

const ROLE_LABEL: Record<StaffAccount['role'], string> = { StoreManager: 'Manager', Cashier: 'Cashier' };

export default function StaffLogins({ onChanged }: { onChanged?: () => void }) {
  const [accounts, setAccounts] = useState<StaffAccount[] | null>(null);
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState<string | null>(null);
  const [error, setError] = useState('');
  const [message, setMessage] = useState('');

  const load = useCallback(async () => {
    try {
      const result = await organizationService.getStaffAccounts();
      if (!Array.isArray(result.data)) throw new Error('Staff logins could not be loaded.');
      setAccounts(result.data);
    } catch (err) {
      setError(getApiError(err).message);
    }
  }, []);

  useEffect(() => {
    load();
  }, [load]);

  const needReason = () => {
    if (reason.trim()) return false;
    setError('Type the reason first. It is kept in the audit log.');
    return true;
  };

  const run = async (account: StaffAccount, action: () => Promise<unknown>, done: string) => {
    setError('');
    setMessage('');
    if (needReason()) return;
    setBusy(account.id);
    try {
      await action();
      setMessage(`${account.fullName}: ${done} Earlier sign-ins of this login no longer work.`);
      setReason('');
      await load();
      onChanged?.();
    } catch (err) {
      setError(getApiError(err).message);
    } finally {
      setBusy(null);
    }
  };

  return (
    <section className="rms-card rms-table-wrap">
      <h3>Staff logins</h3>
      <p className="rms-muted">
        Switch a login off when the person should not use it any more. Switching it on again needs a new sign-in.
        Nothing is deleted; their bills and shop access stay as they are.
      </p>
      <label>
        Reason for the change (kept in the audit log)
        <br />
        <input aria-label="Reason for the change" value={reason} maxLength={300} onChange={(e) => setReason(e.target.value)} />
      </label>
      {message && <p className="rms-success" role="status">{message}</p>}
      {error && <p className="rms-error" role="alert">{error}</p>}
      {!accounts && !error && <p>Loading…</p>}
      {accounts && accounts.length === 0 && <p>No manager or cashier login yet.</p>}
      {accounts && accounts.length > 0 && (
        <table className="rms-table">
          <thead>
            <tr><th>Name</th><th>Email</th><th>Role</th><th>Login</th><th>Shop access</th><th>Action</th></tr>
          </thead>
          <tbody>
            {accounts.map((a) => (
              <tr key={a.id}>
                <td>{a.fullName}</td>
                <td>{a.email}</td>
                <td>
                  <select
                    aria-label={`Role of ${a.fullName}`}
                    value={a.role}
                    disabled={busy !== null}
                    onChange={(e) => {
                      const role = e.target.value as StaffAccount['role'];
                      run(a, () => organizationService.setStaffRole(a.id, role, reason), `now ${ROLE_LABEL[role]}.`);
                    }}
                  >
                    <option value="StoreManager">Manager</option>
                    <option value="Cashier">Cashier</option>
                  </select>
                </td>
                <td>{a.isActive ? 'On' : 'Switched off'}</td>
                <td>{a.activeShopGrants}</td>
                <td>
                  <button
                    type="button"
                    className="rms-button"
                    disabled={busy !== null}
                    onClick={() =>
                      run(a, () => organizationService.setStaffActive(a.id, !a.isActive, reason), a.isActive ? 'switched off.' : 'switched on.')
                    }
                  >
                    {a.isActive ? 'Switch off' : 'Switch on'}
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}
