// W1 slice 4d: one setting: the value in use now, and a small form to change or clear it.
import { useState } from 'react';
import { getApiError } from '../../api/apiError';
import { settingsService } from '../../services/settings/settingsService';
import type { EffectiveSetting, SettingDefinition, SettingScope } from '../../types/settings';

const SOURCE_LABEL: Record<EffectiveSetting['source'], string> = {
  Platform: 'system default',
  Group: 'all shops',
  LegalEntity: 'legal entity',
  Shop: 'shop',
  Counter: 'counter',
  User: 'only for me',
};

interface Props {
  definition: SettingDefinition;
  current: EffectiveSetting;
  scope: SettingScope;
  onStart: () => void;
  onSaved: (message: string) => void;
}

export default function SettingCard({ definition, current, scope, onStart, onSaved }: Props) {
  const [value, setValue] = useState(current.value ?? '');
  const [error, setError] = useState('');
  const [saving, setSaving] = useState(false);
  const canSetHere = definition.allowedLevels.includes(scope.level);

  const save = async (newValue: string | null) => {
    onStart();
    setSaving(true);
    setError('');
    try {
      await settingsService.save(definition.key, scope, newValue);
      onSaved(`${newValue === null ? 'Cleared' : 'Saved'} for: ${scope.label}.`);
    } catch (err) {
      setError(getApiError(err).message);
    } finally {
      setSaving(false);
    }
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    save(value);
  };

  return (
    <section className="rms-card">
      <h3>{definition.description}</h3>
      <p>
        Value now: <strong>{current.value || '(empty)'}</strong>{' '}
        <span className="rms-muted">from {SOURCE_LABEL[current.source]}</span>
      </p>

      {!canSetHere ? (
                <p className="rms-muted">
          {definition.allowedLevels.includes('Shop')
            ? 'This setting is not personal. The owner can set it for all shops or for one shop.'
            : 'This setting is not personal. The owner can set it for all shops only.'}
        </p>
      ) : (
        <form className="rms-form" onSubmit={handleSubmit}>
          <label>
            New value
            
                        {definition.type === 'Choice' || definition.type === 'Boolean' ? (
              <select value={value} onChange={(e) => setValue(e.target.value)}>
                {(definition.type === 'Boolean' ? ['true', 'false'] : definition.options ?? []).map((o) => (
                  <option key={o} value={o}>{o}</option>
                ))}
              </select>
            ) : (
              <input
                type={definition.type === 'Integer' ? 'number' : 'text'}
                min={definition.min ?? undefined}
                max={definition.max ?? undefined}
                maxLength={definition.maxLength ?? undefined}
                required={definition.type === 'Integer'}
                value={value}
                onChange={(e) => setValue(e.target.value)}
              />
            )}
          </label>
          <button type="submit" className="rms-button rms-button-primary" disabled={saving}>Save</button>
          <button type="button" className="rms-button" disabled={saving} onClick={() => save(null)}>Clear</button>
          {error && <p className="rms-error" role="alert">{error}</p>}
        </form>
      )}
    </section>
  );
}