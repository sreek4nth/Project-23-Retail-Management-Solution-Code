// W7-4 (GAP-W7-003): barcodes of one existing item. Owner and Manager add a barcode (type it or scan it into the
// box), correct a wrong one or remove it; everyone else only sees them. A barcode can sell in one of the item's
// units (the BOX barcode of a pack of 12 PCS). The server checks every rule again (unique, not a SKU, unit set).
import { useCallback, useEffect, useState } from 'react';
import { getApiError } from '../../api/apiError';
import { variantBarcodeService } from '../../services/catalog/variantBarcodeService';
import { variantUnitService } from '../../services/catalog/variantUnitService';
import type { VariantBarcode, VariantBarcodeInput, VariantUnit } from '../../types/units';

interface Props {
  productId: string;
  variantId: string;
  sku: string;
  canChange: boolean; // Owner or Manager
  onClose: () => void;
}

const empty = { barcode: '', unitId: '', note: '' };

export default function VariantBarcodesPanel({ productId, variantId, sku, canChange, onClose }: Props) {
  const [barcodes, setBarcodes] = useState<VariantBarcode[] | null>(null);
  const [units, setUnits] = useState<VariantUnit[]>([]);
  const [form, setForm] = useState(empty);
  const [editing, setEditing] = useState<{ id: string; barcode: string; unitId: string; note: string } | null>(null);
  const [removing, setRemoving] = useState<string | null>(null);
  const [error, setError] = useState('');
  const [saved, setSaved] = useState('');
  const [busy, setBusy] = useState(false);

  const load = useCallback(async () => {
    setError('');
    try {
      const [mine, itemUnits] = await Promise.all([
        variantBarcodeService.getAll(productId, variantId),
        variantUnitService.getAll(productId, variantId),
      ]);
      setBarcodes(mine.data);
      setUnits(itemUnits.data);
    } catch (err) {
      setError(getApiError(err).message);
    }
  }, [productId, variantId]);

  useEffect(() => {
    load();
  }, [load]);

  const baseUnit = units.find((u) => u.isBase);
  const packUnits = units.filter((u) => !u.isBase);
  const scansAs = (b: VariantBarcode) =>
    b.unitId ? `1 ${b.unitCode} (= ${b.factor} ${baseUnit?.code ?? ''})`.replace(/ \)$/, ')') : `1 ${baseUnit?.code ?? 'item'}`;
  const toInput = (v: { barcode: string; unitId: string; note: string }): VariantBarcodeInput => ({
    barcode: v.barcode.trim(),
    unitId: v.unitId || null,
    note: v.note.trim() || null,
  });

  // Runs one change; the answer is the item's barcodes again.
  const run = async (call: () => Promise<{ data: VariantBarcode[] }>, done: string) => {
    setBusy(true);
    setError('');
    setSaved('');
    try {
      const { data } = await call();
      setBarcodes(data);
      setForm(empty);
      setEditing(null);
      setRemoving(null);
      setSaved(done);
    } catch (err) {
      setError(getApiError(err).message);
    } finally {
      setBusy(false);
    }
  };

  const handleAdd = (e: React.FormEvent) => {
    e.preventDefault();
    if (!form.barcode.trim()) return;
    const input = toInput(form);
    run(() => variantBarcodeService.add(productId, variantId, input), `Barcode ${input.barcode} added.`);
  };

  const unitSelect = (value: string, onChange: (v: string) => void, label: string) => (
    <select aria-label={label} value={value} onChange={(e) => onChange(e.target.value)}>
      <option value="">1 {baseUnit?.code ?? 'item'} (base unit)</option>
      {packUnits.map((u) => (
        <option key={u.unitId} value={u.unitId}>1 {u.code} = {u.factor} {baseUnit?.code}</option>
      ))}
    </select>
  );

  return (
    <section className="rms-card" style={{ marginTop: '16px' }} aria-label={`Barcodes of ${sku}`}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '8px' }}>
        <h3 style={{ margin: 0 }}>Barcodes of {sku}</h3>
        <button type="button" className="rms-button" onClick={onClose}>Close</button>
      </div>
      <p className="rms-muted" style={{ margin: '6px 0' }}>
        The scanner finds this item by any of these barcodes or by its SKU. One barcode belongs to one item only.
      </p>

      {error && <p className="rms-error" role="alert">{error}</p>}
      {saved && !error && <p role="status" style={{ color: 'var(--rs-success, #15803d)' }}>{saved}</p>}
      {barcodes === null && !error && <p>Loading...</p>}
      {barcodes && barcodes.length === 0 && <p className="rms-muted">No barcode yet.</p>}

      {barcodes && barcodes.length > 0 && (
        <div className="rms-table-wrap">
          <table className="rms-table">
            <thead>
              <tr>
                <th>Barcode</th>
                <th>One scan adds</th>
                <th>Note</th>
                {canChange && <th>Actions</th>}
              </tr>
            </thead>
            <tbody>
              {barcodes.map((b) => (
                <tr key={b.id}>
                  {editing?.id === b.id ? (
                    <>
                      <td>
                        <input aria-label={`Correct barcode ${b.barcode}`} value={editing.barcode}
                          onChange={(e) => setEditing({ ...editing, barcode: e.target.value })} />
                      </td>
                      <td>{unitSelect(editing.unitId, (v) => setEditing({ ...editing, unitId: v }), `Unit for ${b.barcode}`)}</td>
                      <td>
                        <input aria-label={`Note for ${b.barcode}`} value={editing.note} maxLength={200}
                          onChange={(e) => setEditing({ ...editing, note: e.target.value })} />
                      </td>
                    </>
                  ) : (
                    <>
                      <td style={{ fontFamily: 'monospace' }}>{b.barcode}</td>
                      <td>{scansAs(b)}</td>
                      <td>{b.note ?? '-'}</td>
                    </>
                  )}
                  {canChange && (
                    <td style={{ whiteSpace: 'nowrap' }}>
                      {editing?.id === b.id ? (
                        <>
                          <button type="button" className="rms-button rms-button-primary" disabled={busy || !editing.barcode.trim()}
                            onClick={() => run(() => variantBarcodeService.correct(productId, variantId, b.id, toInput(editing)), `Barcode corrected to ${editing.barcode.trim()}.`)}>
                            Save
                          </button>{' '}
                          <button type="button" className="rms-button" disabled={busy} onClick={() => setEditing(null)}>Cancel</button>
                        </>
                      ) : removing === b.id ? (
                        <>
                          <button type="button" className="rms-button" disabled={busy}
                            onClick={() => run(() => variantBarcodeService.remove(productId, variantId, b.id), `Barcode ${b.barcode} removed.`)}>
                            Yes, remove {b.barcode}
                          </button>{' '}
                          <button type="button" className="rms-button" disabled={busy} onClick={() => setRemoving(null)}>Keep</button>
                        </>
                      ) : (
                        <>
                          <button type="button" className="rms-button" disabled={busy}
                            onClick={() => { setRemoving(null); setEditing({ id: b.id, barcode: b.barcode, unitId: b.unitId ?? '', note: b.note ?? '' }); }}>
                            Correct
                          </button>{' '}
                          <button type="button" className="rms-button" disabled={busy}
                            onClick={() => { setEditing(null); setRemoving(b.id); }}>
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

      {barcodes && canChange && (
        <form className="rms-form" onSubmit={handleAdd} style={{ marginTop: '12px' }}>
          <label>
            New barcode (type it or scan it here)
            <input aria-label="New barcode" value={form.barcode} maxLength={100} autoComplete="off"
              onChange={(e) => setForm({ ...form, barcode: e.target.value })} placeholder="e.g. 8901234567890" />
          </label>
          <label>
            One scan adds
            {unitSelect(form.unitId, (v) => setForm({ ...form, unitId: v }), 'Unit of the new barcode')}
          </label>
          <label>
            Note (optional)
            <input aria-label="Note of the new barcode" value={form.note} maxLength={200}
              onChange={(e) => setForm({ ...form, note: e.target.value })} placeholder="e.g. new pack from the maker" />
          </label>
          <button type="submit" className="rms-button rms-button-primary" disabled={busy || !form.barcode.trim()}>
            Add barcode
          </button>
          {packUnits.length === 0 && (
            <p className="rms-muted">To add a barcode for a pack (for example a BOX), add that unit under Units first.</p>
          )}
        </form>
      )}
    </section>
  );
}
