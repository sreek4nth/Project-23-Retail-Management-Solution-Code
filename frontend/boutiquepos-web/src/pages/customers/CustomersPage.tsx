// src/pages/customers/CustomersPage.tsx
// Phase 10 UI/UX: colors switched to design tokens.
// Phase 10.1 Responsive Review: grid-based list rows were missing a `gap`, so
// "Customer" and "Mobile" text ran into each other at narrow widths. Added gap,
// a minimum width for the flexible name column, and a horizontal-scroll wrapper
// so columns never collide again. Logic unchanged.

import { useState, useEffect, useCallback } from 'react';
import { useNavigate } from 'react-router-dom';
import { CustomerForm } from '../../components/customers/CustomerForm';
import { CustomerSearchWidget } from '../../components/customers/CustomerSearchWidget';
import { customerService } from '../../services/customer/customerService';
import type { Customer, CustomerFormData } from '../../types/customer';

type Modal = { mode: 'create' } | { mode: 'edit'; customer: Customer } | null;

const formatCurrency = (v: number) =>
  new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', maximumFractionDigits: 0 }).format(v);

// Shared grid template used by both the header row and every data row —
// minmax(180px, 1fr) stops the name column from ever shrinking to nothing.
const ROW_GRID = '220px minmax(180px, 1fr) 140px 120px 100px 90px';

export default function CustomersPage() {
  const navigate = useNavigate();
  const [customers, setCustomers] = useState<Customer[]>([]);
  const [loading, setLoading] = useState(true);
  const [pageError, setPageError] = useState('');
  const [modal, setModal] = useState<Modal>(null);
  const [submitting, setSubmitting] = useState(false);
  const [formError, setFormError] = useState('');

  const load = useCallback(async (searchTerm?: string) => {
    setLoading(true);
    setPageError('');
    try {
      const res = await customerService.getAll(searchTerm, true);
      setCustomers(res.data);
    } catch {
      setPageError('Failed to load customers. Please try again.');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => { load(); }, [load]);

  const handleSearchSelect = (customer: Customer) => {
    navigate(`/customers/${customer.id}`);
  };

  const handleSubmit = async (data: CustomerFormData) => {
    setSubmitting(true);
    setFormError('');
    try {
      if (modal?.mode === 'edit') {
        await customerService.update(modal.customer.id, data);
      } else {
        await customerService.create(data);
      }
      setModal(null);
      await load();
    } catch (err: any) {
      setFormError(err?.response?.data?.error ?? 'An error occurred. Please try again.');
    } finally {
      setSubmitting(false);
    }
  };

  const openCreate = () => { setFormError(''); setModal({ mode: 'create' }); };
  const openEdit = (c: Customer) => { setFormError(''); setModal({ mode: 'edit', customer: c }); };

  const overlayStyle: React.CSSProperties = {
    position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.4)',
    display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 200,
  };

  const modalBoxStyle: React.CSSProperties = {
    background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', padding: '28px',
    width: '480px', maxWidth: '95vw', boxShadow: '0 20px 60px rgba(0,0,0,0.15)',
  };

  return (
    <div style={{ padding: '24px', maxWidth: '1000px', margin: '0 auto' }}>

      {/* Header */}
      <div style={{
        background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', padding: '20px 24px',
        marginBottom: '20px', border: '1px solid var(--rs-neutral-300)',
        display: 'flex', alignItems: 'center', justifyContent: 'space-between',
      }}>
        <div>
          <h1 style={{ margin: 0, fontSize: '20px', fontWeight: 700, color: 'var(--rs-neutral-900)' }}>
            👥 Customers
          </h1>
          <p style={{ margin: '4px 0 0', fontSize: '13px', color: 'var(--rs-neutral-600)' }}>
            Manage customer profiles and view purchase history
          </p>
        </div>
        <button
          onClick={openCreate}
          style={{
            padding: '9px 18px', borderRadius: 'var(--rs-radius)', border: 'none',
            background: 'var(--rs-primary)', color: 'var(--rs-white)', fontSize: '14px',
            fontWeight: 600, cursor: 'pointer',
          }}
        >
          + Add Customer
        </button>
      </div>

      {/* Search bar */}
      <div style={{
        background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', padding: '16px 20px',
        marginBottom: '16px', border: '1px solid var(--rs-neutral-300)',
      }}>
        <label style={{ fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)', display: 'block', marginBottom: '8px' }}>
          Search Customers
        </label>
        <CustomerSearchWidget
          onSelect={handleSearchSelect}
          placeholder="Type name or mobile number to find a customer..."
        />
        <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '8px 0 0' }}>
          Select a result to view the customer's full profile and purchase history.
        </p>
      </div>

      {/* Error */}
      {pageError && (
        <div style={{
          background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)',
          padding: '12px 16px', marginBottom: '16px', color: 'var(--rs-danger)', fontSize: '14px',
        }}>
          {pageError}
        </div>
      )}

      {/* Customer list */}
      <div style={{ background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)', overflow: 'hidden' }}>
        {/* Scrolls horizontally on narrow viewports instead of columns colliding */}
        <div style={{ overflowX: 'auto' }}>
          <div style={{ minWidth: '760px' }}>
            <div style={{
              display: 'grid',
              gridTemplateColumns: ROW_GRID,
              gap: '12px',
              padding: '12px 20px',
              borderBottom: '1px solid var(--rs-neutral-300)',
              background: 'var(--rs-neutral-100)',
            }}>
              {['Customer', 'Mobile', 'Purchases', 'Total Spend', ''].map((h) => (
                <span key={h} style={{ fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)', textTransform: 'uppercase', whiteSpace: 'nowrap' }}>
                  {h}
                </span>
              ))}
            </div>

            {loading ? (
              <div style={{ padding: '40px', textAlign: 'center', color: 'var(--rs-neutral-600)', fontSize: '14px' }}>
                Loading customers...
              </div>
            ) : customers.length === 0 ? (
              <div style={{ padding: '48px', textAlign: 'center' }}>
                <p style={{ fontSize: '36px', margin: '0 0 12px' }}>👥</p>
                <p style={{ fontSize: '16px', fontWeight: 500, color: 'var(--rs-neutral-900)', margin: '0 0 6px' }}>
                  No customers yet
                </p>
                <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: 0 }}>
                  Add your first customer to start tracking purchases.
                </p>
              </div>
            ) : (
              customers.map((c) => (
                <div
                  key={c.id}
                  style={{
                    display: 'grid',
                    gridTemplateColumns: ROW_GRID,
                    gap: '12px',
                    padding: '14px 20px',
                    borderBottom: '1px solid var(--rs-neutral-300)',
                    alignItems: 'center',
                  }}
                  onMouseEnter={(e) => (e.currentTarget.style.background = 'var(--rs-neutral-100)')}
                  onMouseLeave={(e) => (e.currentTarget.style.background = 'var(--rs-white)')}
                >
                  <div
                    onClick={() => navigate(`/customers/${c.id}`)}
                    style={{ cursor: 'pointer', minWidth: 0 }}
                  >
                    <div style={{ fontSize: '14px', fontWeight: 500, color: 'var(--rs-neutral-900)', whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>{c.name}</div>
                    {c.email && (
                      <div style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginTop: '2px', whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>{c.email}</div>
                    )}
                  </div>

                  <span style={{ fontSize: '13px', color: 'var(--rs-neutral-900)', whiteSpace: 'nowrap' }}>{c.mobileNumber}</span>

                  <span style={{ fontSize: '13px', color: 'var(--rs-neutral-900)', whiteSpace: 'nowrap' }}>
                    {c.totalPurchases > 0 ? `${c.totalPurchases} invoice${c.totalPurchases !== 1 ? 's' : ''}` : '—'}
                  </span>

                  <span style={{ fontSize: '13px', color: c.totalSpend > 0 ? 'var(--rs-success)' : 'var(--rs-neutral-600)', fontWeight: c.totalSpend > 0 ? 500 : 400, whiteSpace: 'nowrap' }}>
                    {c.totalSpend > 0 ? formatCurrency(c.totalSpend) : '—'}
                  </span>

                  <div style={{ display: 'flex', gap: '6px' }}>
                    <button
                      onClick={() => openEdit(c)}
                      style={{
                        padding: '5px 10px', borderRadius: '6px',
                        border: '1px solid var(--rs-neutral-300)', background: 'var(--rs-white)',
                        fontSize: '12px', cursor: 'pointer', color: 'var(--rs-neutral-900)', whiteSpace: 'nowrap',
                      }}
                    >
                      Edit
                    </button>
                  </div>
                </div>
              ))
            )}
          </div>
        </div>
      </div>

      {/* Create / Edit Modal */}
      {modal && (
        <div style={overlayStyle} onClick={(e) => e.target === e.currentTarget && setModal(null)}>
          <div style={modalBoxStyle}>
            <h2 style={{ margin: '0 0 20px', fontSize: '17px', fontWeight: 700, color: 'var(--rs-neutral-900)' }}>
              {modal.mode === 'edit' ? 'Edit Customer' : 'Add New Customer'}
            </h2>
            <CustomerForm
              initial={modal.mode === 'edit' ? modal.customer : undefined}
              onSubmit={handleSubmit}
              onCancel={() => setModal(null)}
              submitting={submitting}
              error={formError}
            />
          </div>
        </div>
      )}
    </div>
  );
}