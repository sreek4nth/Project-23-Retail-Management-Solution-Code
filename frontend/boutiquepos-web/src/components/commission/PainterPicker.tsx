// W5 slice 1 (NR-19): the counter names the painter who brought the bill (optional). The link is saved right
// after the bill is posted; it never changes the bill. Commission (if any rule is in force) is worked out later
// from the posted bill.
import { useEffect, useState } from 'react';
import { commissionService } from '../../services/commission/commissionService';
import type { PainterItem } from '../../types/commission';

export default function PainterPicker({ value, onChange, disabled }: { value: string; onChange: (painterId: string, name: string) => void; disabled?: boolean }) {
  const [painters, setPainters] = useState<PainterItem[]>([]);
  useEffect(() => {
    let stale = false;
    commissionService.painters().then((p) => { if (!stale) setPainters(p.filter((x) => x.isActive)); }).catch(() => { if (!stale) setPainters([]); });
    return () => { stale = true; };
  }, []);
  if (painters.length === 0) return null;
  return (
    <label style={{ display: 'flex', alignItems: 'center', gap: '6px', fontSize: '13px' }} data-testid="pos-painter">
      Painter
      <select value={value} disabled={disabled} aria-label="Painter (optional)"
        onChange={(e) => onChange(e.target.value, painters.find((p) => p.painterId === e.target.value)?.name ?? '')}>
        <option value="">None</option>
        {painters.map((p) => <option key={p.painterId} value={p.painterId}>{p.name}</option>)}
      </select>
    </label>
  );
}
