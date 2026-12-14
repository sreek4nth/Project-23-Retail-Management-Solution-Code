// src/pages/purchaseOrders/PurchaseOrdersPage.tsx
// Phase 9 — Purchase order list with status/supplier filters.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.
// Phase 10.1 Responsive Review: table wrapped in horizontal-scroll container,
// headers/cells set to nowrap so "Sharma Textiles Pvt Ltd" and similar long
// values don't wrap onto multiple lines at narrow widths. Logic unchanged.

import { useEffect, useState, useCallback } from 'react';
import { useNavigate } from 'react-router-dom';
import { purchaseOrderService } from '../../services/purchaseOrders/purchaseOrderService';
import { supplierService } from '../../services/supplier/supplierService';
import { PurchaseOrderStatusBadge } from '../../components/purchaseOrders/PurchaseOrderStatusBadge';
import type { PurchaseOrderListItem, PurchaseOrderStatus } from '../../types/purchaseOrder';
import type { SupplierListItem } from '../../types/supplier';

const STATUS_OPTIONS: (PurchaseOrderStatus | 'all')[] = [
  'all', 'Draft', 'Submitted', 'Approved', 'Cancelled', 'Closed',
];

export default function PurchaseOrdersPage() {
  const navigate = useNavigate();

  const [orders, setOrders]     = useState<PurchaseOrderListItem[]>([]);
  const [suppliers, setSuppliers] = useState<SupplierListItem[]>([]);
  const [loading, setLoading]   = useState(true);
  const [error, setError]       = useState<string | null>(null);

  const [statusFilter, setStatusFilter]     = useState<PurchaseOrderStatus | 'all'>('all');
  const [supplierFilter, setSupplierFilter] = useState('');

  const loadOrders = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const data = await purchaseOrderService.getAll({
        status:     statusFilter === 'all' ? undefined : statusFilter,
        supplierId: supplierFilter || undefined,
      });
      setOrders(data);
    } catch {
      setError('Failed to load purchase orders.');
    } finally {
      setLoading(false);
    }
  }, [statusFilter, supplierFilter]);

  useEffect(() => { loadOrders(); }, [loadOrders]);

  useEffect(() => {
    supplierService.getAll({ isActive: true }).then(setSuppliers).catch(() => {});
  }, []);

  const inputStyle: React.CSSProperties = {
    padding: '8px 12px',
    border: '1px solid var(--rs-neutral-300)',
    borderRadius: 'var(--rs-radius)',
    fontSize: '14px',
    outline: 'none',
    background: 'var(--rs-white)',
    color: 'var(--rs-neutral-900)',
  };

  const thStyle: React.CSSProperties = {
    padding: '12px 16px', textAlign: 'left', fontSize: '12px', fontWeight: '600',
    color: 'var(--rs-neutral-600)', textTransform: 'uppercase', letterSpacing: '0.05em',
    borderBottom: '1px solid var(--rs-neutral-300)', whiteSpace: 'nowrap',
  };

  return (
    <div style={{ padding: '32px' }}>

      {/* ── Header ── */}
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', marginBottom: '24px' }}>
        <div>
          <h2 style={{ fontSize: '22px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: '0 0 4px 0' }}>
            Purchase Orders
          </h2>
          <p style={{ fontSize: '14px', color: 'var(--rs-neutral-600)', margin: 0 }}>
            Create, approve, and track purchase orders from your suppliers.
          </p>
        </div>
        <button
          onClick={() => navigate('/purchase-orders/new')}
          style={{ padding: '8px 18px', background: 'var(--rs-primary)', color: 'var(--rs-white)', border: 'none', borderRadius: 'var(--rs-radius)', fontSize: '14px', fontWeight: '500', cursor: 'pointer' }}
        >
          + New Purchase Order
        </button>
      </div>

      {/* ── Filter bar ── */}
      <div style={{ display: 'flex', gap: '10px', flexWrap: 'wrap', marginBottom: '20px' }}>
        <select value={statusFilter} onChange={e => setStatusFilter(e.target.value as PurchaseOrderStatus | 'all')} style={inputStyle}>
          {STATUS_OPTIONS.map(s => (
            <option key={s} value={s}>{s === 'all' ? 'All statuses' : s}</option>
          ))}
        </select>
        <select value={supplierFilter} onChange={e => setSupplierFilter(e.target.value)} style={{ ...inputStyle, minWidth: '200px' }}>
          <option value="">All suppliers</option>
          {suppliers.map(s => (
            <option key={s.supplierId} value={s.supplierId}>{s.name}</option>
          ))}
        </select>
      </div>

      {/* ── Content ── */}
      {loading && <p style={{ color: 'var(--rs-neutral-600)', fontSize: '14px' }}>Loading purchase orders…</p>}
      {error   && <p style={{ color: 'var(--rs-danger)', fontSize: '14px' }}>{error}</p>}

      {!loading && !error && orders.length === 0 && (
        <div style={{ textAlign: 'center', padding: '48px', color: 'var(--rs-neutral-600)' }}>
          <p style={{ fontSize: '16px', margin: '0 0 8px 0' }}>No purchase orders found.</p>
          <p style={{ fontSize: '14px', margin: 0 }}>
            {statusFilter !== 'all' || supplierFilter ? 'Try changing the filters.' : 'Create your first purchase order to get started.'}
          </p>
        </div>
      )}

      {!loading && !error && orders.length > 0 && (
        <div style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', overflow: 'hidden' }}>
          {/* Scrolls horizontally on narrow viewports instead of wrapping columns */}
          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', minWidth: '860px', borderCollapse: 'collapse' }}>
              <thead>
                <tr style={{ background: 'var(--rs-neutral-100)' }}>
                  {['PO Number', 'Supplier', 'Order Date', 'Expected Delivery', 'Lines', 'Total Expected', 'Status'].map(h => (
                    <th key={h} style={thStyle}>
                      {h}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {orders.map((po, i) => (
                  <tr
                    key={po.purchaseOrderId}
                    style={{ borderBottom: i < orders.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none', cursor: 'pointer' }}
                    onClick={() => navigate(`/purchase-orders/${po.purchaseOrderId}`)}
                  >
                    <td style={{ padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-600)', fontFamily: 'monospace', whiteSpace: 'nowrap' }}>
                      {po.poNumber}
                    </td>
                    <td style={{ padding: '12px 16px', fontSize: '14px', fontWeight: '500', color: 'var(--rs-neutral-900)', whiteSpace: 'nowrap' }}>
                      {po.supplierName}
                    </td>
                    <td style={{ padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-900)', whiteSpace: 'nowrap' }}>
                      {new Date(po.orderDate).toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' })}
                    </td>
                    <td style={{ padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-900)', whiteSpace: 'nowrap' }}>
                      {po.expectedDeliveryDate
                        ? new Date(po.expectedDeliveryDate).toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' })
                        : '—'}
                    </td>
                    <td style={{ padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-900)', whiteSpace: 'nowrap' }}>
                      {po.lineItemCount}
                    </td>
                    <td style={{ padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-900)', whiteSpace: 'nowrap' }}>
                      ₹{po.totalExpectedCost.toLocaleString('en-IN', { minimumFractionDigits: 2 })}
                    </td>
                    <td style={{ padding: '12px 16px', whiteSpace: 'nowrap' }}>
                      <PurchaseOrderStatusBadge status={po.status} />
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
    </div>
  );
}