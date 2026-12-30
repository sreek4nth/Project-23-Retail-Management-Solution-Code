// src/pages/purchaseOrders/PurchaseOrdersPage.tsx
// Phase 9 — Purchase order list with status/supplier filters.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.
// Phase 10.1 Responsive Review: table wrapped in horizontal-scroll container,
// headers/cells set to nowrap so "Sharma Textiles Pvt Ltd" and similar long
// values don't wrap onto multiple lines at narrow widths. Logic unchanged.

import { useEffect, useState, useCallback } from 'react';
import { Link, useNavigate } from 'react-router-dom';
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

  const day = (d: string) => new Date(d).toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' });

  // P3 (productization): the design package's layout (head with the purchase screens as buttons, filters, one
  // table); rebuilt here. The PO number is now a link, so a row also opens from the keyboard.
  return (
    <div className="ui-page rms-po-list">
      <div className="ui-head">
        <div>
          <h1 className="ui-title">Purchase orders</h1>
          <p className="ui-sub">Create, approve, and track purchase orders from your suppliers.</p>
        </div>
        <div className="ui-actions">
          <Link className="ui-button" to="/supplier-documents">Supplier documents</Link>
          <Link className="ui-button" to="/purchases/direct">+ Direct purchase</Link>
          <button type="button" className="ui-button is-primary" onClick={() => navigate('/purchase-orders/new')}>+ New Purchase Order</button>
        </div>
      </div>

      <div className="ui-filters">
        <label>Status
          <select value={statusFilter} onChange={e => setStatusFilter(e.target.value as PurchaseOrderStatus | 'all')}>
            {STATUS_OPTIONS.map(s => (
              <option key={s} value={s}>{s === 'all' ? 'All statuses' : s}</option>
            ))}
          </select>
        </label>
        <label>Supplier
          <select value={supplierFilter} onChange={e => setSupplierFilter(e.target.value)} style={{ minWidth: '200px' }}>
            <option value="">All suppliers</option>
            {suppliers.map(s => (
              <option key={s.supplierId} value={s.supplierId}>{s.name}</option>
            ))}
          </select>
        </label>
      </div>

      {loading && <p className="ui-sub">Loading purchase orders…</p>}
      {error   && <p role="alert" className="ui-note is-danger">{error}</p>}

      {!loading && !error && orders.length === 0 && (
        <div className="ui-panel rms-empty">
          <p><strong>No purchase orders found.</strong></p>
          <p className="ui-sub">
            {statusFilter !== 'all' || supplierFilter ? 'Try changing the filters.' : 'Create your first purchase order to get started.'}
          </p>
        </div>
      )}

      {!loading && !error && orders.length > 0 && (
        <div className="ui-panel is-flush">
          <div className="ui-table-wrap">
            <table className="ui-table" style={{ minWidth: '860px' }}>
              <thead>
                <tr><th>PO number</th><th>Supplier</th><th>Order date</th><th>Expected delivery</th><th className="num">Lines</th><th className="num">Total expected</th><th>Status</th></tr>
              </thead>
              <tbody>
                {orders.map(po => (
                  <tr key={po.purchaseOrderId} style={{ cursor: 'pointer' }} onClick={() => navigate(`/purchase-orders/${po.purchaseOrderId}`)}>
                    <td><Link to={`/purchase-orders/${po.purchaseOrderId}`} onClick={e => e.stopPropagation()}>{po.poNumber}</Link></td>
                    <td><strong>{po.supplierName}</strong></td>
                    <td>{day(po.orderDate)}</td>
                    <td>{po.expectedDeliveryDate ? day(po.expectedDeliveryDate) : '—'}</td>
                    <td className="num">{po.lineItemCount}</td>
                    <td className="num">₹{po.totalExpectedCost.toLocaleString('en-IN', { minimumFractionDigits: 2 })}</td>
                    <td><PurchaseOrderStatusBadge status={po.status} /></td>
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
