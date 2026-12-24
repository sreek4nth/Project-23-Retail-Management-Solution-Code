// W5.1-2a (HW-02, HW-04; Set 02 09 "Scanner input profile ... suppress electronic duplicate events without dropping
// deliberate repeat scans"): what the scan box does with a scanner profile. With no profile (the default) nothing
// changes: Enter ends a code, nothing is stripped and nothing is dropped.
export interface ScannerProfile {
  prefix?: string | null;
  suffix?: string | null;
  terminator?: 'Enter' | 'Tab';
  duplicateWindowMs?: number;
  alias?: string;
  version?: number;
}

/** The code without the profile's prefix and suffix (only when present), trimmed. */
export function cleanScan(raw: string, profile?: ScannerProfile | null): string {
  let code = raw.trim();
  const prefix = profile?.prefix ?? '';
  const suffix = profile?.suffix ?? '';
  if (prefix && code.startsWith(prefix)) code = code.slice(prefix.length);
  if (suffix && code.endsWith(suffix)) code = code.slice(0, code.length - suffix.length);
  return code.trim();
}

/** Keys that end a code: always Enter (a person typing); also Tab when the scanner sends Tab. */
export function endsCode(key: string, profile?: ScannerProfile | null): boolean {
  return key === 'Enter' || (key === 'Tab' && profile?.terminator === 'Tab');
}

/**
 * Drops a second read of the same code that arrives within the window (a scanner sending one scan twice). A read
 * after the window - a person scanning the item again - is kept. Window 0 (default): nothing is dropped.
 */
export class RepeatFilter {
  private lastCode: string | null = null;
  private lastAt = -Infinity;
  constructor(private windowMs: number) {}
  setWindow(ms: number) { this.windowMs = Math.max(0, ms); }
  accept(code: string, now: number): boolean {
    const repeat = this.windowMs > 0 && code === this.lastCode && now - this.lastAt < this.windowMs;
    if (!repeat) { this.lastCode = code; this.lastAt = now; }
    return !repeat;
  }
}

export function fromDevice(d: { scannerPrefix?: string | null; scannerSuffix?: string | null; scannerTerminator?: 'Enter' | 'Tab'; duplicateWindowMs?: number; alias?: string; version?: number } | null | undefined): ScannerProfile | null {
  if (!d) return null;
  return { prefix: d.scannerPrefix, suffix: d.scannerSuffix, terminator: d.scannerTerminator ?? 'Enter', duplicateWindowMs: d.duplicateWindowMs ?? 0, alias: d.alias, version: d.version };
}
