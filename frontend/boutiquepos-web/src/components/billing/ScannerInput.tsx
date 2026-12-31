// C3 DEC-05: scanner fast-path input.
// USB keyboard-emulation scanners send the full barcode string rapidly then
// Enter. This input captures that, calls onScan(barcode), clears the buffer,
// and keeps focus. It's deliberately separate from ProductSearchPanel's
// debounced search input so a scan never triggers partial-match lookups.
//
// The component is presentation + local buffer only. The parent supplies the
// onScan callback, which owns the API lookup and cart mutation.

import { useRef, useState, useEffect, forwardRef, useImperativeHandle, type FormEvent, type ChangeEvent } from 'react';
import { RepeatFilter, cleanScan, endsCode, type ScannerProfile } from '../../services/billing/scannerProfile';

export interface ScannerInputHandle {
  focus: () => void;
}

export interface ScanResult {
  ok: boolean;
  message?: string;
  /** W5.1-0b: the code this result is for (shown next to a failure). */
  code?: string;
}

interface Props {
  onScan: (barcode: string) => Promise<ScanResult>;
  disabled?: boolean;
  /** W5.1-2a: the counter's scanner profile (prefix / suffix / end key / repeat-read window). None = today's behaviour. */
  profile?: ScannerProfile | null;
}

const ScannerInput = forwardRef<ScannerInputHandle, Props>(function ScannerInput(
  { onScan, disabled, profile = null },
  ref
) {
  // W5.1-2a (HW-04): a second read of the same code within the profile's window is the scanner repeating itself;
  // it is not added, and the box says so (never silently).
  const repeatFilter = useRef(new RepeatFilter(profile?.duplicateWindowMs ?? 0));
  useEffect(() => { repeatFilter.current.setWindow(profile?.duplicateWindowMs ?? 0); }, [profile?.duplicateWindowMs]);
  const inputRef = useRef<HTMLInputElement>(null);
  const [buffer, setBuffer] = useState('');
  // W5.1-0b (F-69): scans wait in a queue and are looked up one after another. The box is never locked
  // while a lookup runs, so the next scan's characters and Enter are not lost; each Enter counts once.
  const queueRef = useRef<string[]>([]);
  const runningRef = useRef(false);
  const [waiting, setWaiting] = useState(0);
  const [feedback, setFeedback] = useState<ScanResult | null>(null);
  const feedbackTimeout = useRef<number | null>(null);

  useImperativeHandle(ref, () => ({
    focus: () => inputRef.current?.focus(),
  }), []);

  // Auto-focus on mount - scanners fire immediately without a click.
  useEffect(() => {
    inputRef.current?.focus();
  }, []);

  // Clear the feedback indicator after a few seconds.
  useEffect(() => {
    if (!feedback) return;
    if (feedbackTimeout.current) window.clearTimeout(feedbackTimeout.current);
    feedbackTimeout.current = window.setTimeout(() => setFeedback(null), 2500);
    return () => {
      if (feedbackTimeout.current) window.clearTimeout(feedbackTimeout.current);
    };
  }, [feedback]);

  const runQueue = async () => {
    if (runningRef.current) return;
    runningRef.current = true;
    try {
      while (queueRef.current.length > 0) {
        const code = queueRef.current.shift()!;
        setWaiting(queueRef.current.length + 1);
        let result: ScanResult;
        try {
          result = await onScan(code);
        } catch {
          result = { ok: false, message: 'Scan failed.' };
        }
        setFeedback({ ...result, code });
      }
    } finally {
      runningRef.current = false;
      setWaiting(0);
    }
  };

  // Each Enter takes the code typed so far, empties the box at once and queues the code (exactly once).
  const submit = (raw: string) => {
    const barcode = cleanScan(raw, profile);
    if (!barcode) return;
    setBuffer('');
    if (!repeatFilter.current.accept(barcode, performance.now())) {
      setFeedback({ ok: false, code: barcode, message: `ignored: the same code was read again within ${profile?.duplicateWindowMs} ms (scanner repeat). Scan again to add another` });
      return;
    }
    queueRef.current.push(barcode);
    setWaiting(queueRef.current.length + (runningRef.current ? 1 : 0));   // waiting plus the one being looked up
    void runQueue();
  };

  const handleSubmit = (e: FormEvent) => {
    e.preventDefault();
    submit(buffer);
  };

  const handleKeyDown = (e: React.KeyboardEvent<HTMLInputElement>) => {
    if (endsCode(e.key, profile)) {
      e.preventDefault();
      submit(e.currentTarget.value);
    }
  };

  const handleChange = (e: ChangeEvent<HTMLInputElement>) => {
    setBuffer(e.target.value);
    if (feedback) setFeedback(null);
  };

  const borderColor = feedback
    ? feedback.ok
      ? '#1a7f37'
      : 'var(--rs-danger)'
    : 'var(--rs-neutral-300)';

  return (
    <form onSubmit={handleSubmit} style={{ display: 'flex', flexDirection: 'column', gap: '6px' }}>
      <div style={{ display: 'flex', alignItems: 'center', gap: '8px' }}>
        <span style={{ fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)', whiteSpace: 'nowrap' }}>
          Scan barcode
        </span>
        <input
          ref={inputRef}
          type="text"
          value={buffer}
          onChange={handleChange}
          onKeyDown={handleKeyDown}
          placeholder="Scan or type a barcode, then press Enter"
          disabled={disabled}
          autoComplete="off"
          spellCheck={false}
          data-testid="scanner-input"
          style={{
            flex: 1,
            padding: '8px 12px',
            borderRadius: 'var(--rs-radius)',
            border: `1px solid ${borderColor}`,
            fontSize: '13px',
            color: 'var(--rs-neutral-900)',
            background: 'var(--rs-white)',
            outline: 'none',
            fontFamily: 'monospace',
            transition: 'border-color 0.15s',
          }}
        />
        {feedback && (
          <span
            data-testid="scanner-feedback"
            style={{
              fontSize: '12px',
              fontWeight: 500,
              color: feedback.ok ? '#1a7f37' : 'var(--rs-danger)',
              whiteSpace: 'nowrap',
            }}
          >
            {feedback.ok ? 'Added' : `${feedback.code ? feedback.code + ': ' : ''}${feedback.message ?? 'Not found'}`}
          </span>
        )}
        {waiting > 0 && (
          <span data-testid="scanner-waiting" style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', whiteSpace: 'nowrap' }}>
            Looking up {waiting}…
          </span>
        )}
      </div>
      <p className="rms-scan-help" style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', margin: 0 }}>
        {profile
          ? <>Scanner profile <strong data-testid="scanner-profile">{profile.alias} v{profile.version}</strong> ({profile.terminator === 'Tab' ? 'ends with Tab' : 'ends with Enter'}{profile.duplicateWindowMs ? `, repeat reads within ${profile.duplicateWindowMs} ms ignored` : ''}). </>
          : <>Scanner sends Enter automatically. </>}
        Press F4 from anywhere on this page to focus.
      </p>
    </form>
  );
});

export default ScannerInput;