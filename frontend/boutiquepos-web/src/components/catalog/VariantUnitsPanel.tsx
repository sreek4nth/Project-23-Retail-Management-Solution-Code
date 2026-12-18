// W1 slice 6b (NR-05): units of one item. The base unit (stock is counted in it) is set once;
// extra units have an exact factor, for example 1 BOX = 12 PCS. The server checks every rule again.
import { useCallback, useEffect, useState } from 'react';
import { getApiError } from '../../api/apiError';
import { unitService } from '../../services/catalog/unitService';
import { variantUnitService } from '../../services/catalog/variantUnitService';
import type { Unit, VariantUnit } from '../../types/units';

interface Props {
  productId: string;
  variantId: string;
  sku: string;
  canChange: boolean; // Owner or Manager
  onClose: () => void;
}

export default function VariantUnitsPanel({ productId, variantId, sku, canChange, onClose }: Props) {
  const [units, setUnits] = useState<VariantUnit[] | null>(null);
  const [allUnits, setAllUnits] = useState<Unit[]>([]); // active units to choose from
  const [chosenUnit, setChosenUnit] = useState('');
  const [factor, setFactor] = useState('');
  const [editing, setEditing] = useState<{ id: string; factor: string } | null>(null);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);

  const load = useCallback(async () => {
    setError('');
    try {
      const [mine, active] = await Promise.all([
        variantUnitService.getAll(productId, variantId),
        unitService.getAll(true),
      ]);
      setUnits(mine.data);
      setAllUnits(active.data);
    } catch (err) {
      setError(getApiError(err).message);
    }
  }, [productId, variantId]);

  useEffect(() => {
    load();
  }, [load]);

  // Runs one change; the answer is the item's units again.
  const run = async (call: () => Promise<{ data: VariantUnit[] }>) => {
    setBusy(true);
    setError('');
    try {
      const { data } = await call();
      setUnits(data);
      setChosenUnit('');
      setFactor('');
      setEditing(null);
    } catch (err) {
      setError(getApiError(err).message);
    } finally {
      setBusy(false);
    }
  };

  const baseUnit = units?.find((u) => u.isBase);
  const choices = allUnits.filter((a) => !units?.some((u) => u.unitId === a.id));

  const handleAdd = (e: React.FormEvent) => {
    e.preventDefault();
    if (!chosenUnit) return;
    if (!baseUnit) {
      run(() => variantUnitService.setBase(productId, variantId, chosenUnit));
    } else {
      run(() => variantUnitService.add(productId, variantId, chosenUnit, Number(factor)));
    }
  };

  return (
    <section className="rms-card" style={{ marginTop: '16px' }} aria-label={`Units of ${sku}`}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '8px' }}>
        <h3 style={{ margin: 0 }}>Units of {sku}</h3>
        <button type="button" className="rms-button" onClick={onClose}>Close</button>
      </div>

      {error && <p className="rms-error" role="alert">{error}</p>}
      {units === null && !error && <p>Loading...</p>}

      {units && !baseUnit && (
        <p className="rms-muted">
          No base unit yet. Stock is counted in the base unit, so it can be set only once.
        </p>
      )}

      {units && units.length > 0 && (
        <div className="rms-table-wrap">
          <table className="rms-table">
            <thead>
              <tr>
                <th>Unit</th>
                <th>Equals</th>
                {canChange && <th>Actions</th>}
              </tr>
            </thead>
            <tbody>
              {units.map((u) => (
                <tr key={u.id}>
                  <td>
                    <strong>{u.code}</strong> {u.name}
                    {u.isBase && <span className="rms-muted"> (base unit)</span>}
                  </td>
                  <td>
                    {u.isBase ? (
                      'Stock is counted in this unit'
                    ) : editing?.id === u.id ? (
                      <>
                        1 {u.code} ={' '}
                        <input
                          aria-label={`Factor for ${u.code}`}
                          type="number"
                          min="0"
                          step="any"
                          value={editing.factor}
                          onChange={(e) => setEditing({ id: u.id, factor: e.target.value })}
                          style={{ width: '90px' }}
                        />{' '}
                        {baseUnit?.code}
                      </>
                    ) : (
                      `1 ${u.code} = ${u.factor} ${baseUnit?.code ?? ''}`
                    )}
                  </td>
                  {canChange && (
                    <td style={{ whiteSpace: 'nowrap' }}>
                      {!u.isBase && editing?.id === u.id && (
                        <>
                          <button
                            type="button"
                            className="rms-button rms-button-primary"
                            disabled={busy}
                            onClick={() => run(() => variantUnitService.changeFactor(productId, variantId, u.id, Number(editing.factor)))}
                          >
                            Save
                          </button>{' '}
                          <button type="button" className="rms-button" disabled={busy} onClick={() => setEditing(null)}>Cancel</button>
                        </>
                      )}
                      {!u.isBase && editing?.id !== u.id && (
                        <>
                          <button type="button" className="rms-button" disabled={busy} onClick={() => setEditing({ id: u.id, factor: String(u.factor) })}>
                            Change
                          </button>{' '}
                          <button
                            type="button"
                            className="rms-button"
                            disabled={busy}
                            onClick={() => run(() => variantUnitService.remove(productId, variantId, u.id))}
                          >
                            Remove
                          </button>
                        </>
                      )}
                    </td>
                  )}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {units && canChange && (
        <form className="rms-form" onSubmit={handleAdd} style={{ marginTop: '12px' }}>
          <label>
            {baseUnit ? 'Add another unit' : 'Base unit'}
            <select value={chosenUnit} onChange={(e) => setChosenUnit(e.target.value)} required>
              <option value="">Choose a unit...</option>
              {choices.map((c) => <option key={c.id} value={c.id}>{c.code} – {c.name}</option>)}
            </select>
          </label>
          {baseUnit && (
            <label>
              How many {baseUnit.code} in 1 of this unit
              <input type="number" min="0" step="any" value={factor} onChange={(e) => setFactor(e.target.value)} required placeholder="e.g. 12" />
            </label>
          )}
          <button type="submit" className="rms-button rms-button-primary" disabled={busy}>
            {baseUnit ? 'Add unit' : 'Set base unit'}
          </button>
          {choices.length === 0 && (
            <p className="rms-muted">No more active units. Add units on the Units page.</p>
          )}
        </form>
      )}
    </section>
  );
}
