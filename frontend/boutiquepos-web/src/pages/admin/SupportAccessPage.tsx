// W1 slice 8b (ADM-20/OPS-21/OPS-22): time-limited support access, Owner only.
// A support account can log in and use the system only while support access is open.
import { useCallback, useEffect, useState } from 'react';
import { getApiError } from '../../api/apiError';
import { roleLabel } from '../../services/roleLabel';
import { supportAccessService } from '../../services/organization/supportAccessService';
import type { SupportAccessData, SupportAccount } from '../../types/supportAccess';

const HOURS = [1, 4, 8, 24, 72];
const when = (iso: string) => new Date(iso).toLocaleString();

export default function SupportAccessPage() {
  const [data, setData] = useState<SupportAccessData | null>(null);
  const [error, setError] = useState('');
  const [message, setMessage] = useState('');
  const [busy, setBusy] = useState(false);
  const [opening, setOpening] = useState<SupportAccount | null>(null);
  const [hours, setHours] = useState(4);
  const [reason, setReason] = useState('');

  const load = useCallback(async () => {
    try {
      setData((await supportAccessService.get()).data);
    } catch (err) {
      setError(getApiError(err).message);
    }
  }, []);

  useEffect(() => {
    load();
  }, [load]);

  const run = async (call: () => Promise<unknown>, done: string) => {
    setBusy(true);
    setError('');
    setMessage('');
    try {
      await call();
      setMessage(done);
      setOpening(null);
      setReason('');
      await load();
    } catch (err) {
      setError(getApiError(err).message);
    } finally {
      setBusy(false);
    }
  };

  const openGrant = (e: React.FormEvent) => {
    e.preventDefault();
    if (!opening) return;
    run(() => supportAccessService.open(opening.userId, hours, reason), `Support access opened for ${opening.fullName}.`);
  };

  const supportAccounts = data?.accounts.filter((a) => a.isSupportAccount) ?? [];
  const others = data?.accounts.filter((a) => !a.isSupportAccount && a.role !== 'BoutiqueOwner' && a.role !== 'SuperAdmin') ?? [];

  return (
    <div className="ui-page rms-legacy">
      <h1 className="ui-title">Support access</h1>
      <p className="rms-muted">
        A support account can log in only while you give it support access, for 1 to 72 hours with a reason.
        You can stop it at any time; it then stops working at once. Everything is written to the Audit Log.
      </p>

      {error && <p className="rms-error" role="alert">{error}</p>}
      {message && <p className="rms-success" role="status">{message}</p>}
      {data === null && !error && <p>Loading...</p>}

      {data && (
        <>
          <section className="rms-card">
            <h3>Support accounts</h3>
            {supportAccounts.length === 0 ? (
              <p className="rms-muted">No support accounts. Mark a staff account below.</p>
            ) : (
              <div className="rms-table-wrap">
                <table className="rms-table">
                  <thead>
                    <tr><th>Name</th><th>Email</th><th>Access</th><th>Actions</th></tr>
                  </thead>
                  <tbody>
                    {supportAccounts.map((a) => {
                      const open = data.grants.find((g) => g.userId === a.userId && g.status === 'Open');
                      return (
                        <tr key={a.userId}>
                          <td>{a.fullName}{!a.isActive && <span className="rms-muted"> (inactive)</span>}</td>
                          <td>{a.email}</td>
                          <td>{open ? <strong>Open until {when(open.endsAt)}</strong> : 'Closed'}</td>
                          <td style={{ whiteSpace: 'nowrap' }}>
                            {open ? (
                              <button type="button" className="rms-button" disabled={busy}
                                onClick={() => run(() => supportAccessService.stop(open.id), `Support access stopped for ${a.fullName}.`)}>
                                Stop access
                              </button>
                            ) : (
                              <>
                                <button type="button" className="rms-button rms-button-primary" disabled={busy || !a.isActive}
                                  onClick={() => { setOpening(a); setError(''); setMessage(''); }}>
                                  Give access
                                </button>{' '}
                                <button type="button" className="rms-button" disabled={busy}
                                  onClick={() => run(() => supportAccessService.setSupportAccount(a.userId, false), `${a.fullName} is a normal staff account again.`)}>
                                  Unmark
                                </button>
                              </>
                            )}
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            )}

            {opening && (
              <form className="rms-form" onSubmit={openGrant} style={{ marginTop: '12px' }} aria-label="Give support access">
                <strong>Give support access to {opening.fullName}</strong>
                <label>
                  For
                  <select value={hours} onChange={(e) => setHours(Number(e.target.value))}>
                    {HOURS.map((h) => <option key={h} value={h}>{h} hour{h > 1 ? 's' : ''}</option>)}
                  </select>
                </label>
                <label>
                  Reason
                  <input value={reason} onChange={(e) => setReason(e.target.value)} maxLength={300} minLength={5} required
                    placeholder="e.g. Set up the receipt printer" />
                </label>
                <button type="submit" className="rms-button rms-button-primary" disabled={busy}>Open access</button>
                <button type="button" className="rms-button" disabled={busy} onClick={() => setOpening(null)}>Cancel</button>
              </form>
            )}
          </section>

          <section className="rms-card">
            <h3>Mark a staff account as a support account</h3>
            <p className="rms-muted">It will stop working until you give it support access. Owner accounts cannot be marked.</p>
            {others.length === 0 ? (
              <p className="rms-muted">No other staff accounts.</p>
            ) : (
              <div className="rms-table-wrap">
                <table className="rms-table">
                  <thead><tr><th>Name</th><th>Email</th><th>Role</th><th></th></tr></thead>
                  <tbody>
                    {others.map((a) => (
                      <tr key={a.userId}>
                        <td>{a.fullName}</td>
                        <td>{a.email}</td>
                        <td>{roleLabel(a.role)}</td>
                        <td>
                          <button type="button" className="rms-button" disabled={busy}
                            onClick={() => {
                              if (window.confirm(`Mark ${a.fullName} as a support account? It will not be able to log in without support access.`))
                                run(() => supportAccessService.setSupportAccount(a.userId, true), `${a.fullName} is now a support account.`);
                            }}>
                            Mark as support
                          </button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </section>

          <section className="rms-card">
            <h3>History</h3>
            {data.grants.length === 0 ? (
              <p className="rms-muted">No support access given yet.</p>
            ) : (
              <div className="rms-table-wrap">
                <table className="rms-table">
                  <thead><tr><th>Account</th><th>Reason</th><th>From</th><th>Until</th><th>Status</th><th>Given by</th></tr></thead>
                  <tbody>
                    {data.grants.map((g) => (
                      <tr key={g.id}>
                        <td>{g.userName}</td>
                        <td>{g.reason}</td>
                        <td>{when(g.startsAt)}</td>
                        <td>{when(g.revokedAt ?? g.endsAt)}</td>
                        <td>{g.status}</td>
                        <td>{g.grantedByName}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </section>
        </>
      )}
    </div>
  );
}
