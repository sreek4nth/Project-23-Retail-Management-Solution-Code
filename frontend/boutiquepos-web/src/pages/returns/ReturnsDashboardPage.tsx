// src/pages/returns/ReturnsDashboardPage.tsx
// Phase 5 — Entry point for all return flows. Invoice search + recent returns list.
// Phase 10 UI/UX: rewritten from non-functional Tailwind classes to real inline
// styles using design tokens. All logic, routes, and data behaviour unchanged.

import { useState, useEffect } from 'react';
import { useNavigate } from 'react-router-dom';
import InvoiceSearchWidget from '../../components/returns/InvoiceSearchWidget';
import { returnsService } from '../../services/returns/returnsService';
import type { ReturnSummary, ReturnableItemsResponse } from '../../types/returns';

const STATUS_STYLE: Record<string, { bg: string; color: string }> = {
  Pending:  { bg: 'var(--rs-warning-bg)', color: 'var(--rs-warning)' },
  Approved: { bg: 'var(--rs-info-bg)',    color: 'var(--rs-info)' },
  Refunded: { bg: 'var(--rs-success-bg)', color: 'var(--rs-success)' },
};

function formatMoney(n: number) {
  return `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2 })}`;
}

export default function ReturnsDashboardPage() {
  const navigate = useNavigate();
  const [recentReturns, setRecentReturns] = useState<ReturnSummary[]>([]);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    returnsService
      .getReturnHistory({ pageSize: 10 })
      .then(r => setRecentReturns(r.returns))
      .catch(() => {})
      .finally(() => setLoading(false));
  }, []);

  const handleSaleLoaded = (data: ReturnableItemsResponse) => {
    navigate('/returns/process', { state: { saleData: data } });
  };

  const tileStyle: React.CSSProperties = {
    display: 'flex',
    flexDirection: 'column',
    alignItems: 'flex-start',
    padding: '20px',
    background: 'var(--rs-white)',
    borderRadius: 'var(--rs-radius)',
    border: '1px solid var(--rs-neutral-300)',
    cursor: 'pointer',
    textAlign: 'left',
    transition: 'box-shadow 0.15s, border-color 0.15s',
  };

  return (
    <div style={{ maxWidth: '900px', margin: '0 auto', padding: '32px 16px', display: 'flex', flexDirection: 'column', gap: '24px' }}>

      {/* Header */}
      <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between' }}>
        <div>
          <h1 style={{ fontSize: '20px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: 0 }}>
            Returns &amp; Exchanges
          </h1>
          <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '4px 0 0 0' }}>
            Process returns, exchanges, and refunds against completed invoices.
          </p>
        </div>
        <button
          onClick={() => navigate('/returns/history')}
          style={{ padding: '8px 16px', fontSize: '13px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', color: 'var(--rs-neutral-900)', cursor: 'pointer' }}
        >
          View all history
        </button>
      </div>

      {/* Quick actions */}
      <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '16px' }}>
        <button
          onClick={() => navigate('/returns/process')}
          style={tileStyle}
          onMouseEnter={(e) => (e.currentTarget.style.boxShadow = '0 4px 12px rgba(0,0,0,0.08)')}
          onMouseLeave={(e) => (e.currentTarget.style.boxShadow = 'none')}
        >
          <div style={{ width: '40px', height: '40px', borderRadius: '8px', background: 'var(--rs-primary-tint)', display: 'flex', alignItems: 'center', justifyContent: 'center', marginBottom: '12px' }}>
            <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="var(--rs-neutral-900)" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
              <path d="M9 14 4 9l5-5" />
              <path d="M4 9h10.5a5.5 5.5 0 0 1 5.5 5.5v0a5.5 5.5 0 0 1-5.5 5.5H11" />
            </svg>
          </div>
          <p style={{ fontSize: '14px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: 0 }}>Process Return</p>
          <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '2px 0 0 0' }}>Refund one or more items from an invoice</p>
        </button>

        <button
          onClick={() => navigate('/returns/exchange')}
          style={tileStyle}
          onMouseEnter={(e) => (e.currentTarget.style.boxShadow = '0 4px 12px rgba(0,0,0,0.08)')}
          onMouseLeave={(e) => (e.currentTarget.style.boxShadow = 'none')}
        >
          <div style={{ width: '40px', height: '40px', borderRadius: '8px', background: 'var(--rs-info-bg)', display: 'flex', alignItems: 'center', justifyContent: 'center', marginBottom: '12px' }}>
            <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="var(--rs-neutral-900)" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
              <path d="M17 3 21 7l-4 4" />
              <path d="M3 7h18" />
              <path d="M7 21 3 17l4-4" />
              <path d="M21 17H3" />
            </svg>
          </div>
          <p style={{ fontSize: '14px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: 0 }}>Process Exchange</p>
          <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '2px 0 0 0' }}>Swap for a different size, colour, or item</p>
        </button>
      </div>

      {/* Invoice search */}
      <InvoiceSearchWidget onSaleLoaded={handleSaleLoaded} />

      {/* Recent returns */}
      <div style={{ background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)', overflow: 'hidden' }}>
        <div style={{ padding: '16px 24px', borderBottom: '1px solid var(--rs-neutral-300)' }}>
          <h2 style={{ fontSize: '15px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: 0 }}>Recent Returns</h2>
        </div>

        {loading ? (
          <div style={{ padding: '40px 24px', textAlign: 'center', fontSize: '13px', color: 'var(--rs-neutral-600)' }}>Loading…</div>
        ) : recentReturns.length === 0 ? (
          <div style={{ padding: '40px 24px', textAlign: 'center', fontSize: '13px', color: 'var(--rs-neutral-600)' }}>
            No returns processed yet.
          </div>
        ) : (
          <div>
            {recentReturns.map((ret, index) => {
              const style = STATUS_STYLE[ret.status] ?? { bg: 'var(--rs-neutral-100)', color: 'var(--rs-neutral-600)' };
              return (
                <button
                  key={ret.saleReturnId}
                  onClick={() => navigate(`/returns/${ret.saleReturnId}`)}
                  style={{
                    width: '100%',
                    textAlign: 'left',
                    padding: '16px 24px',
                    background: 'none',
                    border: 'none',
                    borderBottom: index < recentReturns.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none',
                    cursor: 'pointer',
                  }}
                  onMouseEnter={(e) => (e.currentTarget.style.background = 'var(--rs-neutral-100)')}
                  onMouseLeave={(e) => (e.currentTarget.style.background = 'none')}
                >
                  <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between' }}>
                    <div style={{ display: 'flex', alignItems: 'center', gap: '10px' }}>
                      <span style={{ fontSize: '11px', fontWeight: 500, padding: '2px 10px', borderRadius: '12px', background: style.bg, color: style.color }}>
                        {ret.status}
                      </span>
                      {ret.isExchange && (
                        <span style={{ fontSize: '11px', fontWeight: 500, padding: '2px 10px', borderRadius: '12px', background: 'var(--rs-info-bg)', color: 'var(--rs-info)' }}>
                          Exchange
                        </span>
                      )}
                      <span style={{ fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)' }}>
                        {ret.invoiceNumber || ret.originalSaleId.slice(0, 8) + '…'}
                      </span>
                    </div>
                    <div style={{ textAlign: 'right' }}>
                      <p style={{ fontSize: '13px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: 0 }}>
                        {/* C4 P1-E: refundedAmount is Confirmed-only money-out; null means no
                            refund attempt exists yet - never fall back to the refundable amount. */}
                        {ret.refundedAmount == null
                          ? <span style={{ color: 'var(--rs-neutral-600)', fontWeight: 400 }}>Not refunded</span>
                          : formatMoney(ret.refundedAmount)}
                      </p>
                      {ret.hasPendingConfirmation && (
                        <p style={{ fontSize: '11px', fontWeight: 500, color: 'var(--rs-warning)', margin: '2px 0 0 0' }}>UPI pending confirmation</p>
                      )}
                      <p style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', margin: '2px 0 0 0' }}>
                        {new Date(ret.returnDate).toLocaleDateString('en-IN')}
                      </p>
                    </div>
                  </div>
                  <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '4px 0 0 0', overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                    {ret.returnReason}
                  </p>
                </button>
              );
            })}
          </div>
        )}
      </div>
    </div>
  );
}