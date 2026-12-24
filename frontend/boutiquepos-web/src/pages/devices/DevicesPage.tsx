// W5.1-2a (W5.1-02; HW-02, HW-03, HW-07, HW-08; NR-21, NR-22): scanner and printer profiles of the counters.
// Owner: every profile, including whole-business ones; manager: the shops they may manage (the server decides).
// Each save is a new version; a save made on an older version is refused. "Record test" keeps the tester's own
// report (Passed / Failed + note); it does not qualify a device - physical qualification needs the actual device.
import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { getApiError } from '../../api/apiError';
import { useAuth } from '../../auth/useAuth';
import { useShop } from '../../shop/ShopContext';
import { devicesService, type DeviceKind, type DeviceProfile, type SaveDeviceProfile } from '../../services/devices/devicesService';

const empty = (kind: DeviceKind): SaveDeviceProfile => ({
  kind, alias: '', model: '', connection: kind === 'Scanner' ? 'USB keyboard mode' : 'USB', driverNotes: '', browserOs: '',
  shopId: null, counterId: null, scannerPrefix: '', scannerSuffix: '', scannerTerminator: 'Enter', duplicateWindowMs: 0,
  paperLayout: '', isActive: true,
});

const fromProfile = (d: DeviceProfile): SaveDeviceProfile => ({
  id: d.id, expectedVersion: d.version, kind: d.kind, alias: d.alias, model: d.model, connection: d.connection,
  driverNotes: d.driverNotes ?? '', browserOs: d.browserOs ?? '', shopId: d.shopId ?? null, counterId: d.counterId ?? null,
  scannerPrefix: d.scannerPrefix ?? '', scannerSuffix: d.scannerSuffix ?? '', scannerTerminator: d.scannerTerminator,
  duplicateWindowMs: d.duplicateWindowMs, paperLayout: d.paperLayout ?? '', isActive: d.isActive,
});

const cell: React.CSSProperties = { padding: '4px 6px', borderBottom: '1px solid var(--rs-neutral-200, #e5e7eb)', fontSize: '12px', verticalAlign: 'top' };

export default function DevicesPage() {
  const { user } = useAuth();
  const isOwner = user?.role === 'BoutiqueOwner' || user?.role === 'SuperAdmin';
  const { scope } = useShop();
  const shops = scope?.shops ?? [];
  const [items, setItems] = useState<DeviceProfile[]>([]);
  const [error, setError] = useState<string | null>(null);
  const [form, setForm] = useState<SaveDeviceProfile | null>(null);
  const [formError, setFormError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [testing, setTesting] = useState<{ id: string; outcome: 'Passed' | 'Failed'; note: string } | null>(null);

  const load = async () => {
    try { setItems((await devicesService.list()).data); setError(null); }
    catch (err) { setError(getApiError(err, 'Could not load the device profiles.').message); }
  };
  useEffect(() => { void load(); }, []);

  const set = (patch: Partial<SaveDeviceProfile>) => setForm((f) => (f ? { ...f, ...patch } : f));
  const counters = shops.find((s) => s.shopId === form?.shopId)?.counters ?? [];

  const save = async () => {
    if (!form) return;
    setSaving(true); setFormError(null);
    try {
      await devicesService.save(form);
      setForm(null);
      await load();
    } catch (err) {
      setFormError(getApiError(err, 'The profile was not saved.').message);
    } finally {
      setSaving(false);
    }
  };

  const recordTest = async () => {
    if (!testing) return;
    try {
      await devicesService.recordTest(testing.id, testing.outcome, testing.note.trim() || undefined);
      setTesting(null);
      await load();
    } catch (err) {
      setError(getApiError(err, 'The test result was not recorded.').message);
    }
  };

  return (
    <div style={{ padding: '24px', maxWidth: '1200px' }}>
      <h1 style={{ margin: '0 0 4px' }}>Scanners &amp; printers</h1>
      <p style={{ margin: '0 0 12px', color: 'var(--rs-neutral-600)', fontSize: '13px' }}>
        The scanner and printer set up for each counter. A counter uses its own profile first, then its shop's, then the
        whole business's. Without a profile the counter works as before. A recorded test is the tester's report; the real
        device check is done at the shop with the actual device. <Link to="/devices/scanner-test">Scanner test</Link> ·{' '}
        <Link to="/print/test">Test print</Link> (paper width and dot-matrix text: Settings, "print.receipt_width").
      </p>
      {error && <p role="alert" style={{ color: 'var(--rs-danger)', fontSize: '13px' }}>{error}</p>}
      <div style={{ display: 'flex', gap: '8px', marginBottom: '10px' }}>
        <button type="button" onClick={() => { setForm(empty('Scanner')); setFormError(null); }}>Add scanner</button>
        <button type="button" onClick={() => { setForm(empty('Printer')); setFormError(null); }}>Add printer</button>
      </div>

      {form && (
        <section aria-label="Device profile" data-testid="device-form" style={{ border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '12px', marginBottom: '12px', background: 'var(--rs-white)' }}>
          <h2 style={{ fontSize: '15px', margin: '0 0 8px' }}>{form.id ? `Change ${form.kind.toLowerCase()} (version ${form.expectedVersion} → ${(form.expectedVersion ?? 0) + 1})` : `New ${form.kind.toLowerCase()}`}</h2>
          <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(220px, 1fr))', gap: '8px', fontSize: '13px' }}>
            <label>Name<br /><input aria-label="Name" value={form.alias} maxLength={80} onChange={(e) => set({ alias: e.target.value })} /></label>
            <label>Model<br /><input aria-label="Model" value={form.model} maxLength={120} onChange={(e) => set({ model: e.target.value })} /></label>
            <label>Connection<br /><input aria-label="Connection" value={form.connection} maxLength={60} onChange={(e) => set({ connection: e.target.value })} /></label>
            <label>Browser / OS<br /><input aria-label="Browser / OS" value={form.browserOs} maxLength={120} onChange={(e) => set({ browserOs: e.target.value })} /></label>
            <label>Shop<br />
              <select aria-label="Shop" value={form.shopId ?? ''} onChange={(e) => set({ shopId: e.target.value || null, counterId: null })}>
                {isOwner && <option value="">Whole business</option>}
                {!isOwner && <option value="">Choose a shop</option>}
                {shops.map((s) => <option key={s.shopId} value={s.shopId}>{s.name}</option>)}
              </select>
            </label>
            <label>Counter<br />
              <select aria-label="Counter" value={form.counterId ?? ''} disabled={!form.shopId} onChange={(e) => set({ counterId: e.target.value || null })}>
                <option value="">Every counter of the shop</option>
                {counters.map((c) => <option key={c.counterId} value={c.counterId}>{c.name}</option>)}
              </select>
            </label>
            {form.kind === 'Scanner' ? (
              <>
                <label>Prefix to remove<br /><input aria-label="Prefix" value={form.scannerPrefix} maxLength={10} onChange={(e) => set({ scannerPrefix: e.target.value })} /></label>
                <label>Suffix to remove<br /><input aria-label="Suffix" value={form.scannerSuffix} maxLength={10} onChange={(e) => set({ scannerSuffix: e.target.value })} /></label>
                <label>End key<br />
                  <select aria-label="End key" value={form.scannerTerminator} onChange={(e) => set({ scannerTerminator: e.target.value as 'Enter' | 'Tab' })}>
                    <option value="Enter">Enter</option><option value="Tab">Tab</option>
                  </select>
                </label>
                <label>Ignore a repeat read within (ms, 0 = never)<br />
                  <input aria-label="Repeat window" type="number" min={0} max={1000} value={form.duplicateWindowMs} onChange={(e) => set({ duplicateWindowMs: Number(e.target.value) })} />
                </label>
              </>
            ) : (
              <label>Paper layout<br /><input aria-label="Paper layout" value={form.paperLayout} maxLength={60} placeholder="e.g. continuous 9.5 in, text-80" onChange={(e) => set({ paperLayout: e.target.value })} /></label>
            )}
            <label style={{ gridColumn: '1 / -1' }}>Driver / setup notes<br />
              <textarea aria-label="Driver notes" value={form.driverNotes} maxLength={500} rows={2} style={{ width: '100%' }} onChange={(e) => set({ driverNotes: e.target.value })} />
            </label>
            <label><input type="checkbox" checked={form.isActive} onChange={(e) => set({ isActive: e.target.checked })} /> In use</label>
          </div>
          {formError && <p role="alert" style={{ color: 'var(--rs-danger)', fontSize: '12px' }}>{formError}</p>}
          <div style={{ display: 'flex', gap: '8px', marginTop: '8px' }}>
            <button type="button" data-testid="device-save" disabled={saving} onClick={() => void save()}>{saving ? 'Saving…' : 'Save'}</button>
            <button type="button" onClick={() => setForm(null)}>Cancel</button>
          </div>
        </section>
      )}

      {testing && (
        <section aria-label="Record test" data-testid="device-test-form" style={{ border: '1px solid var(--rs-neutral-300)', padding: '10px', marginBottom: '12px', fontSize: '13px' }}>
          <strong>Record a test (your report of a test done on the device)</strong>{' '}
          <select aria-label="Outcome" value={testing.outcome} onChange={(e) => setTesting({ ...testing, outcome: e.target.value as 'Passed' | 'Failed' })}>
            <option value="Passed">Passed</option><option value="Failed">Failed</option>
          </select>{' '}
          <input aria-label="Test note" placeholder={testing.outcome === 'Failed' ? 'What failed (required)' : 'What was tested'} value={testing.note} maxLength={300} onChange={(e) => setTesting({ ...testing, note: e.target.value })} style={{ minWidth: '320px' }} />{' '}
          <button type="button" onClick={() => void recordTest()}>Record</button> <button type="button" onClick={() => setTesting(null)}>Cancel</button>
        </section>
      )}

      <table data-testid="device-list" style={{ width: '100%', borderCollapse: 'collapse' }}>
        <thead>
          <tr>{['Kind', 'Name / model', 'Where', 'Settings', 'Version', 'Last test', ''].map((h) => <th key={h} style={{ ...cell, textAlign: 'left', fontWeight: 600 }}>{h}</th>)}</tr>
        </thead>
        <tbody>
          {items.length === 0 && <tr><td style={cell} colSpan={7}>No device profiles yet. Counters work as before.</td></tr>}
          {items.map((d) => (
            <tr key={d.id} style={{ opacity: d.isActive ? 1 : 0.55 }}>
              <td style={cell}>{d.kind}{d.isActive ? '' : ' (not in use)'}</td>
              <td style={cell}><strong>{d.alias}</strong><br />{d.model} · {d.connection}{d.browserOs ? ` · ${d.browserOs}` : ''}</td>
              <td style={cell}>{d.shopName ?? 'Whole business'}{d.counterName ? ` / ${d.counterName}` : ''}</td>
              <td style={cell}>
                {d.kind === 'Scanner'
                  ? <>prefix <code>{d.scannerPrefix || '-'}</code>, suffix <code>{d.scannerSuffix || '-'}</code>, end {d.scannerTerminator}, repeat {d.duplicateWindowMs} ms</>
                  : <>{d.paperLayout || 'paper not set'}</>}
                {d.driverNotes ? <><br /><span style={{ color: 'var(--rs-neutral-600)' }}>{d.driverNotes}</span></> : null}
              </td>
              <td style={cell}>v{d.version}</td>
              <td style={cell}>{d.lastTestAt ? <>{d.lastTestOutcome} · {new Date(d.lastTestAt).toLocaleString('en-IN')}{d.lastTestNote ? <><br />{d.lastTestNote}</> : null}</> : (d.version > 1 ? `not tested since version ${d.version}` : 'not tested')}</td>
              <td style={cell}>
                <button type="button" onClick={() => { setForm(fromProfile(d)); setFormError(null); }}>Change</button>{' '}
                <button type="button" onClick={() => setTesting({ id: d.id, outcome: 'Passed', note: '' })}>Record test</button>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
