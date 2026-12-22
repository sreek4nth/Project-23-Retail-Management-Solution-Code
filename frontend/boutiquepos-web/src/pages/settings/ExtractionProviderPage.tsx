// W3 slice 9 (DOC-07..11, DOC-16, DOC-17; check W3-06): the OPTIONAL outside reading provider (for example
// an AI service). Owner only. Default OFF. Only adapters installed and allowed on the server can be chosen;
// switching on needs a passed connection test and monthly call and cost limits. PDF text, OCR and manual
// entry work without it. A test double gives simulated results only.
import { useCallback, useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { extractionProviderService } from '../../services/purchasing/extractionProviderService';
import type { ProviderOverview, ProviderSettings } from '../../types/extractionProvider';

const money = (n: number) => `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;

export default function ExtractionProviderPage() {
  const [overview, setOverview] = useState<ProviderOverview | null>(null);
  const [form, setForm] = useState<ProviderSettings | null>(null);
  const [error, setError] = useState('');
  const [message, setMessage] = useState('');
  const [busy, setBusy] = useState(false);

  const load = useCallback(() => {
    extractionProviderService.overview()
      .then(o => { setOverview(o); setForm(o.settings); })
      .catch(err => setError(err?.response?.status === 403 ? 'Only the owner can see these settings.' : 'The settings could not be loaded.'));
  }, []);
  useEffect(load, [load]);

  const run = async (work: () => Promise<unknown>, done: string, fallback: string) => {
    setError(''); setMessage(''); setBusy(true);
    try { await work(); setMessage(done); load(); }
    catch (err: any) { setError(err?.response?.data?.error ?? fallback); }
    finally { setBusy(false); }
  };

  if (!overview || !form) return <div style={{ padding: '32px' }}>{error || 'Loading…'}</div>;
  const s = overview.settings;
  const adapter = overview.adapters.find(a => a.code === form.adapterCode);
  const set = (patch: Partial<ProviderSettings>) => setForm({ ...form, ...patch });
  const input: React.CSSProperties = { width: '100%', padding: '6px 8px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', fontSize: '13px', boxSizing: 'border-box' };
  const box: React.CSSProperties = { background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '16px', marginBottom: '16px' };
  const field = (label: string, el: React.ReactNode) => <label style={{ display: 'block', fontSize: '12px', fontWeight: 500 }}>{label}{el}</label>;
  const n = (v: string) => (v.trim() === '' ? 0 : Number(v));

  return (
    <div style={{ padding: '32px', maxWidth: '900px' }}>
      <p><Link to="/settings">← Settings</Link></p>
      <h2 style={{ fontSize: '22px', fontWeight: 600, margin: '0 0 4px 0' }}>Optional outside reading provider</h2>
      <p data-testid="provider-state" style={{ fontSize: '14px', margin: '0 0 8px 0' }}>
        Status: <strong style={{ color: s.isEnabled ? 'var(--rs-success)' : 'var(--rs-neutral-700)' }}>{s.isEnabled ? 'ON' : 'OFF'}</strong>
        {' · '}Connection test: {s.connectionTestPassed ? 'passed' : 'not passed'}
      </p>
      <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '0 0 16px 0' }} data-testid="provider-note">{overview.note}</p>
      {error && <div role="alert" style={{ ...box, borderColor: 'var(--rs-danger)', color: 'var(--rs-danger)' }}>{error}</div>}
      {message && <div role="status" style={{ ...box, borderColor: 'var(--rs-success)' }}>{message}</div>}

      <div style={box}>
        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '10px' }}>
          {field('Adapter', (
            <select aria-label="Adapter" value={form.adapterCode ?? ''} style={input} disabled={overview.adapters.length === 0}
                    onChange={e => { const a = overview.adapters.find(x => x.code === e.target.value); set({ adapterCode: e.target.value || null, model: a?.models[0] ?? null }); }}>
              <option value="">None</option>
              {overview.adapters.map(a => (
                <option key={a.code} value={a.code} disabled={!a.allowedByServer}>
                  {a.displayName}{a.isTestDouble ? ' – TEST DOUBLE (simulated)' : ''}{a.allowedByServer ? '' : ' – not allowed on this server'}
                </option>
              ))}
            </select>
          ))}
          {field('Model', (
            <select aria-label="Model" value={form.model ?? ''} style={input} disabled={!adapter} onChange={e => set({ model: e.target.value })}>
              {(adapter?.models ?? []).map(m => <option key={m} value={m}>{m}</option>)}
            </select>
          ))}
          {field('Credential reference (env:NAME of a server secret – never the key itself)', (
            <input aria-label="Credential reference" maxLength={80} placeholder="env:P23_PROVIDER_KEY" value={form.credentialReference ?? ''} style={input}
                   onChange={e => set({ credentialReference: e.target.value })} />
          ))}
          {field('Time limit (seconds, 5–120)', <input aria-label="Time limit" type="number" value={form.timeoutSeconds} style={input} onChange={e => set({ timeoutSeconds: n(e.target.value) })} />)}
          {field('Largest file (MB)', <input aria-label="Largest file" type="number" value={form.maxFileMb} style={input} onChange={e => set({ maxFileMb: n(e.target.value) })} />)}
          {field('Most pages', <input aria-label="Most pages" type="number" value={form.maxPages} style={input} onChange={e => set({ maxPages: n(e.target.value) })} />)}
          {field('Monthly call limit', <input aria-label="Monthly call limit" type="number" value={form.monthlyCallLimit} style={input} onChange={e => set({ monthlyCallLimit: n(e.target.value) })} />)}
          {field('Monthly cost limit (₹, estimated)', <input aria-label="Monthly cost limit" type="number" step="0.01" value={form.monthlyCostLimit} style={input} onChange={e => set({ monthlyCostLimit: n(e.target.value) })} />)}
          {field('Estimated cost per document (₹, the estimate basis)', <input aria-label="Estimated cost per document" type="number" step="0.01" value={form.estimatedCostPerCall} style={input} onChange={e => set({ estimatedCostPerCall: n(e.target.value) })} />)}
        </div>
        <p style={{ fontSize: '11px', color: 'var(--rs-neutral-600)' }}>
          Changing the adapter, model or credential reference switches the provider off until a new connection test passes.
        </p>
        <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
          <button type="button" className="rms-button" disabled={busy}
                  onClick={() => run(() => extractionProviderService.save({
                    expectedVersion: s.version, adapterCode: form.adapterCode || null, model: form.model || null, credentialReference: form.credentialReference || null,
                    timeoutSeconds: form.timeoutSeconds, maxFileMb: form.maxFileMb, maxPages: form.maxPages, monthlyCallLimit: form.monthlyCallLimit,
                    monthlyCostLimit: form.monthlyCostLimit, estimatedCostPerCall: form.estimatedCostPerCall, allowedSupplierIds: form.allowedSupplierIds,
                  }), 'Saved.', 'The settings could not be saved.')}>Save settings</button>
          <button type="button" className="rms-button" disabled={busy || !s.adapterCode}
                  onClick={() => run(() => extractionProviderService.probe(), 'Connection test passed (no business data was sent).', 'The connection test failed.')}>Test connection</button>
          {s.isEnabled
            ? <button type="button" className="rms-button" disabled={busy} onClick={() => run(() => extractionProviderService.setEnabled(false), 'Switched off.', 'Could not switch off.')}>Switch off</button>
            : <button type="button" className="rms-button" disabled={busy || !s.connectionTestPassed}
                      onClick={() => run(() => extractionProviderService.setEnabled(true), 'Switched on.', 'Could not switch on.')}>Switch on</button>}
        </div>
      </div>

      <div style={box}>
        <p style={{ fontWeight: 600, margin: '0 0 8px 0' }} data-testid="provider-month">
          This month: {overview.callsThisMonth} call(s), estimated {money(overview.estimatedCostThisMonth)}
          {s.monthlyCallLimit > 0 ? ` (limits: ${s.monthlyCallLimit} calls, ${money(s.monthlyCostLimit)})` : ''}
        </p>
        {overview.recentUsage.length === 0 ? <p style={{ fontSize: '13px' }}>No calls yet.</p> : (
          <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '12px' }} data-testid="provider-usage">
            <thead><tr>{['When', 'Kind', 'Result', 'Adapter / model', 'Time', 'Units in / out', 'Est. cost', 'Note'].map(h => <th key={h} style={{ textAlign: 'left', padding: '4px' }}>{h}</th>)}</tr></thead>
            <tbody>
              {overview.recentUsage.map((u, i) => (
                <tr key={i}>
                  <td style={{ padding: '4px' }}>{new Date(u.occurredAt).toLocaleString('en-IN')}</td>
                  <td style={{ padding: '4px' }}>{u.kind}</td>
                  <td style={{ padding: '4px' }}>{u.outcome}</td>
                  <td style={{ padding: '4px' }}>{u.adapterCode}{u.model ? ` / ${u.model}` : ''}{u.isTestDouble ? ' (test double)' : ''}</td>
                  <td style={{ padding: '4px' }}>{u.durationMs} ms</td>
                  <td style={{ padding: '4px' }}>{u.inputUnits} / {u.outputUnits}</td>
                  <td style={{ padding: '4px' }}>{money(u.estimatedCost)}</td>
                  <td style={{ padding: '4px' }}>{u.error ?? ''}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </div>
  );
}
