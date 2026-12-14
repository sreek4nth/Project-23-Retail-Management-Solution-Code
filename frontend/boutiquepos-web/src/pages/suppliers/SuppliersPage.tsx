// src/pages/suppliers/SuppliersPage.tsx
// Phase 8 — Supplier master list with search, filters, and inline create.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.

import { useEffect, useState, useCallback } from 'react';
import { useNavigate } from 'react-router-dom';
import { supplierService } from '../../services/supplier/supplierService';
import { SupplierForm } from '../../components/suppliers/SupplierForm';
import type { SupplierListItem, SupplierFormData } from '../../types/supplier';

type StatusFilter = 'all' | 'active' | 'inactive';

export default function SuppliersPage() {
  const navigate = useNavigate();

  const [suppliers, setSuppliers] = useState<SupplierListItem[]>([]);
  const [loading, setLoading]     = useState(true);
  const [error, setError]         = useState<string | null>(null);

  // Search & filter
  const [nameSearch, setNameSearch]     = useState('');
  const [phoneSearch, setPhoneSearch]   = useState('');
  const [gstinSearch, setGstinSearch]   = useState('');
  const [statusFilter, setStatusFilter] = useState<StatusFilter>('active');

  // Modal
  const [showModal, setShowModal]   = useState(false);
  const [formError, setFormError]   = useState('');
  const [submitting, setSubmitting] = useState(false);

  const loadSuppliers = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const isActive = statusFilter === 'all' ? undefined : statusFilter === 'active';
      const data = await supplierService.getAll({
        name:    nameSearch  || undefined,
        phone:   phoneSearch || undefined,
        gstin:   gstinSearch || undefined,
        isActive,
      });
      setSuppliers(data);
    } catch {
      setError('Failed to load suppliers.');
    } finally {
      setLoading(false);
    }
  }, [nameSearch, phoneSearch, gstinSearch, statusFilter]);

  useEffect(() => {
    const timer = setTimeout(loadSuppliers, 350);
    return () => clearTimeout(timer);
  }, [loadSuppliers]);

  const handleCreate = async (data: SupplierFormData) => {
    setFormError('');
    setSubmitting(true);
    try {
      await supplierService.create(data);
      setShowModal(false);
      loadSuppliers();
    } catch (err: any) {
      setFormError(err?.response?.data?.error ?? 'Failed to create supplier.');
    } finally {
      setSubmitting(false);
    }
  };

  const handleDeactivate = async (supplier: SupplierListItem) => {
    if (!confirm(`Deactivate supplier "${supplier.name}"? They will no longer appear in stock entry dropdowns.`)) return;
    try {
      await supplierService.deactivate(supplier.supplierId);
      loadSuppliers();
    } catch {
      alert('Failed to deactivate supplier.');
    }
  };

  const inputStyle: React.CSSProperties = {
    padding: '8px 12px',
    border: '1px solid var(--rs-neutral-300)',
    borderRadius: 'var(--rs-radius)',
    fontSize: '14px',
    outline: 'none',
    background: 'var(--rs-white)',
    color: 'var(--rs-neutral-900)',
  };

  const badgeStyle = (active: boolean): React.CSSProperties => ({
    display: 'inline-block',
    padding: '2px 8px',
    borderRadius: '999px',
    fontSize: '12px',
    fontWeight: '500',
    background: active ? 'var(--rs-success-bg)' : 'var(--rs-neutral-100)',
    color:      active ? 'var(--rs-success)'    : 'var(--rs-neutral-600)',
  });

  const preferredBadge: React.CSSProperties = {
    display: 'inline-block',
    padding: '2px 8px',
    borderRadius: '999px',
    fontSize: '11px',
    fontWeight: '600',
    background: 'var(--rs-warning-bg)',
    color: 'var(--rs-warning)',
    marginLeft: '6px',
  };

  return (
    <div style={{ padding: '32px' }}>

      {/* ── Header ── */}
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', marginBottom: '24px' }}>
        <div>
          <h2 style={{ fontSize: '22px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: '0 0 4px 0' }}>
            Suppliers
          </h2>
          <p style={{ fontSize: '14px', color: 'var(--rs-neutral-600)', margin: 0 }}>
            Manage your supplier master records.
          </p>
        </div>
        <button
          onClick={() => { setShowModal(true); setFormError(''); }}
          style={{ padding: '8px 18px', background: 'var(--rs-primary)', color: 'var(--rs-white)', border: 'none', borderRadius: 'var(--rs-radius)', fontSize: '14px', fontWeight: '500', cursor: 'pointer' }}
        >
          + New Supplier
        </button>
      </div>

      {/* ── Search & Filter bar ── */}
      <div style={{ display: 'flex', gap: '10px', flexWrap: 'wrap', marginBottom: '20px' }}>
        <input
          type="text"
          value={nameSearch}
          onChange={e => setNameSearch(e.target.value)}
          placeholder="Search by name…"
          style={{ ...inputStyle, minWidth: '180px' }}
        />
        <input
          type="text"
          value={phoneSearch}
          onChange={e => setPhoneSearch(e.target.value)}
          placeholder="Search by phone…"
          style={{ ...inputStyle, minWidth: '160px' }}
        />
        <input
          type="text"
          value={gstinSearch}
          onChange={e => setGstinSearch(e.target.value)}
          placeholder="Search by GSTIN…"
          style={{ ...inputStyle, minWidth: '160px' }}
        />
        <select
          value={statusFilter}
          onChange={e => setStatusFilter(e.target.value as StatusFilter)}
          style={{ ...inputStyle }}
        >
          <option value="active">Active only</option>
          <option value="inactive">Inactive only</option>
          <option value="all">All suppliers</option>
        </select>
      </div>

      {/* ── Content ── */}
      {loading && <p style={{ color: 'var(--rs-neutral-600)', fontSize: '14px' }}>Loading suppliers…</p>}
      {error   && <p style={{ color: 'var(--rs-danger)', fontSize: '14px' }}>{error}</p>}

      {!loading && !error && suppliers.length === 0 && (
        <div style={{ textAlign: 'center', padding: '48px', color: 'var(--rs-neutral-600)' }}>
          <p style={{ fontSize: '16px', margin: '0 0 8px 0' }}>No suppliers found.</p>
          <p style={{ fontSize: '14px', margin: 0 }}>
            {statusFilter !== 'all' ? 'Try changing the status filter.' : 'Create your first supplier to get started.'}
          </p>
        </div>
      )}

      {!loading && !error && suppliers.length > 0 && (
        <div style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', overflow: 'hidden' }}>
          <table style={{ width: '100%', borderCollapse: 'collapse' }}>
            <thead>
              <tr style={{ background: 'var(--rs-neutral-100)' }}>
                {['Code', 'Name', 'Type', 'Contact', 'Phone', 'City', 'Status', 'Actions'].map(h => (
                  <th key={h} style={{ padding: '12px 16px', textAlign: 'left', fontSize: '12px', fontWeight: '600', color: 'var(--rs-neutral-600)', textTransform: 'uppercase', letterSpacing: '0.05em', borderBottom: '1px solid var(--rs-neutral-300)' }}>
                    {h}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {suppliers.map((s, i) => (
                <tr
                  key={s.supplierId}
                  style={{ borderBottom: i < suppliers.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none', cursor: 'pointer' }}
                  onClick={() => navigate(`/suppliers/${s.supplierId}`)}
                >
                  <td style={{ padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-600)', fontFamily: 'monospace' }}>
                    {s.supplierCode}
                  </td>
                  <td style={{ padding: '12px 16px', fontSize: '14px', fontWeight: '500', color: 'var(--rs-neutral-900)' }}>
                    {s.name}
                    {s.isPreferred && <span style={preferredBadge}>★ Preferred</span>}
                  </td>
                  <td style={{ padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-600)' }}>
                    {s.supplierType === 'LocalVendor' ? 'Local Vendor' : s.supplierType}
                  </td>
                  <td style={{ padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>
                    {s.contactPersonName ?? '—'}
                  </td>
                  <td style={{ padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>
                    {s.phone ?? '—'}
                  </td>
                  <td style={{ padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>
                    {s.city ?? '—'}
                  </td>
                  <td style={{ padding: '12px 16px' }}>
                    <span style={badgeStyle(s.isActive)}>{s.isActive ? 'Active' : 'Inactive'}</span>
                  </td>
                  <td style={{ padding: '12px 16px' }} onClick={e => e.stopPropagation()}>
                    <div style={{ display: 'flex', gap: '8px' }}>
                      <button
                        onClick={() => navigate(`/suppliers/${s.supplierId}`)}
                        style={{ padding: '4px 10px', fontSize: '12px', border: '1px solid var(--rs-neutral-300)', borderRadius: '6px', background: 'var(--rs-white)', cursor: 'pointer', color: 'var(--rs-neutral-900)' }}
                      >
                        View
                      </button>
                      {s.isActive && (
                        <button
                          onClick={() => handleDeactivate(s)}
                          style={{ padding: '4px 10px', fontSize: '12px', border: '1px solid var(--rs-danger)', borderRadius: '6px', background: 'var(--rs-white)', cursor: 'pointer', color: 'var(--rs-danger)' }}
                        >
                          Deactivate
                        </button>
                      )}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {/* ── Create Modal ── */}
      {showModal && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.4)', zIndex: 100, display: 'flex', alignItems: 'flex-start', justifyContent: 'center', padding: '40px 16px', overflowY: 'auto' }}>
          <div style={{ background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', width: '100%', maxWidth: '640px', padding: '28px' }}>
            <h3 style={{ fontSize: '18px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: '0 0 20px 0' }}>
              New Supplier
            </h3>
            <SupplierForm
              onSubmit={handleCreate}
              onCancel={() => setShowModal(false)}
              submitting={submitting}
              error={formError}
            />
          </div>
        </div>
      )}
    </div>
  );
}