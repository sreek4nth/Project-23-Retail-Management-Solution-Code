import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { inventoryService } from '../../services/inventory/inventoryService';
import type { InventoryValuation } from '../../types/inventory';
import { useAuth } from '../../auth/useAuth';

export default function InventoryDashboardPage() {
  const navigate = useNavigate();
  // W5.1-0a (GAP-W5-001): the whole-business valuation and ledger are for users who see every shop (and cost).
  const { user } = useAuth();
  const wholeBusiness = user?.role === 'BoutiqueOwner' || user?.role === 'SuperAdmin';
  const [valuation, setValuation] = useState<InventoryValuation | null>(null);
  const [lowStockCount, setLowStockCount] = useState(0);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    Promise.all([
      wholeBusiness ? inventoryService.getValuation() : Promise.resolve(null),
      inventoryService.getLowStock(),
    ])
      .then(([val, lowStock]) => {
        setValuation(val);
        setLowStockCount(lowStock.length);
      })
      .catch(() => setError('Failed to load inventory summary.'))
      .finally(() => setLoading(false));
  }, [wholeBusiness]);

  const card = (
    title: string,
    value: string,
    sub: string,
    onClick: () => void,
    accent = 'var(--rs-primary)',
  ) => (
    <div
      onClick={onClick}
      style={{
        background: 'var(--rs-white)',
        border: '1px solid var(--rs-neutral-300)',
        borderRadius: 'var(--rs-radius)',
        padding: '20px',
        cursor: 'pointer',
        transition: 'box-shadow 0.15s',
        borderLeft: `4px solid ${accent}`,
      }}
      onMouseEnter={e => (e.currentTarget.style.boxShadow = '0 4px 12px rgba(0,0,0,0.08)')}
      onMouseLeave={e => (e.currentTarget.style.boxShadow = 'none')}
    >
      <p style={{ fontSize: '12px', fontWeight: '600', color: 'var(--rs-neutral-600)', textTransform: 'uppercase', margin: '0 0 8px 0' }}>{title}</p>
      <p style={{ fontSize: '28px', fontWeight: 'bold', color: 'var(--rs-neutral-900)', margin: '0 0 4px 0' }}>{value}</p>
      <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: 0 }}>{sub}</p>
    </div>
  );

  return (
    <div style={{ padding: '32px', maxWidth: '900px' }}>
      <h2 style={{ fontSize: '22px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: '0 0 24px 0' }}>Inventory</h2>

      {error && (
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', color: 'var(--rs-danger)', marginBottom: '16px' }}>
          {error}
        </div>
      )}

      {loading ? (
        <p style={{ color: 'var(--rs-neutral-600)' }}>Loading inventory summary...</p>
      ) : (
        <>
          <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '16px', marginBottom: '24px' }}>
            {wholeBusiness && card(
              'Total Inventory Value',
              `₹${(valuation?.totalInventoryValue ?? 0).toLocaleString('en-IN', { minimumFractionDigits: 2 })}`,
              `${valuation?.totalSkus ?? 0} SKUs · ${valuation?.totalUnits ?? 0} units`,
              () => navigate('/inventory/valuation'),
              'var(--rs-primary)',
            )}
            {card(
              'Low Stock Alerts',
              String(lowStockCount),
              lowStockCount === 0 ? 'All stock levels healthy' : 'Variants below threshold',
              () => navigate('/inventory/low-stock'),
              lowStockCount > 0 ? 'var(--rs-warning)' : 'var(--rs-success)',
            )}
            {card(
              'Stock Entry',
              '+',
              'Record incoming stock',
              () => navigate('/inventory/stock-entry'),
              'var(--rs-primary)',
            )}
            {card(
              'Stock Adjustment',
              '±',
              'Damage, loss, corrections',
              () => navigate('/inventory/adjustment'),
              'var(--rs-danger)',
            )}
          </div>

          <div style={{ display: 'flex', gap: '12px' }}>
            <button
              onClick={() => navigate('/inventory/current-stock')}
              style={{ padding: '8px 16px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', color: 'var(--rs-neutral-900)', fontSize: '14px', cursor: 'pointer' }}
            >
              View current stock
            </button>
            {wholeBusiness && <button
              onClick={() => navigate('/inventory/ledger')}
              style={{ padding: '8px 16px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', color: 'var(--rs-neutral-900)', fontSize: '14px', cursor: 'pointer' }}
            >
              View ledger
            </button>}
          </div>
        </>
      )}
    </div>
  );
}