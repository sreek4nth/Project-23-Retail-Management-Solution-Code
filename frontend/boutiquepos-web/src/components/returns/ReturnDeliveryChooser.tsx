// W4 slice 7 (NR-10, NR-14; W4-06): for a bill whose goods were given from another shop, choose the delivery the
// return belongs to and where the goods go back (by default the place that gave them). Shown only when the bill
// has a delivered delivery. The server checks the quantities, the legal entity (DEC-01) and the permissions.
import { useEffect, useState } from 'react';
import { deliveriesService } from '../../services/deliveries/deliveriesService';
import type { DeliveryPlace, DeliveryTask } from '../../types/deliveries';

export interface ReturnDeliveryChoice { deliveryTaskId?: string; returnLocationKind?: 'Shop' | 'Godown'; returnLocationId?: string }

export default function ReturnDeliveryChooser({ saleId, value, onChange }: { saleId: string; value: ReturnDeliveryChoice; onChange: (v: ReturnDeliveryChoice) => void }) {
  const [tasks, setTasks] = useState<DeliveryTask[]>([]);
  const [places, setPlaces] = useState<DeliveryPlace[]>([]);

  useEffect(() => {
    let cancelled = false;
    deliveriesService.list('Delivered', saleId).then(t => { if (!cancelled) setTasks(t); }).catch(() => setTasks([]));
    deliveriesService.places(saleId).then(p => { if (!cancelled) setPlaces(p); }).catch(() => setPlaces([]));
    return () => { cancelled = true; };
  }, [saleId]);

  if (tasks.length === 0) return null;
  const placeKey = value.returnLocationId ? `${value.returnLocationKind}:${value.returnLocationId}` : '';
  return (
    <div data-testid="return-delivery" style={{ border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', fontSize: '13px', display: 'flex', gap: '16px', flexWrap: 'wrap' }}>
      <label>Goods given by a delivery{' '}
        <select aria-label="Delivery of this return" value={value.deliveryTaskId ?? ''}
          onChange={e => onChange({ ...value, deliveryTaskId: e.target.value || undefined })}>
          <option value="">Not from a delivery</option>
          {tasks.map(t => <option key={t.deliveryTaskId} value={t.deliveryTaskId}>{t.taskNumber} · from {t.supplyingPlace}</option>)}
        </select>
      </label>
      <label>Goods go back to{' '}
        <select aria-label="Goods go back to" value={placeKey}
          onChange={e => {
            const p = places.find(x => `${x.kind}:${x.locationId}` === e.target.value);
            onChange({ ...value, returnLocationKind: p?.kind, returnLocationId: p?.locationId });
          }}>
          <option value="">{value.deliveryTaskId ? 'The place that gave them' : 'This shop'}</option>
          {places.map(p => <option key={`${p.kind}:${p.locationId}`} value={`${p.kind}:${p.locationId}`}>{p.label}</option>)}
        </select>
      </label>
    </div>
  );
}
