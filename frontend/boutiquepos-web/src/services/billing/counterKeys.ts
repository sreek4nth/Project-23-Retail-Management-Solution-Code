// W5.1-1 (POS-06, POS-17; check W5.1-01): keyboard keys of the full-screen counter.
//   - Every counter action has a default key. A counter may change its keys (kept in this browser only).
//   - A key may be used by one action only; browser and typing keys are not allowed (reserved).
//   - A key only starts the same action as its button: every check of that action still applies (a key never
//     bypasses an approval, a role or a blocked state).
import { useEffect, useRef } from 'react';
import { eventToShortcut, isTextEntry } from '../../hooks/useKeyboardShortcuts';

export type CounterAction =
  | 'help' | 'search' | 'previousBills' | 'scan' | 'hold' | 'recall' | 'tender' | 'complete' | 'customer' | 'clearBill';

export type CounterKeyMap = Record<CounterAction, string>;

export const COUNTER_ACTIONS: { action: CounterAction; label: string }[] = [
  { action: 'scan', label: 'Scan box' },
  { action: 'search', label: 'Find item' },
  { action: 'customer', label: 'Customer' },
  { action: 'tender', label: 'Payment' },
  { action: 'complete', label: 'Complete sale' },
  { action: 'hold', label: 'Hold bill' },
  { action: 'recall', label: 'Recall held bill' },
  { action: 'previousBills', label: 'Previous bills / return' },
  { action: 'clearBill', label: 'Clear bill' },
  { action: 'help', label: 'Keys' },
];

export const DEFAULT_COUNTER_KEYS: CounterKeyMap = {
  help: 'F1',
  search: 'F2',
  previousBills: 'F3',
  scan: 'F4',
  hold: 'F6',
  recall: 'F7',
  tender: 'F8',
  complete: 'F9',
  customer: 'F10',
  clearBill: 'Ctrl+Backspace',
};

// Keys the browser or the operating system needs, and keys used for typing or moving in a form.
const RESERVED = new Set([
  'F5', 'F11', 'F12', 'Ctrl+F5', 'Shift+F5', 'Alt+F4',
  'Ctrl+w', 'Ctrl+t', 'Ctrl+n', 'Ctrl+r', 'Ctrl+l', 'Ctrl+p', 'Ctrl+f', 'Ctrl+c', 'Ctrl+v', 'Ctrl+x', 'Ctrl+a', 'Ctrl+z', 'Ctrl+y',
  'Ctrl+Shift+i', 'Ctrl+Shift+I', 'Ctrl+Tab', 'Ctrl+Shift+Tab',
  'Escape', 'Enter', 'Tab', 'Shift+Tab', 'Backspace', 'Delete', ' ',
]);

const FUNCTION_KEY = /^F([1-9]|10)$/;

/** Why this key cannot be used for a counter action, or null when it can. */
export function keyProblem(key: string): string | null {
  if (!key) return 'No key given.';
  if (RESERVED.has(key)) return `${key} is kept for the browser or for typing.`;
  const parts = key.split('+');
  const main = parts[parts.length - 1];
  const mods = parts.slice(0, -1);
  if (mods.length === 0) {
    return FUNCTION_KEY.test(main) ? null : `${key}: use F1-F10, or a key together with Ctrl or Alt.`;
  }
  if (!mods.includes('Ctrl') && !mods.includes('Alt') && !(mods.length === 1 && mods[0] === 'Shift' && FUNCTION_KEY.test(main))) {
    return `${key}: use F1-F10, or a key together with Ctrl or Alt.`;
  }
  if (['Control', 'Shift', 'Alt', 'Meta'].includes(main)) return 'Press a key together with the modifier.';
  return null;
}

/** All problems of a key map: reserved or unusable keys, and a key used by two actions. */
export function validateCounterKeys(map: CounterKeyMap): string[] {
  const problems: string[] = [];
  const seen = new Map<string, CounterAction>();
  for (const { action, label } of COUNTER_ACTIONS) {
    const key = map[action];
    const p = keyProblem(key);
    if (p) problems.push(`${label}: ${p}`);
    const other = seen.get(key);
    if (other) {
      const otherLabel = COUNTER_ACTIONS.find((a) => a.action === other)?.label ?? other;
      problems.push(`${key} is used by both "${otherLabel}" and "${label}".`);
    } else {
      seen.set(key, action);
    }
  }
  return problems;
}

const STORAGE_KEY = 'counterKeys.v1';

/** The keys of this counter (this browser). A missing, broken or invalid saved map gives the defaults. */
export function loadCounterKeys(): CounterKeyMap {
  try {
    const raw = window.localStorage.getItem(STORAGE_KEY);
    if (!raw) return { ...DEFAULT_COUNTER_KEYS };
    const saved = JSON.parse(raw) as Partial<CounterKeyMap>;
    const map = { ...DEFAULT_COUNTER_KEYS, ...saved } as CounterKeyMap;
    return validateCounterKeys(map).length === 0 ? map : { ...DEFAULT_COUNTER_KEYS };
  } catch {
    return { ...DEFAULT_COUNTER_KEYS };
  }
}

/** Saves a valid map; returns the problems instead when it is not valid (nothing saved then). */
export function saveCounterKeys(map: CounterKeyMap): string[] {
  const problems = validateCounterKeys(map);
  if (problems.length > 0) return problems;
  try {
    window.localStorage.setItem(STORAGE_KEY, JSON.stringify(map));
  } catch {
    return ['The keys could not be saved in this browser.'];
  }
  return [];
}

export function resetCounterKeys(): void {
  try { window.localStorage.removeItem(STORAGE_KEY); } catch { /* nothing saved */ }
}

/** The action of a key press, or null. */
export function actionForKey(map: CounterKeyMap, shortcut: string): CounterAction | null {
  const hit = (Object.keys(map) as CounterAction[]).find((a) => map[a] === shortcut);
  return hit ?? null;
}

/**
 * Listens for the counter keys. A key works when nothing is focused, or when the focus is in one of the
 * counter's own boxes (marked data-counter-keys: scan, item search, customer search). In any other form control
 * - a payment field, a dialog - the key is left alone, so it cannot act behind an open form.
 * While `enabled` is false (a dialog is open) nothing is done here; the dialog handles its own keys.
 */
export function useCounterKeys(
  map: CounterKeyMap,
  handlers: Partial<Record<CounterAction, () => void>>,
  enabled: boolean,
): void {
  const latest = useRef(handlers);
  latest.current = handlers;
  useEffect(() => {
    if (!enabled) return;
    const onKey = (e: KeyboardEvent) => {
      const action = actionForKey(map, eventToShortcut(e));
      if (!action) return;
      const el = document.activeElement;
      if (isTextEntry(el) && !(el as HTMLElement).closest('[data-counter-keys]')) return;
      const fn = latest.current[action];
      if (!fn) return;
      e.preventDefault();
      fn();
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [map, enabled]);
}
