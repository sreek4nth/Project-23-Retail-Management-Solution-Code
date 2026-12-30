// W1 slice 6a (NR-05): units list (PCS, BOX, KG ...). Everyone can see it; Owner and Manager change it.
// Real units and decimal places are customer decision DEC-06 / DEC-04: use test units until then.
import { useCallback, useEffect, useState } from 'react';
import { useAuth } from '../../auth/useAuth';
import { getApiError } from '../../api/apiError';
import { unitService } from '../../services/catalog/unitService';
import type { Unit, UnitFormData } from '../../types/units';

const emptyForm: UnitFormData = { code: '', name: '', decimalPlaces: 0 };

export default function UnitsPage() {
  const { user } = useAuth();
  const canChange = user?.role === 'BoutiqueOwner' || user?.role === 'SuperAdmin' || user?.role === 'StoreManager';

  const [units, setUnits] = useState<Unit[] | null>(null);
  const [form, setForm] = useState<UnitFormData>(emptyForm);
  const [editing, setEditing] = useState<Unit | null>(null); // null = adding a new unit
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState('');
  const [message, setMessage] = useState('');

  const load = useCallback(async () => {
    try {
      const { data } = await unitService.getAll(); // active and inactive
      setUnits(data);
    } catch (err) {
      setError(getApiError(err).message);
    }
  }, []);

  useEffect(() => {
    load();
  }, [load]);

  const startEdit = (unit: Unit) => {
    setEditing(unit);
    setForm({ code: unit.code, name: unit.name, decimalPlaces: unit.decimalPlaces });
    setError('');
    setMessage('');
  };

  const cancelEdit = () => {
    setEditing(null);
    setForm(emptyForm);
    setError('');
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setSaving(true);
    setError('');
    setMessage('');
    try {
      if (editing) {
        await unitService.update(editing.id, { name: form.name, decimalPlaces: form.decimalPlaces });
        setMessage(`Unit ${editing.code} saved.`);
      } else {
        const { data } = await unitService.create(form);
        setMessage(`Unit ${data.code} added.`);
      }
      setEditing(null);
      setForm(emptyForm);
      await load();
    } catch (err) {
      setError(getApiError(err).message);
    } finally {
      setSaving(false);
    }
  };

  const toggleActive = async (unit: Unit) => {
    setError('');
    setMessage('');
    try {
      await unitService.setActive(unit.id, !unit.isActive);
      setMessage(`Unit ${unit.code} ${unit.isActive ? 'deactivated' : 'activated'}.`);
      await load();
    } catch (err) {
      setError(getApiError(err).message);
    }
  };

  return (
    <div className="ui-page rms-legacy" style={{ maxWidth: '760px' }}>
      <h1 className="ui-title">Units</h1>
      <p className="rms-muted">
        Units for quantities, such as PCS, BOX or KG. The code cannot change after it is added.
        Decimal places: how many digits are allowed after the point (0 to 3).
      </p>

      {error && <p className="rms-error" role="alert">{error}</p>}
      {message && <p className="rms-success" role="status">{message}</p>}

      {canChange && (
        <section className="rms-card">
          <h3>{editing ? `Edit unit ${editing.code}` : 'Add a unit'}</h3>
          <form className="rms-form" onSubmit={handleSubmit}>
            <label>
              Code
              <input
                value={form.code}
                onChange={(e) => setForm((f) => ({ ...f, code: e.target.value }))}
                maxLength={10}
                pattern="[A-Za-z0-9]{1,10}"
                title="1 to 10 letters or numbers, with no spaces"
                placeholder="e.g. BOX"
                required
                disabled={!!editing}
              />
            </label>
            <label>
              Name
              <input
                value={form.name}
                onChange={(e) => setForm((f) => ({ ...f, name: e.target.value }))}
                maxLength={50}
                placeholder="e.g. Box"
                required
              />
            </label>
            <label>
              Decimal places
              <select
                value={form.decimalPlaces}
                onChange={(e) => setForm((f) => ({ ...f, decimalPlaces: Number(e.target.value) }))}
              >
                {[0, 1, 2, 3].map((n) => <option key={n} value={n}>{n}</option>)}
              </select>
            </label>
            <button type="submit" className="rms-button rms-button-primary" disabled={saving}>
              {editing ? 'Save' : 'Add unit'}
            </button>
            {editing && (
              <button type="button" className="rms-button" disabled={saving} onClick={cancelEdit}>Cancel</button>
            )}
          </form>
        </section>
      )}

      {units === null && !error && <p>Loading...</p>}
      {units?.length === 0 && <p className="rms-muted">No units yet.</p>}
      {units && units.length > 0 && (
        <div className="rms-table-wrap">
          <table className="rms-table">
            <thead>
              <tr>
                <th>Code</th>
                <th>Name</th>
                <th>Decimal places</th>
                <th>Status</th>
                {canChange && <th>Actions</th>}
              </tr>
            </thead>
            <tbody>
              {units.map((u) => (
                <tr key={u.id}>
                  <td><strong>{u.code}</strong></td>
                  <td>{u.name}</td>
                  <td>{u.decimalPlaces}</td>
                  <td>{u.isActive ? 'Active' : 'Inactive'}</td>
                  {canChange && (
                    <td style={{ whiteSpace: 'nowrap' }}>
                      <button type="button" className="rms-button" onClick={() => startEdit(u)}>Edit</button>{' '}
                      <button type="button" className="rms-button" onClick={() => toggleActive(u)}>
                        {u.isActive ? 'Deactivate' : 'Activate'}
                      </button>
                    </td>
                  )}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}
