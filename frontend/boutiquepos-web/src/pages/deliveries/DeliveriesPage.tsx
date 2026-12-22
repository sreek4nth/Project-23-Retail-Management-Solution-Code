// W4 slice 6 (NR-03, NR-14, OPS-08; W4-01, W4-04): cross-shop delivery.
// Top: arrange a delivery for a bill of your shop from another shop of the same legal entity.
// Below: the delivery list of the shops you can see (bill, billing shop, place, customer contact, items and
// quantities only; no prices). Staff of the supplying shop mark Delivered or a failed attempt (it stays pending);
// an owner/manager of the billing shop can cancel a pending one. The server checks every rule again.
import { useCallback, useEffect, useRef, useState } from 'react';
import { DeniedNotice, LoadingNotice, ScrollBox, UncertainNotice } from '../../components/common/StateNotices';
import { UncertainResult } from '../../services/operations/operationKey';
import { deliveriesService } from '../../services/deliveries/deliveriesService';
import type { DeliverableBill, DeliveryPlace, DeliveryState, DeliveryTask } from '../../types/deliveries';
import { getApiError } from '../../api/apiError';

const box: React.CSSProperties = { border: '1px solid var(--rs-neutral-200)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', marginBottom: '12px', background: 'var(--rs-white)' };
const input: React.CSSProperties = { border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '6px 10px', fontSize: '14px' };
const time = (iso: string) => new Date(iso).toLocaleString('en-IN', { dateStyle: 'medium', timeStyle: 'short' });
const STATE_TEXT: Record<DeliveryState, string> = { Pending: 'Pending', Delivered: 'Delivered', Cancelled: 'Cancelled' };

function NewDelivery({ onCreated }: { onCreated: () => void }) {
  const [number, setNumber] = useState('');
  const [bill, setBill] = useState<DeliverableBill | null>(null);
  const [places, setPlaces] = useState<DeliveryPlace[]>([]);
  const [placeKey, setPlaceKey] = useState('');
  const [qty, setQty] = useState<Record<string, string>>({});
  const [address, setAddress] = useState('');
  const [note, setNote] = useState('');
  const [error, setError] = useState('');
  const [message, setMessage] = useState('');
  const [busy, setBusy] = useState(false);
  const [uncertainKey, setUncertainKey] = useState('');

  const find = async () => {
    setError(''); setMessage(''); setBill(null);
    if (!number.trim()) { setError('Enter the bill number.'); return; }
    try {
      const b = await deliveriesService.bill(number.trim());
      setBill(b);
      setQty(Object.fromEntries(b.lines.map(l => [l.saleItemId, l.remaining > 0 ? String(l.remaining) : ''])));
      const p = await deliveriesService.places(b.saleId);
      setPlaces(p);
      setPlaceKey(p[0] ? `${p[0].kind}:${p[0].locationId}` : '');
    } catch (err) { setError(getApiError(err, 'Could not find that bill.').message); }
  };

  const create = async () => {
    if (!bill) return;
    const place = places.find(p => `${p.kind}:${p.locationId}` === placeKey);
    if (!place) { setError('Choose the shop or godown that gives the goods.'); return; }
    const lines = bill.lines
      .map(l => ({ saleItemId: l.saleItemId, quantity: Number(qty[l.saleItemId] || 0), remaining: l.remaining, name: l.productName }))
      .filter(l => l.quantity > 0);
    if (lines.length === 0) { setError('Enter a quantity for at least one item.'); return; }
    const over = lines.find(l => l.quantity > l.remaining);
    if (over) { setError(`${over.name}: only ${over.remaining} is still to be delivered.`); return; }
    setBusy(true); setError(''); setUncertainKey('');
    try {
      const task = await deliveriesService.create({
        saleId: bill.saleId, supplyingKind: place.kind, supplyingLocationId: place.locationId,
        lines: lines.map(l => ({ saleItemId: l.saleItemId, quantity: l.quantity })),
        deliveryAddress: address.trim() || undefined, note: note.trim() || undefined,
      });
      setMessage(`Delivery ${task.taskNumber} created for bill ${task.invoiceNumber}.`);
      setBill(null); setNumber(''); setAddress(''); setNote('');
      onCreated();
    } catch (err) {
      if (err instanceof UncertainResult) { setUncertainKey(err.operationKey); onCreated(); }
      else setError(getApiError(err, 'Could not create the delivery.').message);
    }
    finally { setBusy(false); }
  };

  return (
    <div style={box} data-testid="new-delivery">
      <h3 style={{ fontSize: '15px', margin: '0 0 8px 0' }}>Deliver a bill from another shop</h3>
      <form style={{ display: 'flex', gap: '8px', alignItems: 'center', flexWrap: 'wrap' }} onSubmit={e => { e.preventDefault(); void find(); }}>
        <input aria-label="Bill number" placeholder="Bill number" value={number} onChange={e => setNumber(e.target.value)} style={input} />
        <button type="submit">Find bill</button>
      </form>
      {error && <p role="alert" style={{ color: 'var(--rs-danger)', fontSize: '13px' }}>{error}</p>}
      {message && <p role="status" style={{ color: 'var(--rs-success)', fontSize: '13px' }}>{message}</p>}
      {uncertainKey && <UncertainNotice operationKey={uncertainKey} />}
      {bill && (
        <div style={{ marginTop: '10px' }}>
          <p style={{ fontSize: '13px', margin: '0 0 6px 0' }}>Bill <strong>{bill.invoiceNumber}</strong> · {bill.customerName ?? 'No customer name'} {bill.customerMobile ?? ''}</p>
          {places.length === 0 ? (
            <p style={{ fontSize: '13px' }}>There is no other shop of the same legal entity. A delivery from a shop of another entity needs the customer's decision DEC-01.</p>
          ) : (
            <>
              <label style={{ fontSize: '13px' }}>Goods given from{' '}
                <select aria-label="Goods given from" value={placeKey} onChange={e => setPlaceKey(e.target.value)} style={input}>
                  {places.map(p => <option key={`${p.kind}:${p.locationId}`} value={`${p.kind}:${p.locationId}`}>{p.label}</option>)}
                </select>
              </label>
              <ScrollBox><table className="rms-data-table" style={{ width: '100%', fontSize: '13px', borderCollapse: 'collapse', marginTop: '8px' }}>
                <thead><tr style={{ textAlign: 'left' }}><th>Item</th><th>Sold</th><th>On deliveries</th><th>Returned</th><th>Left</th><th>Deliver now</th></tr></thead>
                <tbody>
                  {bill.lines.map(l => (
                    <tr key={l.saleItemId} style={{ borderTop: '1px solid var(--rs-neutral-200)' }}>
                      <td>{l.productName} <span style={{ color: 'var(--rs-neutral-600)' }}>{l.sku}</span></td>
                      <td>{l.sold}</td><td>{l.onDeliveries}</td><td>{l.returned}</td><td>{l.remaining}</td>
                      <td><input aria-label={`Deliver ${l.productName}`} inputMode="decimal" value={qty[l.saleItemId] ?? ''} disabled={l.remaining <= 0}
                        onChange={e => setQty({ ...qty, [l.saleItemId]: e.target.value })} style={{ width: '80px' }} /></td>
                    </tr>
                  ))}
                </tbody>
              </table></ScrollBox>
              <div style={{ display: 'flex', gap: '8px', marginTop: '8px', flexWrap: 'wrap' }}>
                <input aria-label="Delivery address" placeholder="Delivery address" value={address} onChange={e => setAddress(e.target.value)} style={{ ...input, width: '300px' }} />
                <input aria-label="Delivery note" placeholder="Note" value={note} onChange={e => setNote(e.target.value)} style={{ ...input, width: '200px' }} />
                <button type="button" disabled={busy} onClick={() => void create()}>Create delivery</button>
              </div>
            </>
          )}
        </div>
      )}
    </div>
  );
}

function TaskCard({ task, onChanged }: { task: DeliveryTask; onChanged: () => void }) {
  const [step, setStep] = useState<'delivered' | 'failed' | 'cancel' | null>(null);
  const [text, setText] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const [uncertainKey, setUncertainKey] = useState('');

  const save = async () => {
    if (!step) return;
    if (step !== 'delivered' && text.trim().length < 3) { setError('Give the reason.'); return; }
    setBusy(true); setError(''); setUncertainKey('');
    try { await deliveriesService.step(task.deliveryTaskId, step, text.trim()); setStep(null); setText(''); onChanged(); }
    catch (err) {
      if (err instanceof UncertainResult) setUncertainKey(err.operationKey);
      else setError(getApiError(err, 'Could not save.').message);
    }
    finally { setBusy(false); }
  };

  return (
    <div style={box} data-testid={`delivery-${task.taskNumber}`}>
      <div style={{ display: 'flex', justifyContent: 'space-between', flexWrap: 'wrap', gap: '6px' }}>
        <strong>{task.taskNumber} · bill {task.invoiceNumber}</strong>
        <span data-testid="delivery-state" style={{ fontWeight: 600 }}>
          {STATE_TEXT[task.state]}{task.state === 'Pending' && task.failedAttempts > 0 ? ` · ${task.failedAttempts} failed attempt(s): ${task.lastFailureReason}` : ''}
        </span>
      </div>
      <p style={{ fontSize: '13px', margin: '4px 0' }}>
        Billed at {task.issuingShop} ({task.issuingLegalEntity}) · Goods from {task.supplyingPlace}
      </p>
      <p style={{ fontSize: '13px', margin: '4px 0' }}>
        {task.customerName ?? '—'} {task.customerMobile ?? ''}{task.deliveryAddress ? ` · ${task.deliveryAddress}` : ''}{task.note ? ` · ${task.note}` : ''}
      </p>
      <ul style={{ fontSize: '13px', margin: '4px 0', paddingLeft: '18px' }}>
        {task.lines.map(l => <li key={l.saleItemId}>{l.productName} ({l.sku}) × {l.quantity}{l.unitCode ? ` (bill unit ${l.unitCode})` : ''}</li>)}
      </ul>
      {task.state === 'Delivered' && <p style={{ fontSize: '13px', margin: '4px 0' }}>Delivered {task.deliveredAt ? time(task.deliveredAt) : ''}{task.receivedBy ? ` · Received by: ${task.receivedBy}` : ''}</p>}
      {/* W4 slice 9a (F-05): earlier failed attempts stay visible after the delivery is done or cancelled. */}
      {task.state !== 'Pending' && task.failedAttempts > 0 && (
        <p style={{ fontSize: '12px', margin: '2px 0', color: 'var(--rs-neutral-600)' }} data-testid="delivery-failed-history">
          Before: {task.failedAttempts} failed attempt(s), last: {task.lastFailureReason}
        </p>
      )}
      {task.state === 'Cancelled' && <p style={{ fontSize: '13px', margin: '4px 0' }}>Cancelled: {task.cancelReason}</p>}
      {error && <p role="alert" style={{ color: 'var(--rs-danger)', fontSize: '13px' }}>{error}</p>}
      {uncertainKey && <UncertainNotice operationKey={uncertainKey} onCheck={onChanged} />}
      {step ? (
        <form style={{ display: 'flex', gap: '6px', marginTop: '6px', flexWrap: 'wrap' }} onSubmit={e => { e.preventDefault(); void save(); }}
          onKeyDown={e => { if (e.key === 'Escape') { setStep(null); setText(''); setError(''); } }}>
          <input autoFocus aria-label={step === 'delivered' ? 'Received by' : 'Reason'} placeholder={step === 'delivered' ? 'Received by (optional)' : 'Reason'}
            value={text} onChange={e => setText(e.target.value)} style={{ ...input, width: '240px' }} />
          <button type="submit" disabled={busy}>Save</button>
          <button type="button" disabled={busy} onClick={() => { setStep(null); setText(''); setError(''); }}>Back</button>
        </form>
      ) : (
        <div style={{ display: 'flex', gap: '6px', marginTop: '6px' }}>
          {task.canDeliver && <button type="button" onClick={() => setStep('delivered')}>Mark delivered</button>}
          {task.canDeliver && <button type="button" onClick={() => setStep('failed')}>Could not deliver</button>}
          {task.canCancel && <button type="button" onClick={() => setStep('cancel')}>Cancel delivery</button>}
        </div>
      )}
    </div>
  );
}

export default function DeliveriesPage() {
  const [state, setState] = useState<DeliveryState | ''>('Pending');
  const [tasks, setTasks] = useState<DeliveryTask[] | null>(null);
  const [error, setError] = useState('');
  const [denied, setDenied] = useState('');
  const request = useRef(0);

  // W4 slice 8 (UX-05): an older answer for another filter is ignored; the list is cleared while loading.
  const load = useCallback(async () => {
    const mine = ++request.current;
    setError(''); setDenied('');
    try {
      const t = await deliveriesService.list(state || undefined);
      if (mine === request.current) setTasks(t);
    } catch (err) {
      if (mine !== request.current) return;
      setTasks([]);
      const info = getApiError(err, 'Could not load the deliveries.');
      if (info.status === 403) setDenied(info.message); else setError(info.message);
    }
  }, [state]);
  useEffect(() => { setTasks(null); void load(); }, [load]);

  return (
    <div style={{ padding: '32px', maxWidth: '900px' }}>
      <h2 style={{ fontSize: '22px', fontWeight: 700, margin: '0 0 6px 0' }}>Deliveries between shops</h2>
      <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '0 0 16px 0' }}>
        A bill made at one shop, with the goods given from another shop of the same legal entity. The bill and the payment stay with the shop that made the bill.
      </p>
      <NewDelivery onCreated={() => void load()} />
      <div style={{ display: 'flex', gap: '8px', alignItems: 'center', margin: '8px 0' }}>
        <label style={{ fontSize: '13px' }}>Show{' '}
          <select aria-label="Show deliveries" value={state} onChange={e => setState(e.target.value as DeliveryState | '')} style={input}>
            <option value="Pending">Pending</option><option value="Delivered">Delivered</option><option value="Cancelled">Cancelled</option><option value="">All</option>
          </select>
        </label>
      </div>
      {error && <p role="alert" style={{ color: 'var(--rs-danger)', fontSize: '13px' }}>{error}</p>}
      {denied && <DeniedNotice message={denied} />}
      {tasks === null && !error && !denied && <LoadingNotice what="the deliveries" />}
      {tasks && tasks.length === 0 && !denied && <p style={{ fontSize: '13px' }}>No deliveries in this list. A bill of your shop can be delivered from another shop above.</p>}
      {tasks?.map(t => <TaskCard key={t.deliveryTaskId} task={t} onChanged={() => void load()} />)}
    </div>
  );
}
