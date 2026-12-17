import { useState, useEffect, useCallback } from 'react';
import { useParams, useNavigate } from 'react-router-dom';
import { CustomerForm } from '../../components/customers/CustomerForm';
import CollectCustomerPaymentModal from '../../components/customers/CollectCustomerPaymentModal';
import ReverseCollectionDialog from '../../components/customers/ReverseCollectionDialog';
import CreditLimitCard from '../../components/customers/CreditLimitCard';
import OpeningDueCard from '../../components/customers/OpeningDueCard';
import { customerService } from '../../services/customer/customerService';
import { useAuth } from '../../auth/useAuth';
import type {
  Customer,
  CustomerFormData,
  CustomerPurchaseHistoryItem,
  CustomerSpendingSummary,
  CustomerCollectionHistoryItem,
} from '../../types/customer';

const formatCurrency = (v: number) =>
  new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', maximumFractionDigits: 0 }).format(v);

const formatDate = (d: string) =>
  new Date(d).toLocaleDateString('en-IN', { day: 'numeric', month: 'short', year: 'numeric' });

export default function CustomerDetailPage() {
  const { customerId: id } = useParams<{ customerId: string }>();
  const navigate = useNavigate();

  const [customer, setCustomer] = useState<Customer | null>(null);
  const [summary, setSummary] = useState<CustomerSpendingSummary | null>(null);
  const [history, setHistory] = useState<CustomerPurchaseHistoryItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [pageError, setPageError] = useState('');
  const [editMode, setEditMode] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [formError, setFormError] = useState('');

  // C4 Step 2 — customer debt collection.
  const { user } = useAuth();
  const isOwnerOrManager =
    user?.role === 'BoutiqueOwner' || user?.role === 'StoreManager' || user?.role === 'SuperAdmin';
  const [collections, setCollections] = useState<CustomerCollectionHistoryItem[]>([]);
  const [currentExposure, setCurrentExposure] = useState<number | null>(null);
  const [showCollectModal, setShowCollectModal] = useState(false);
  const [reversingCollectionId, setReversingCollectionId] = useState<string | null>(null);
  const [collectionsError, setCollectionsError] = useState('');
  const [openingDueVersion, setOpeningDueVersion] = useState(0);

  const load = useCallback(async () => {
    if (!id) return;
    setLoading(true);
    setPageError('');
    try {
      const [cRes, sRes, hRes] = await Promise.all([
        customerService.getById(id),
        customerService.getSpendingSummary(id),
        customerService.getPurchaseHistory(id),
      ]);
      setCustomer(cRes.data);
      setSummary(sRes.data);
      setHistory(hRes.data);
    } catch {
      setPageError('Failed to load customer details.');
    } finally {
      setLoading(false);
    }
  }, [id]);

  const loadCollections = useCallback(async () => {
    if (!id) return;
    setCollectionsError('');
    try {
      const res = await customerService.getCollections(id);
      setCollections(res.data);
    } catch {
      setCollectionsError('Failed to load collection history.');
    }
  }, [id]);

  useEffect(() => { loadCollections(); }, [loadCollections]);

  useEffect(() => { load(); }, [load]);

  const handleUpdate = async (data: CustomerFormData) => {
    if (!customer) return;
    setSubmitting(true);
    setFormError('');
    try {
      await customerService.update(customer.id, data);
      setEditMode(false);
      await load();
    } catch (err: any) {
      setFormError(err?.response?.data?.error ?? 'Failed to update customer.');
    } finally {
      setSubmitting(false);
    }
  };

  const cardStyle = (color: string): React.CSSProperties => ({
    background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', border: `1px solid var(--rs-neutral-300)`,
    padding: '18px 20px', borderLeft: `4px solid ${color}`,
  });

  if (loading) {
    return (
      <div style={{ padding: '40px', textAlign: 'center', color: 'var(--rs-neutral-600)', fontSize: '14px' }}>
        Loading customer...
      </div>
    );
  }

  if (pageError || !customer) {
    return (
      <div style={{ padding: '24px' }}>
        <button onClick={() => navigate('/customers')} style={{ marginBottom: '16px', cursor: 'pointer', background: 'none', border: 'none', color: 'var(--rs-primary)', fontSize: '14px' }}>
          ← Back to Customers
        </button>
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '16px', color: 'var(--rs-danger)' }}>
          {pageError || 'Customer not found.'}
        </div>
      </div>
    );
  }

  return (
    <div style={{ padding: '24px', maxWidth: '960px', margin: '0 auto' }}>

      {/* Breadcrumb */}
      <button
        onClick={() => navigate('/customers')}
        style={{
          background: 'none', border: 'none', color: 'var(--rs-primary)', fontSize: '13px',
          cursor: 'pointer', padding: 0, marginBottom: '16px', display: 'flex', alignItems: 'center', gap: '4px',
        }}
      >
        ← Back to Customers
      </button>

      {/* Profile card */}
      <div style={{
        background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)',
        padding: '24px', marginBottom: '20px',
      }}>
        {!editMode ? (
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start' }}>
            <div>
              <div style={{ display: 'flex', alignItems: 'center', gap: '12px', marginBottom: '12px' }}>
                <div style={{
                  width: '48px', height: '48px', borderRadius: '50%',
                  background: 'var(--rs-primary-tint)', display: 'flex', alignItems: 'center',
                  justifyContent: 'center', fontSize: '22px',
                }}>
                  👤
                </div>
                <div>
                  <h1 style={{ margin: 0, fontSize: '20px', fontWeight: 700, color: 'var(--rs-neutral-900)' }}>
                    {customer.name}
                  </h1>
                  <span style={{
                    fontSize: '11px', background: customer.isActive ? 'var(--rs-success-bg)' : 'var(--rs-neutral-100)',
                    color: customer.isActive ? 'var(--rs-success)' : 'var(--rs-neutral-600)',
                    padding: '2px 8px', borderRadius: '12px', fontWeight: 500,
                  }}>
                    {customer.isActive ? 'Active' : 'Inactive'}
                  </span>
                </div>
              </div>

              <div style={{ display: 'flex', flexDirection: 'column', gap: '6px' }}>
                <div style={{ fontSize: '14px', color: 'var(--rs-neutral-600)' }}>
                  📱 {customer.mobileNumber}
                </div>
                {customer.email && (
                  <div style={{ fontSize: '14px', color: 'var(--rs-neutral-600)' }}>
                    ✉️ {customer.email}
                  </div>
                )}
                {customer.address && (
                  <div style={{ fontSize: '14px', color: 'var(--rs-neutral-600)' }}>
                    📍 {customer.address}
                  </div>
                )}
                <div style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginTop: '4px' }}>
                  Customer since {formatDate(customer.createdAt)}
                </div>
              </div>
            </div>

            <div style={{ display: 'flex', gap: '8px' }}>
              {isOwnerOrManager && (
                <button
                  onClick={() => setShowCollectModal(true)}
                  data-testid="open-collect-payment"
                  style={{
                    padding: '8px 16px', borderRadius: 'var(--rs-radius)', border: 'none',
                    background: 'var(--rs-primary)', fontSize: '13px', cursor: 'pointer', color: 'var(--rs-white)', fontWeight: 600,
                  }}
                >
                  💰 Collect Payment
                </button>
              )}
              <button
                onClick={() => { setFormError(''); setEditMode(true); }}
                style={{
                  padding: '8px 16px', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)',
                  background: 'var(--rs-white)', fontSize: '13px', cursor: 'pointer', color: 'var(--rs-neutral-900)',
                }}
              >
                ✏️ Edit
              </button>
            </div>
          </div>
        ) : (
          <div>
            <h2 style={{ margin: '0 0 20px', fontSize: '16px', fontWeight: 700, color: 'var(--rs-neutral-900)' }}>Edit Customer</h2>
            <CustomerForm
              initial={customer}
              onSubmit={handleUpdate}
              onCancel={() => setEditMode(false)}
              submitting={submitting}
              error={formError}
            />
          </div>
        )}
      </div>

      {/* Spending Summary */}
      {summary && (
        <div style={{ marginBottom: '20px' }}>
          <h2 style={{ fontSize: '15px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: '0 0 12px' }}>
            Spending Summary
          </h2>
          <div style={{ display: 'grid', gridTemplateColumns: 'repeat(4, 1fr)', gap: '12px' }}>
            <div style={cardStyle('var(--rs-primary)')}>
              <div style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', fontWeight: 600, textTransform: 'uppercase', marginBottom: '6px' }}>
                Total Invoices
              </div>
              <div style={{ fontSize: '24px', fontWeight: 700, color: 'var(--rs-neutral-900)' }}>
                {summary.invoiceCount}
              </div>
            </div>
            <div style={cardStyle('var(--rs-success)')}>
              <div style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', fontWeight: 600, textTransform: 'uppercase', marginBottom: '6px' }}>
                Total Spend
              </div>
              <div style={{ fontSize: '22px', fontWeight: 700, color: 'var(--rs-neutral-900)' }}>
                {formatCurrency(summary.totalSpend)}
              </div>
            </div>
            <div style={cardStyle('var(--rs-warning)')}>
              <div style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', fontWeight: 600, textTransform: 'uppercase', marginBottom: '6px' }}>
                Avg. Invoice
              </div>
              <div style={{ fontSize: '22px', fontWeight: 700, color: 'var(--rs-neutral-900)' }}>
                {summary.invoiceCount > 0 ? formatCurrency(summary.averageInvoiceValue) : '—'}
              </div>
            </div>
            <div style={cardStyle('var(--rs-accent)')}>
              <div style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', fontWeight: 600, textTransform: 'uppercase', marginBottom: '6px' }}>
                Last Purchase
              </div>
              <div style={{ fontSize: '16px', fontWeight: 700, color: 'var(--rs-neutral-900)' }}>
                {summary.lastPurchaseDate ? formatDate(summary.lastPurchaseDate) : '—'}
              </div>
            </div>
          </div>
        </div>
      )}

      {/* Opening due (C4 final run, G-01) — owner/manager only */}
      {isOwnerOrManager && customer && (
        <OpeningDueCard customerId={customer.id} refreshKey={collections.length * 1000 + collections.filter(c => c.reversedAt).length} onChanged={() => { setOpeningDueVersion(v => v + 1); setCurrentExposure(null); loadCollections(); }} />
      )}

      {/* Credit limit (C4 final run, G-03) — owner/manager only */}
      {isOwnerOrManager && customer && (
        <CreditLimitCard customerId={customer.id} refreshKey={openingDueVersion * 1000000 + collections.length * 1000 + collections.filter(c => c.reversedAt).length} />
      )}

      {/* Purchase History */}
      <div>
        <h2 style={{ fontSize: '15px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: '0 0 12px' }}>
          Purchase History
        </h2>

        <div style={{ background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)', overflowX: 'auto' }}>
          <div style={{
            display: 'grid', gridTemplateColumns: '140px 1fr 100px 80px',
            padding: '12px 20px', borderBottom: '1px solid var(--rs-neutral-300)', background: 'var(--rs-neutral-100)',
          }}>
            {['Invoice', 'Date', 'Amount', 'Items'].map((h) => (
              <span key={h} style={{ fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)', textTransform: 'uppercase' }}>
                {h}
              </span>
            ))}
          </div>

          {history.length === 0 ? (
            <div style={{ padding: '40px', textAlign: 'center' }}>
              <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: 0 }}>
                No purchases yet. When this customer makes a purchase at POS, it will appear here.
              </p>
            </div>
          ) : (
            history.map((item, index) => (
              <div
                key={item.saleId}
                style={{
                  display: 'grid', gridTemplateColumns: '140px 1fr 100px 80px',
                  padding: '14px 20px', borderBottom: index < history.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none', alignItems: 'center',
                }}
              >
                <span style={{
                  fontSize: '13px', fontWeight: 600, color: 'var(--rs-primary)',
                  fontFamily: 'monospace',
                }}>
                  {item.invoiceNumber}
                </span>
                <div>
                  <div style={{ fontSize: '13px', color: 'var(--rs-neutral-900)' }}>
                    {formatDate(item.invoiceDate)}
                  </div>
                  <div style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', marginTop: '2px' }}>
                    {item.paymentSummary}
                  </div>
                </div>
                <span style={{ fontSize: '14px', fontWeight: 600, color: 'var(--rs-success)' }}>
                  {formatCurrency(item.grandTotal)}
                </span>
                <span style={{ fontSize: '13px', color: 'var(--rs-neutral-600)' }}>
                  {item.itemCount} item{item.itemCount !== 1 ? 's' : ''}
                </span>
              </div>
            ))
          )}
        </div>
      </div>

      {/* Collections (C4 Step 2 — customer debt collection) */}
      <div style={{ marginTop: '24px' }}>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '12px' }}>
          <h2 style={{ fontSize: '15px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: 0 }}>
            Collections
          </h2>
          {currentExposure !== null && (
            <span style={{ fontSize: '13px', color: 'var(--rs-neutral-600)' }}>
              Current exposure: <strong style={{ color: 'var(--rs-neutral-900)' }}>{formatCurrency(currentExposure)}</strong>
            </span>
          )}
        </div>

        {collectionsError && (
          <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', color: 'var(--rs-danger)', fontSize: '13px', marginBottom: '12px' }}>
            {collectionsError}
          </div>
        )}

                <div style={{ background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)', overflowX: 'auto' }}>
          <div style={{
            display: 'grid', gridTemplateColumns: '120px 110px 100px 1fr 100px',
            padding: '12px 20px', borderBottom: '1px solid var(--rs-neutral-300)', background: 'var(--rs-neutral-100)',
          }}>
            {['Date', 'Amount', 'Mode', 'Reference', ''].map((h) => (
              <span key={h} style={{ fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)', textTransform: 'uppercase' }}>
                {h}
              </span>
            ))}
          </div>

          {collections.length === 0 ? (
            <div style={{ padding: '32px', textAlign: 'center' }}>
              <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: 0 }}>
                No collections recorded yet.
              </p>
            </div>
          ) : (
            collections.map((col, index) => (
              <div
                key={col.collectionId}
                style={{
                  display: 'grid', gridTemplateColumns: '120px 110px 100px 1fr 100px',
                  padding: '14px 20px', borderBottom: index < collections.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none', alignItems: 'center',
                  opacity: col.reversedAt ? 0.55 : 1,
                }}
              >
                <span style={{ fontSize: '13px', color: 'var(--rs-neutral-900)' }}>
                  {formatDate(col.collectedAt)}
                </span>
                <span style={{ fontSize: '14px', fontWeight: 600, color: 'var(--rs-success)' }}>
                  {formatCurrency(col.amount)}
                </span>
                <span style={{ fontSize: '13px', color: 'var(--rs-neutral-600)' }}>
                  {col.paymentMode}
                </span>
                <span style={{ fontSize: '13px', color: 'var(--rs-neutral-600)' }}>
                  {col.reversedAt
                    ? `Reversed ${formatDate(col.reversedAt)}`
                    : (col.referenceNumber ?? '—')}
                </span>
                <span>
                  {!col.reversedAt && isOwnerOrManager && (
                    <button
                      onClick={() => setReversingCollectionId(col.collectionId)}
                      data-testid={`reverse-collection-${col.collectionId}`}
                      style={{
                        padding: '4px 10px', fontSize: '12px', border: '1px solid var(--rs-danger)',
                        borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', color: 'var(--rs-danger)', cursor: 'pointer',
                      }}
                    >
                      Reverse
                    </button>
                  )}
                </span>
              </div>
            ))
          )}
        </div>
      </div>

      {showCollectModal && customer && (
        <CollectCustomerPaymentModal
          customerId={customer.id}
          customerName={customer.name}
          onCollected={(result) => {
            setShowCollectModal(false);
            setCurrentExposure(result.currentExposure);
            loadCollections();
          }}
          onCancel={() => setShowCollectModal(false)}
        />
      )}

      {reversingCollectionId && (
        <ReverseCollectionDialog
          collectionId={reversingCollectionId}
          amount={collections.find((c) => c.collectionId === reversingCollectionId)?.amount ?? 0}
          onReversed={(result) => {
            setReversingCollectionId(null);
            setCurrentExposure(result.currentExposure);
            loadCollections();
          }}
          onCancel={() => setReversingCollectionId(null)}
        />
      )}
    </div>
  );
}