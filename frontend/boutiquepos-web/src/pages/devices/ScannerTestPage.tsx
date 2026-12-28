// W5.1-2a (W5.1-02; HW-03, HW-04, HW-05): scanner test. Scan (or type) into the test box: each read shows what the
// scanner sent (characters, time between keys, the end key), the code after this counter's profile, whether a
// repeat read was ignored, and - when asked - which item the code finds. Nothing is added to a bill and nothing is
// saved. Use synthetic labels only. This screen does not qualify a device; the W5.1 check records the real test.
import { useEffect, useRef, useState } from 'react';
import { devicesService } from '../../services/devices/devicesService';
import { productSearchService } from '../../services/billing/productSearchService';
import { RepeatFilter, cleanScan, endsCode, fromDevice, type ScannerProfile } from '../../services/billing/scannerProfile';

export interface ScanRead {
  n: number; raw: string; code: string; keys: number; burstMs: number; slowestGapMs: number; endKey: string; ignored: boolean; found?: string;
}

const visible = (s: string) => s.replace(/[\x00-\x1f\x7f]/g, (c) => `\\x${c.charCodeAt(0).toString(16).padStart(2, '0')}`);

export default function ScannerTestPage() {
  const [profile, setProfile] = useState<ScannerProfile | null>(null);
  const [profileNote, setProfileNote] = useState('Loading the profile of your counter…');
  const [lookUp, setLookUp] = useState(false);
  const [reads, setReads] = useState<ScanRead[]>([]);
  const [text, setText] = useState('');
  const keyTimes = useRef<number[]>([]);
  const filter = useRef(new RepeatFilter(0));
  const count = useRef(0);
  const inputRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    devicesService.myCounter()
      .then((r) => {
        const p = fromDevice(r.data?.scanner);
        setProfile(p);
        filter.current.setWindow(p?.duplicateWindowMs ?? 0);
        setProfileNote(p ? '' : 'No scanner profile for your counter: Enter ends a code, nothing is stripped or ignored (standard behaviour).');
      })
      .catch(() => setProfileNote('The profile could not be loaded: standard behaviour is used.'));
    inputRef.current?.focus();
  }, []);

  const finish = async (raw: string, endKey: string) => {
    const times = keyTimes.current;
    keyTimes.current = [];
    setText('');
    const gaps = times.slice(1).map((t, i) => t - times[i]);
    const code = cleanScan(raw, profile);
    const ignored = !!code && !filter.current.accept(code, performance.now());
    const read: ScanRead = {
      n: ++count.current, raw, code, keys: times.length, burstMs: times.length > 1 ? Math.round(times[times.length - 1] - times[0]) : 0,
      slowestGapMs: gaps.length ? Math.round(Math.max(...gaps)) : 0, endKey, ignored,
    };
    if (lookUp && code && !ignored) {
      try {
        const r = await productSearchService.findByCode(code);
        const one = r.data.length === 1 ? r.data[0] : null;
        // W7-4: a pack barcode shows the unit one scan adds.
        read.found = one ? `${one.productName} (${one.sku})${one.scannedUnitId ? ` - 1 ${one.scannedUnitCode} = ${one.scannedUnitFactor}` : ''}`
          : r.data.length === 0 ? 'not found' : 'more than one item';
      } catch {
        read.found = 'lookup failed';
      }
    }
    setReads((list) => [read, ...list].slice(0, 30));
  };

  return (
    <div style={{ padding: '24px', maxWidth: '1000px' }}>
      <h1 style={{ margin: '0 0 4px' }}>Scanner test</h1>
      <p style={{ margin: '0 0 12px', color: 'var(--rs-neutral-600)', fontSize: '13px' }}>
        Scan synthetic labels into the box. Nothing is added to a bill and nothing is saved.
      </p>
      <p data-testid="scanner-test-profile" style={{ fontSize: '13px' }}>
        {profile
          ? <>Profile <strong>{profile.alias} v{profile.version}</strong>: prefix <code>{profile.prefix || '-'}</code>, suffix <code>{profile.suffix || '-'}</code>, end key {profile.terminator}, repeat window {profile.duplicateWindowMs} ms.</>
          : profileNote}
      </p>
      <label style={{ fontSize: '13px' }}>
        <input type="checkbox" checked={lookUp} onChange={(e) => setLookUp(e.target.checked)} /> Also look up the item (read only)
      </label>
      <div style={{ margin: '10px 0' }}>
        <input
          ref={inputRef}
          aria-label="Scanner test box"
          data-testid="scanner-test-input"
          value={text}
          autoComplete="off"
          spellCheck={false}
          onChange={(e) => setText(e.target.value)}
          onKeyDown={(e) => {
            if (endsCode(e.key, profile)) { e.preventDefault(); void finish(e.currentTarget.value, e.key); return; }
            if (e.key.length === 1) keyTimes.current.push(performance.now());
          }}
          style={{ width: '100%', padding: '10px', fontFamily: 'monospace', fontSize: '15px' }}
          placeholder="Click here, then scan"
        />
      </div>
      <table data-testid="scanner-test-reads" style={{ width: '100%', borderCollapse: 'collapse', fontSize: '12px' }}>
        <thead>
          <tr>{['#', 'Sent', 'Code used', 'Keys', 'Burst', 'Slowest gap', 'End key', 'Result'].map((h) => <th key={h} style={{ textAlign: 'left', borderBottom: '1px solid var(--rs-neutral-300)', padding: '4px' }}>{h}</th>)}</tr>
        </thead>
        <tbody>
          {reads.map((r) => (
            <tr key={r.n}>
              <td style={{ padding: '4px' }}>{r.n}</td>
              <td style={{ padding: '4px', fontFamily: 'monospace' }}>{visible(r.raw)}</td>
              <td style={{ padding: '4px', fontFamily: 'monospace' }}>{r.code || '(empty)'}</td>
              <td style={{ padding: '4px' }}>{r.keys}</td>
              <td style={{ padding: '4px' }}>{r.burstMs} ms</td>
              <td style={{ padding: '4px' }}>{r.slowestGapMs} ms</td>
              <td style={{ padding: '4px' }}>{r.endKey}</td>
              <td style={{ padding: '4px' }}>{r.ignored ? 'ignored (repeat read)' : r.code ? (r.found ?? 'read') : 'empty read'}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginTop: '10px' }}>
        A scanner usually sends a whole code in a few tens of milliseconds; a person typing is much slower. If the scanner
        sends one scan twice, set a repeat window in its device profile. If no scanner works, use the item search (F2) at the counter.
      </p>
    </div>
  );
}
