// W1 slice 4b: one small form to add a legal entity, shop, godown or counter.
import { useState } from 'react';
import { getApiError } from '../../api/apiError';
import { organizationService } from '../../services/organization/organizationService';
import { getOrganizationError } from '../../services/organization/organizationValidator';
import type { OrganizationFormData, OrganizationKind } from '../../types/organization';

const KIND_LABEL: Record<OrganizationKind, string> = {
  entity: 'legal entity',
  shop: 'shop',
  godown: 'godown',
  counter: 'counter',
};

interface Props {
  kind: OrganizationKind;
  parentId: string;
  onSaved: (message: string) => void;
  onCancel: () => void;
}

export default function AddOrganizationForm({ kind, parentId, onSaved, onCancel }: Props) {
  const [form, setForm] = useState<OrganizationFormData>({ name: '', code: '', gstin: '' });
  const [error, setError] = useState('');
  const [saving, setSaving] = useState(false);

  const change = (field: keyof OrganizationFormData) => (e: React.ChangeEvent<HTMLInputElement>) =>
    setForm({ ...form, [field]: e.target.value });

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    const problem = getOrganizationError(kind, form);
    if (problem) {
      setError(problem);
      return;
    }

    setSaving(true);
    setError('');
    try {
      await organizationService.create(kind, parentId, form);
      onSaved(`Added ${KIND_LABEL[kind]} ${form.name.trim()}.`);
    } catch (err) {
      setError(getApiError(err).message);
      setSaving(false);
    }
  };

  return (
    <form className="rms-form" onSubmit={handleSubmit} aria-label={`Add ${KIND_LABEL[kind]}`}>
      {kind !== 'entity' && (
        <label>
          Code
          <input value={form.code} onChange={change('code')} maxLength={20} autoFocus />
        </label>
      )}
      <label>
        Name
        <input value={form.name} onChange={change('name')} maxLength={150} autoFocus={kind === 'entity'} />
      </label>
      {kind === 'entity' && (
        <label>
          GSTIN (optional)
          <input value={form.gstin} onChange={change('gstin')} maxLength={15} />
        </label>
      )}
      <button type="submit" className="rms-button rms-button-primary" disabled={saving}>
        {saving ? 'Saving…' : `Add ${KIND_LABEL[kind]}`}
      </button>
      <button type="button" className="rms-button" onClick={onCancel} disabled={saving}>Cancel</button>
      {error && <p className="rms-error" role="alert">{error}</p>}
    </form>
  );
}