// src/pages/suppliers/SupplierDetailPage.tsx
// Phase 8 — Supplier profile, classification, and purchase history.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.

import { useEffect, useState } from 'react';
import { costText, COST_HIDDEN } from '../../services/catalog/costText';
import { Link, useParams, useNavigate } from 'react-router-dom';
import { supplierService } from '../../services/supplier/supplierService';
import { SupplierForm } from '../../components/suppliers/SupplierForm';
import RecordSupplierPaymentModal from '../../components/suppliers/RecordSupplierPaymentModal';
import SupplierPaymentsPanel from '../../components/suppliers/SupplierPaymentsPanel';
import { useAuth } from '../../auth/useAuth';
import ResolveDiscrepancyDialog from '../../components/suppliers/ResolveDiscrepancyDialog';
import SupplierTermsPanel from '../../components/suppliers/SupplierTermsPanel';
import { supplierBillService } from '../../services/supplierBills/supplierBillService';
import type { SupplierBillListItem } from '../../types/supplierBill';
import type { SupplierDetail, SupplierFormData, SupplierPurchaseHistoryItem, RecordSupplierPaymentResult } from '../../types/supplier';

export default function SupplierDetailPage() {
  const { supplierId } = useParams<{ supplierId: string }>();
  const navigate = useNavigate();

  const [supplier, setSupplier]   = useState<SupplierDetail | null>(null);
  const [history,  setHistory]    = useState<SupplierPurchaseHistoryItem[]>([]);
  const [loading,  setLoading]    = useState(true);
  const [error,    setError]      = useState<string | null>(null);

  // Edit modal
  const [showEdit,    setShowEdit]    = useState(false);
  const [editError,   setEditError]   = useState('');
  const [submitting,  setSubmitting]  = useState(false);

  // C4 Step 2 — supplier payment posting (owner/manager, per runbook Step 2).
  const { user } = useAuth();
  const isOwnerOrManager =
    user?.role === 'BoutiqueOwner' || user?.role === 'StoreManager' || user?.role === 'SuperAdmin';
  const [showPayment, setShowPayment] = useState(false);
  const [lastPaymentResult, setLastPaymentResult] = useState<RecordSupplierPaymentResult | null>(null);

  // C4 final run (G-08): supplier bills list, so a Disputed bill can be resolved later.
  const [bills, setBills] = useState<SupplierBillListItem[]>([]);
  const [billsError, setBillsError] = useState('');
  const [resolvingLineId, setResolvingLineId] = useState<string | null>(null);

  const loadBills = async () => {
    if (!supplierId) return;
    setBillsError('');
    try {
      setBills(await supplierBillService.getForSupplier(supplierId));
    } catch {
      setBillsError('Failed to load supplier bills.');
    }
  };

  useEffect(() => { if (isOwnerOrManager) loadBills(); }, [supplierId, isOwnerOrManager]);

  const loadSupplier = async () => {
    if (!supplierId) return;
    setLoading(true);
    setError(null);
    try {
      const [detail, hist] = await Promise.all([
        supplierService.getById(supplierId),
        supplierService.getPurchaseHistory(supplierId),
      ]);
      setSupplier(detail);
      setHistory(hist);
    } catch {
      setError('Supplier not found.');
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => { loadSupplier(); }, [supplierId]);

  const handleUpdate = async (data: SupplierFormData) => {
    if (!supplierId) return;
    setEditError('');
    setSubmitting(true);
    try {
      await supplierService.update(supplierId, data);
      setShowEdit(false);
      loadSupplier();
    } catch (err: any) {
      setEditError(err?.response?.data?.error ?? 'Failed to update supplier.');
    } finally {
      setSubmitting(false);
    }
  };

  const handleDeactivate = async () => {
    if (!supplier || !supplierId) return;
    if (!confirm(`Deactivate "${supplier.name}"? They will no longer appear in stock entry dropdowns.`)) return;
    try {
      await supplierService.deactivate(supplierId);
      navigate('/suppliers');
    } catch {
      alert('Failed to deactivate supplier.');
    }
  };

  // ── Styles ──────────────────────────────────────────────────────────────────

  const card: React.CSSProperties = {
    background: 'var(--rs-white)',
    border: '1px solid var(--rs-neutral-300)',
    borderRadius: 'var(--rs-radius)',
    padding: '20px 24px',
    marginBottom: '20px',
  };

  const cardTitle: React.CSSProperties = {
    fontSize: '13px',
    fontWeight: '600',
    color: 'var(--rs-primary)',
    textTransform: 'uppercase',
    letterSpacing: '0.05em',
    marginBottom: '16px',
  };

  const row: React.CSSProperties = {
    display: 'flex',
    gap: '8px',
    marginBottom: '8px',
    fontSize: '14px',
  };

  const fieldLabel: React.CSSProperties = {
    color: 'var(--rs-neutral-600)',
    minWidth: '140px',
    flexShrink: 0,
  };

  const fieldValue: React.CSSProperties = {
    color: 'var(--rs-neutral-900)',
    fontWeight: '500',
  };

  if (loading) return <div style={{ padding: '32px', color: 'var(--rs-neutral-600)' }}>Loading supplier…</div>;
  if (error || !supplier) return <div style={{ padding: '32px', color: 'var(--rs-danger)' }}>{error ?? 'Not found.'}</div>;

  // W2 slice 3: the server leaves cost out for users who may not see it.
  const costHidden  = history.some((h) => h.totalValue == null);
  const totalValue  = history.reduce((sum, h) => sum + (h.totalValue ?? 0), 0);
  const totalOrders = history.length;

  return (
    <div style={{ padding: '32px', maxWidth: '900px' }}>

      {/* ── Back ── */}
      <button
        onClick={() => navigate('/suppliers')}
        style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', background: 'none', border: 'none', cursor: 'pointer', padding: 0, marginBottom: '16px' }}
      >
        ← Back to suppliers
      </button>

      {/* ── Supplier Header ── */}
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', marginBottom: '24px' }}>
        <div>
          <div style={{ display: 'flex', alignItems: 'center', gap: '10px' }}>
            <h2 style={{ fontSize: '22px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: 0 }}>
              {supplier.name}
            </h2>
            {supplier.isPreferred && (
              <span style={{ padding: '2px 8px', borderRadius: '999px', fontSize: '12px', fontWeight: '600', background: 'var(--rs-warning-bg)', color: 'var(--rs-warning)' }}>
                ★ Preferred
              </span>
            )}
            <span style={{
              padding: '2px 8px', borderRadius: '999px', fontSize: '12px', fontWeight: '500',
              background: supplier.isActive ? 'var(--rs-success-bg)' : 'var(--rs-neutral-100)',
              color:      supplier.isActive ? 'var(--rs-success)'    : 'var(--rs-neutral-600)',
            }}>
              {supplier.isActive ? 'Active' : 'Inactive'}
            </span>
          </div>
          <p style={{ fontSize: '14px', color: 'var(--rs-neutral-600)', margin: '4px 0 0 0' }}>
            {supplier.supplierCode} · {supplier.supplierType === 'LocalVendor' ? 'Local Vendor' : supplier.supplierType}
          </p>
        </div>

        <div style={{ display: 'flex', gap: '8px' }}>
          {isOwnerOrManager && (
            <button
              onClick={() => setShowPayment(true)}
              data-testid="open-record-supplier-payment"
              style={{ padding: '8px 16px', border: 'none', borderRadius: 'var(--rs-radius)', background: 'var(--rs-primary)', fontSize: '14px', cursor: 'pointer', color: 'var(--rs-white)', fontWeight: 600 }}
            >
              💰 Record Payment
            </button>
          )}
          <button
            onClick={() => { setShowEdit(true); setEditError(''); }}
            style={{ padding: '8px 16px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', fontSize: '14px', cursor: 'pointer', color: 'var(--rs-neutral-900)' }}
          >
            Edit
          </button>
          {supplier.isActive && (
            <button
              onClick={handleDeactivate}
              style={{ padding: '8px 16px', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', fontSize: '14px', cursor: 'pointer', color: 'var(--rs-danger)' }}
            >
              Deactivate
            </button>
          )}
        </div>
      </div>

      {/* ── Stats strip ── */}
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(3, 1fr)', gap: '12px', marginBottom: '20px' }}>
        {[
          { label: 'Stock Entries',  value: totalOrders.toString() },
          { label: 'Total Value',    value: costHidden ? COST_HIDDEN : costText(totalValue) },
          { label: 'Payment Terms',  value: supplier.paymentTerms ?? 'Not set' },
        ].map(s => (
          <div key={s.label} style={{ background: 'var(--rs-neutral-100)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '14px 18px' }}>
            <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '0 0 4px 0', textTransform: 'uppercase', fontWeight: '600' }}>{s.label}</p>
            <p style={{ fontSize: '18px', fontWeight: '700', color: 'var(--rs-neutral-900)', margin: 0 }}>{s.value}</p>
          </div>
        ))}
      </div>

      {/* ── Contact Card ── */}
      <div style={card}>
        <p style={cardTitle}>Contact Details</p>
        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '0 24px' }}>
          {[
            ['Contact Person', supplier.contactPersonName],
            ['Phone',          supplier.phone],
            ['Email',          supplier.email],
            ['GSTIN',          supplier.gstin],
            ['Address',        supplier.addressLine1],
            ['City',           supplier.city],
            ['State',          supplier.state],
            ['Pincode',        supplier.pincode],
          ].map(([label, value]) => (
            <div key={label} style={row}>
              <span style={fieldLabel}>{label}</span>
              <span style={fieldValue}>{value ?? '—'}</span>
            </div>
          ))}
        </div>
      </div>

      {/* ── Classification Card ── */}
      <div style={card}>
        <p style={cardTitle}>Classification</p>
        <div style={row}><span style={fieldLabel}>Supplier Type</span><span style={fieldValue}>{supplier.supplierType === 'LocalVendor' ? 'Local Vendor' : supplier.supplierType}</span></div>
        <div style={row}><span style={fieldLabel}>Preferred</span><span style={fieldValue}>{supplier.isPreferred ? 'Yes' : 'No'}</span></div>
        {supplier.remarks && (
          <div style={row}><span style={fieldLabel}>Remarks</span><span style={fieldValue}>{supplier.remarks}</span></div>
        )}
        <div style={row}><span style={fieldLabel}>Created</span><span style={fieldValue}>{new Date(supplier.createdAt).toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' })}</span></div>
        {supplier.updatedAt && (
          <div style={row}><span style={fieldLabel}>Last Updated</span><span style={fieldValue}>{new Date(supplier.updatedAt).toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' })}</span></div>
        )}
      </div>

      {/* ── Purchase History ── */}
      <div style={card}>
        <p style={cardTitle}>Purchase History (Stock Entries)</p>

        {history.length === 0 && (
          <p style={{ color: 'var(--rs-neutral-600)', fontSize: '14px' }}>
            No stock entries linked to this supplier yet. When recording stock entries, select this supplier to track purchase history.
          </p>
        )}

        {history.length > 0 && (
          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '14px' }}>
              <thead>
                <tr style={{ background: 'var(--rs-neutral-100)' }}>
                  {['Date', 'Product', 'SKU', 'Variant', 'Qty', 'Cost Price', 'Total Value', 'Reference'].map(h => (
                    <th key={h} style={{ padding: '10px 12px', textAlign: 'left', fontSize: '12px', fontWeight: '600', color: 'var(--rs-neutral-600)', textTransform: 'uppercase', borderBottom: '1px solid var(--rs-neutral-300)' }}>
                      {h}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {history.map((h, i) => (
                  <tr key={h.stockEntryId} style={{ borderBottom: i < history.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none' }}>
                    <td style={{ padding: '10px 12px', color: 'var(--rs-neutral-900)', whiteSpace: 'nowrap' }}>
                      {new Date(h.entryDate).toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' })}
                    </td>
                    <td style={{ padding: '10px 12px', fontWeight: '500', color: 'var(--rs-neutral-900)' }}>{h.productName}</td>
                    <td style={{ padding: '10px 12px', color: 'var(--rs-neutral-600)', fontFamily: 'monospace', fontSize: '13px' }}>{h.sku}</td>
                    <td style={{ padding: '10px 12px', color: 'var(--rs-neutral-600)' }}>{h.variantLabel ?? '—'}</td>
                    <td style={{ padding: '10px 12px', color: 'var(--rs-neutral-900)', textAlign: 'right' }}>{h.quantity}</td>
                    <td style={{ padding: '10px 12px', color: 'var(--rs-neutral-900)', textAlign: 'right' }}>{costText(h.costPrice)}</td>
                    <td style={{ padding: '10px 12px', fontWeight: '500', color: 'var(--rs-neutral-900)', textAlign: 'right' }}>
                      {costText(h.totalValue)}
                    </td>
                    <td style={{ padding: '10px 12px', color: 'var(--rs-neutral-600)', fontSize: '13px' }}>{h.referenceNumber ?? '—'}</td>
                  </tr>
                ))}
              </tbody>
              <tfoot>
                <tr style={{ background: 'var(--rs-neutral-100)', borderTop: '2px solid var(--rs-neutral-300)' }}>
                  <td colSpan={4} style={{ padding: '10px 12px', fontWeight: '600', color: 'var(--rs-neutral-900)' }}>Total</td>
                  <td style={{ padding: '10px 12px', fontWeight: '600', color: 'var(--rs-neutral-900)', textAlign: 'right' }}>
                    {history.reduce((s, h) => s + h.quantity, 0)}
                  </td>
                  <td />
                  <td style={{ padding: '10px 12px', fontWeight: '700', color: 'var(--rs-neutral-900)', textAlign: 'right' }}>
                    {costHidden ? COST_HIDDEN : costText(totalValue)}
                  </td>
                  <td />
                </tr>
              </tfoot>
            </table>
          </div>
        )}
      </div>

      {/* W3 slice 4: purchase terms (owner/manager) */}
      {isOwnerOrManager && supplierId && <SupplierTermsPanel supplierId={supplierId} />}

      {/* ── Supplier Bills (C4 final run, G-08) ── */}
      {isOwnerOrManager && (
        <div style={card} data-testid="supplier-bills-card">
          <p style={cardTitle}>Supplier Bills</p>
          {billsError && (
            <p style={{ color: 'var(--rs-danger)', fontSize: '13px' }}>{billsError}</p>
          )}
          {!billsError && bills.length === 0 && (
            <p style={{ color: 'var(--rs-neutral-600)', fontSize: '14px' }}>
              No supplier bills yet. Post a bill from a goods receipt (Purchase Orders → receipt → Post Supplier Bill).
            </p>
          )}
          {bills.length > 0 && (
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '13px' }}>
              <thead>
                <tr style={{ background: 'var(--rs-neutral-100)' }}>
                  {['Bill', 'Date', 'State', 'Line', 'SKU', 'Billed', 'Matched', 'Match State', 'Total', ''].map(h => (
                    <th key={h} style={{ padding: '8px 10px', textAlign: 'left', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)', textTransform: 'uppercase', borderBottom: '1px solid var(--rs-neutral-300)' }}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {bills.flatMap(b => b.lines.map((l, i) => (
                  <tr key={l.supplierBillLineItemId} style={{ borderBottom: '1px solid var(--rs-neutral-300)', background: b.state === 'Disputed' ? 'var(--rs-warning-bg)' : undefined }}>
                    <td style={{ padding: '8px 10px', fontWeight: 600, fontFamily: 'monospace' }}>
                      {i === 0 ? b.billNumber : ''}
                      {/* W3 slice 3: costing worksheet of the bill */}
                      {i === 0 && <div style={{ fontFamily: 'inherit', fontWeight: 400, fontSize: '12px' }}><Link to={`/supplier-bills/${b.supplierBillId}/costing`}>Costing</Link></div>}
                    </td>
                    <td style={{ padding: '8px 10px' }}>{i === 0 ? new Date(b.billDate).toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' }) : ''}</td>
                    <td style={{ padding: '8px 10px', fontWeight: 600, color: b.state === 'Posted' ? 'var(--rs-success)' : b.state === 'Disputed' ? 'var(--rs-warning)' : 'var(--rs-neutral-900)' }}>{i === 0 ? b.state : ''}</td>
                    <td style={{ padding: '8px 10px' }}>{l.lineNumber}</td>
                    <td style={{ padding: '8px 10px', fontFamily: 'monospace' }}>{l.sku}</td>
                    <td style={{ padding: '8px 10px' }}>{l.billedQuantity} @ ₹{l.billedUnitCost.toFixed(2)}</td>
                    <td style={{ padding: '8px 10px' }}>{l.matchedQuantity != null ? `${l.matchedQuantity} @ ₹${(l.matchedUnitCost ?? 0).toFixed(2)}` : '—'}</td>
                    <td style={{ padding: '8px 10px' }}>{l.matchState}</td>
                    <td style={{ padding: '8px 10px' }}>{i === 0 ? `₹${b.grandTotal.toLocaleString('en-IN', { minimumFractionDigits: 2 })}` : ''}</td>
                    <td style={{ padding: '8px 10px' }}>
                      {l.matchState === 'DiscrepancyPendingApproval' && (
                        <button
                          onClick={() => setResolvingLineId(l.supplierBillLineItemId)}
                          data-testid={`resolve-bill-line-${l.supplierBillLineItemId}`}
                          style={{ padding: '4px 10px', fontSize: '12px', border: '1px solid var(--rs-primary)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', color: 'var(--rs-primary)', cursor: 'pointer' }}
                        >
                          Resolve
                        </button>
                      )}
                    </td>
                  </tr>
                )))}
              </tbody>
            </table>
          )}
        </div>
      )}

      {resolvingLineId && (
        <ResolveDiscrepancyDialog
          supplierBillLineItemId={resolvingLineId}
          onResolved={() => { setResolvingLineId(null); loadBills(); }}
          onCancel={() => setResolvingLineId(null)}
        />
      )}

      {/* Supplier payment confirmation banner */}
      {lastPaymentResult && (
        <div style={{
          background: 'var(--rs-success-bg)', border: '1px solid var(--rs-success)', borderRadius: 'var(--rs-radius)',
          padding: '12px 16px', color: 'var(--rs-success)', fontSize: '13px', marginBottom: '20px',
        }}>
          Payment of ₹{lastPaymentResult.amount.toLocaleString('en-IN', { minimumFractionDigits: 2 })} recorded.
          Supplier balance after: ₹{lastPaymentResult.supplierBalanceAfter.toLocaleString('en-IN', { minimumFractionDigits: 2 })}.
        </div>
      )}

      {/* W4 slice 3: payments with the bills they paid; reverse a non-cash payment once. */}
      {supplierId && isOwnerOrManager && <SupplierPaymentsPanel supplierId={supplierId} reloadKey={lastPaymentResult?.supplierPaymentId ?? ''} onReversed={() => setLastPaymentResult(null)} />}

      {/* ── Record Payment Modal ── */}
      {showPayment && (
        <RecordSupplierPaymentModal
          supplierId={supplier.supplierId}
          supplierName={supplier.name}
          onRecorded={(result) => {
            setShowPayment(false);
            setLastPaymentResult(result);
          }}
          onCancel={() => setShowPayment(false)}
        />
      )}

      {/* ── Edit Modal ── */}
      {showEdit && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.4)', zIndex: 100, display: 'flex', alignItems: 'flex-start', justifyContent: 'center', padding: '40px 16px', overflowY: 'auto' }}>
          <div style={{ background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', width: '100%', maxWidth: '640px', padding: '28px' }}>
            <h3 style={{ fontSize: '18px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: '0 0 20px 0' }}>
              Edit Supplier
            </h3>
            <SupplierForm
              initial={supplier}
              onSubmit={handleUpdate}
              onCancel={() => setShowEdit(false)}
              submitting={submitting}
              error={editError}
            />
          </div>
        </div>
      )}
    </div>
  );
}