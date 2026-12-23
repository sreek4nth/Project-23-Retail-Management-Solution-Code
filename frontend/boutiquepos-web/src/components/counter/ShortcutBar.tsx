// W5.1-1 (POS-06, POS-17): the keys that work right now, with their current key.
import { COUNTER_ACTIONS, type CounterAction, type CounterKeyMap } from '../../services/billing/counterKeys';

export default function ShortcutBar({ keys, available }: { keys: CounterKeyMap; available: Partial<Record<CounterAction, boolean>> }) {
  return (
    <div data-testid="counter-shortcut-bar" style={{ display: 'flex', flexWrap: 'wrap', gap: '6px', fontSize: '12px' }}>
      {COUNTER_ACTIONS.map(({ action, label }) => {
        const on = available[action] !== false;
        return (
          <span key={action} data-testid={`counter-key-${action}`} aria-disabled={!on}
            style={{ padding: '3px 8px', borderRadius: '4px', border: '1px solid var(--rs-neutral-300)', background: on ? 'var(--rs-white)' : 'var(--rs-neutral-100, #f3f4f6)', color: on ? 'var(--rs-neutral-900)' : 'var(--rs-neutral-500, #9ca3af)' }}>
            <kbd style={{ fontWeight: 700, marginRight: '4px' }}>{keys[action]}</kbd>{label}
          </span>
        );
      })}
      <span style={{ padding: '3px 8px', color: 'var(--rs-neutral-600)' }}><kbd style={{ fontWeight: 700 }}>Esc</kbd> close</span>
    </div>
  );
}
