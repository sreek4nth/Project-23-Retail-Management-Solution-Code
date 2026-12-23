// W5.1-1 (POS-17): the counter's keys. "Change" waits for the next key press; the new set is checked (a key used
// twice, or a key the browser or typing needs, is refused) and saved for this browser only. "Defaults" restores
// the standard keys. Changing a key never changes what an action is allowed to do.
import { useState } from 'react';
import CounterDialog from './CounterDialog';
import { COUNTER_ACTIONS, DEFAULT_COUNTER_KEYS, keyProblem, saveCounterKeys, resetCounterKeys, validateCounterKeys,
  type CounterAction, type CounterKeyMap } from '../../services/billing/counterKeys';
import { eventToShortcut } from '../../hooks/useKeyboardShortcuts';

export default function CounterKeysDialog({ keys, onSaved, onClose }: { keys: CounterKeyMap; onSaved: (k: CounterKeyMap) => void; onClose: () => void }) {
  const [draft, setDraft] = useState<CounterKeyMap>(keys);
  const [waitingFor, setWaitingFor] = useState<CounterAction | null>(null);
  const [problems, setProblems] = useState<string[]>([]);
  const [saved, setSaved] = useState(false);

  return (
    <CounterDialog
      title="Counter keys"
      testId="counter-keys-dialog"
      onClose={() => { if (waitingFor) setWaitingFor(null); else onClose(); }}
      onKeyDown={(e) => {
        if (!waitingFor) return;
        if (['Control', 'Shift', 'Alt', 'Meta'].includes(e.key)) return;
        e.preventDefault();
        const key = eventToShortcut(e.nativeEvent);
        const p = keyProblem(key);
        if (p) { setProblems([p]); return; }
        const next = { ...draft, [waitingFor]: key };
        setDraft(next);
        setWaitingFor(null);
        setSaved(false);
        setProblems(validateCounterKeys(next));
      }}
    >
      <table style={{ width: '100%', fontSize: '13px', borderCollapse: 'collapse' }}>
        <tbody>
          {COUNTER_ACTIONS.map(({ action, label }) => (
            <tr key={action} style={{ borderBottom: '1px solid var(--rs-neutral-300)' }}>
              <td style={{ padding: '4px' }}>{label}</td>
              <td style={{ padding: '4px' }}><kbd data-testid={`keys-${action}`} style={{ fontWeight: 700 }}>{waitingFor === action ? 'press a key…' : draft[action]}</kbd></td>
              <td style={{ padding: '4px', textAlign: 'right' }}>
                <button type="button" data-testid={`keys-change-${action}`} onClick={() => { setWaitingFor(action); setProblems([]); }}>Change</button>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      {problems.length > 0 && (
        <ul role="alert" data-testid="keys-problems" style={{ color: 'var(--rs-danger)', fontSize: '12px' }}>
          {problems.map((p) => <li key={p}>{p}</li>)}
        </ul>
      )}
      {saved && <p role="status" style={{ fontSize: '12px', color: 'var(--rs-success, #1a7f37)' }}>Saved for this browser.</p>}
      <div style={{ display: 'flex', justifyContent: 'space-between', marginTop: '10px' }}>
        <button type="button" onClick={() => { resetCounterKeys(); setDraft({ ...DEFAULT_COUNTER_KEYS }); setProblems([]); onSaved({ ...DEFAULT_COUNTER_KEYS }); setSaved(true); }}>Defaults</button>
        <button type="button" data-testid="keys-save" disabled={problems.length > 0}
          onClick={() => { const p = saveCounterKeys(draft); setProblems(p); if (p.length === 0) { onSaved(draft); setSaved(true); } }}>Save keys</button>
      </div>
    </CounterDialog>
  );
}
