// W5.1-1 (POS-06, POS-17): the keys that work right now, with their current key.
// P2 (productization): every key is also a button (look from Aliya's design package); a key that cannot be used now
// is shown but disabled.
import { COUNTER_ACTIONS, type CounterAction, type CounterKeyMap } from '../../services/billing/counterKeys';

export default function ShortcutBar({ keys, available, onRun }: { keys: CounterKeyMap; available: Partial<Record<CounterAction, boolean>>; onRun?: (action: CounterAction) => void }) {
  return (
    <nav data-testid="counter-shortcut-bar" className="rms-counter-keys" aria-label="Keys">
      {COUNTER_ACTIONS.map(({ action, label }) => {
        const on = available[action] !== false;
        return (
          <button key={action} type="button" className="rms-button" data-testid={`counter-key-${action}`} aria-disabled={!on} disabled={!on || !onRun}
            onClick={() => onRun?.(action)}>
            <kbd>{keys[action]}</kbd> {label}
          </button>
        );
      })}
      <span className="rms-muted"><kbd>Esc</kbd> close</span>
    </nav>
  );
}
