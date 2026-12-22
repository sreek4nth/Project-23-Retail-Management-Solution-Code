// W4 slice 1 (NR-16, NR-17): totals per legal entity (each shop's books belong to one entity).
// "All entities" is the consolidated total; every ledger row is counted once, so the entity
// totals add up to it. Clicking an entity shows that entity's rows only.

import type { EntityTotal } from '../../types/reports';

const fmt = (n: number) => '₹' + n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

interface Props {
  entities: EntityTotal[];
  consolidated: number;
  selected: string | null;
  onSelect: (legalEntityId: string | null) => void;
}

export default function EntityTotals({ entities, consolidated, selected, onSelect }: Props) {
  if (entities.length <= 1 && selected === null) return null; // one entity: nothing to split
  const chip = (active: boolean) => ({
    border: `1px solid ${active ? 'var(--rs-primary, #0f5c6e)' : 'var(--rs-neutral-300)'}`,
    background: active ? 'var(--rs-primary-bg, #e6f1f4)' : 'var(--rs-neutral-0, #fff)',
    borderRadius: 'var(--rs-radius)', padding: '8px 12px', fontSize: '13px', cursor: 'pointer', textAlign: 'left' as const,
  });
  return (
    <div data-testid="entity-totals" style={{ display: 'flex', flexWrap: 'wrap', gap: '8px', marginBottom: '16px' }}>
      <button type="button" style={chip(selected === null)} aria-pressed={selected === null} onClick={() => onSelect(null)}>
        All entities (consolidated)<br /><strong>{fmt(consolidated)}</strong>
      </button>
      {entities.map(e => (
        <button key={e.legalEntityId ?? 'none'} type="button" style={chip(selected === e.legalEntityId)}
          aria-pressed={selected === e.legalEntityId} disabled={!e.legalEntityId}
          onClick={() => e.legalEntityId && onSelect(e.legalEntityId)}>
          {e.name}<br /><strong>{fmt(e.total)}</strong>
        </button>
      ))}
    </div>
  );
}
