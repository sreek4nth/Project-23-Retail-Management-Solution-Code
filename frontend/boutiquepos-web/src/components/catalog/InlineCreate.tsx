// W1 slice 5d: add a category or brand without leaving the product form.
// This is not a <form>, because it sits inside the product form (forms cannot be nested).
import { useState } from 'react';
import { getApiError } from '../../api/apiError';

interface Props {
  label: string; // "category" or "brand"
  onCreate: (name: string) => Promise<void>;
}

const smallButton: React.CSSProperties = { fontSize: '12px', padding: '4px 10px' };

export default function InlineCreate({ label, onCreate }: Props) {
  const [open, setOpen] = useState(false);
  const [name, setName] = useState('');
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState('');

  const close = () => {
    setOpen(false);
    setName('');
    setError('');
  };

  const add = async () => {
    const trimmed = name.trim();
    if (!trimmed) {
      setError(`Enter a ${label} name.`);
      return;
    }
    setSaving(true);
    setError('');
    try {
      await onCreate(trimmed);
      close();
    } catch (err) {
      setError(getApiError(err).message); // e.g. "A brand named 'X' already exists."
    } finally {
      setSaving(false);
    }
  };

  if (!open)
    return (
      <button type="button" className="rms-button" style={{ ...smallButton, marginTop: '6px' }} onClick={() => setOpen(true)}>
        + New {label}
      </button>
    );

  return (
    <div style={{ marginTop: '6px' }}>
      <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
        <input
          aria-label={`New ${label} name`}
          placeholder={`New ${label} name`}
          maxLength={150}
          value={name}
          autoFocus
          onChange={(e) => setName(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter') {
              e.preventDefault(); // Enter adds the item; it must not save the product
              void add();
            }
          }}
          style={{ flex: '1 1 120px', minWidth: 0, fontSize: '13px', padding: '4px 8px' }}
        />
        <button type="button" className="rms-button rms-button-primary" style={smallButton} disabled={saving} onClick={() => void add()}>
          Add
        </button>
        <button type="button" className="rms-button" style={smallButton} disabled={saving} onClick={close}>
          Cancel
        </button>
      </div>
      {error && <p className="rms-error" role="alert" style={{ fontSize: '12px', margin: '4px 0 0 0' }}>{error}</p>}
    </div>
  );
}
