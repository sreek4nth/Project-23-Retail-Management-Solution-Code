// src/pages/returns/ReturnHistoryPage.tsx
// Phase 5 — Paginated return history with date / invoice / status filters.
// Phase 10 UI/UX: rewritten from non-functional Tailwind classes to real inline
// styles using design tokens. All logic, filters, and pagination unchanged.

import { useState, useEffect, useCallback } from 'react';
import { useNavigate } from 'react-router-dom';
import { returnsService } from '../../services/returns/returnsService';
import type { ReturnSummary, ReturnStatus } from '../../types/returns';

const STATUS_BADGE: Record<string, { bg: string; color: string }> = {
  Pending:  { bg: 'var(--rs-warning-bg)', color: 'var(--rs-warning)' },
  Approved: { bg: 'var(--rs-info-bg)',    color: 'var(--rs-info)' },
  Refunded: { bg: 'var(--rs-success-bg)', color: 'var(--rs-success)' },
};

function formatMoney(n: number) {
  return `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2 })}`;
}

export default function ReturnHistoryPage() {
  const navigate = useNavigate();

  const [returns, setReturns]           = useState<ReturnSummary[]>([]);
  const [totalCount, setTotalCount]     = useState(0);
  const [totalPages, setTotalPages]     = useState(1);
  const [page, setPage]                 = useState(1);
  const [loading, setLoading]           = useState(false);

  const [fromDate, setFromDate]         = useState('');
  const [toDate, setToDate]             = useState('');
  const [invoiceSearch, setInvoiceSearch] = useState('');
  const [statusFilter, setStatusFilter] = useState<ReturnStatus | ''>('');

  const fetchHistory = useCallback(async (pg: number) => {
    setLoading(true);
    try {
      const result = await returnsService.getReturnHistory({
        page: pg,
        pageSize: 20,
        fromDate: fromDate || undefined,
        toDate:   toDate   || undefined,
        invoiceNumber: invoiceSearch.trim() || undefined,
        status: (statusFilter as ReturnStatus) || undefined,
      });
      setReturns(result.returns);
      setTotalCount(result.totalCount);
      setTotalPages(result.totalPages);
    } catch {
      setReturns([]);
    } finally {
      setLoading(false);
    }
  }, [fromDate, toDate, invoiceSearch, statusFilter]);

  useEffect(() => { fetchHistory(page); }, [page, fetchHistory]);

  const handleFilter = () => { setPage(1); fetchHistory(1); };
  const handleClear  = () => {
    setFromDate(''); setToDate(''); setInvoiceSearch(''); setStatusFilter('');
    setPage(1);
  };

  const inputStyle: React.CSSProperties = {
    width: '100%', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)',
    padding: '8px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)', background: 'var(--rs-white)',
    boxSizing: 'border-box', outline: 'none',
  };
  const labelStyle: React.CSSProperties = { display: 'block', fontSize: '12px', color: 'var(--rs-neutral-600)', marginBottom: '4px' };

  return (
    <div className="ui-page rms-legacy ui-stack">
      <div className="ui-head">
        <div>
          <h1 className="ui-title">Return History</h1>
          <p className="ui-sub">{totalCount} return{totalCount !== 1 ? 's' : ''} total</p>
        </div>
        <button type="button" className="ui-button" onClick={() => navigate('/returns')}>
          ← Returns overview
        </button>
      </div>

      {/* Filters */}
      <div style={{ background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)', padding: '20px' }}>
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(4, 1fr)', gap: '12px' }}>
          <div>
            <label style={labelStyle}>From date</label>
            <input type="date" value={fromDate} onChange={e => setFromDate(e.target.value)} style={inputStyle} />
          </div>
          <div>
            <label style={labelStyle}>To date</label>
            <input type="date" value={toDate} onChange={e => setToDate(e.target.value)} style={inputStyle} />
          </div>
          <div>
            <label style={labelStyle}>Invoice number</label>
            <input type="text" value={invoiceSearch} onChange={e => setInvoiceSearch(e.target.value)} placeholder="Search…" style={inputStyle} />
          </div>
          <div>
            <label style={labelStyle}>Status</label>
            <select value={statusFilter} onChange={e => setStatusFilter(e.target.value as ReturnStatus | '')} style={inputStyle}>
              <option value="">All</option>
              <option value="Pending">Pending</option>
              <option value="Approved">Approved</option>
              <option value="Refunded">Refunded</option>
            </select>
          </div>
        </div>
        <div style={{ display: 'flex', gap: '8px', marginTop: '12px' }}>
          <button onClick={handleFilter} className="ui-button is-primary">
            Apply filters
          </button>
          <button onClick={handleClear} style={{ padding: '8px 16px', border: '1px solid var(--rs-neutral-300)', background: 'var(--rs-white)', color: 'var(--rs-neutral-900)', fontSize: '13px', borderRadius: 'var(--rs-radius)', cursor: 'pointer' }}>
            Clear
          </button>
        </div>
      </div>

      {/* Table */}
      <div className="ui-panel is-flush ui-table-wrap">
        {loading ? (
          <div style={{ padding: '48px 24px', textAlign: 'center', fontSize: '13px', color: 'var(--rs-neutral-600)' }}>Loading…</div>
        ) : returns.length === 0 ? (
          <div style={{ padding: '48px 24px', textAlign: 'center', fontSize: '13px', color: 'var(--rs-neutral-600)' }}>No returns found for the selected filters.</div>
        ) : (
          <table className="ui-table">
            <thead>
              <tr>
                {['Invoice', 'Date', 'Type', 'Status', 'Reason', 'Amount'].map((h, i) => (
                  <th key={h} className={i === 5 ? 'num' : undefined}>{h}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {returns.map((ret, index) => {
                const badge = STATUS_BADGE[ret.status] ?? { bg: 'var(--rs-neutral-100)', color: 'var(--rs-neutral-600)' };
                return (
                  <tr
                    key={ret.saleReturnId}
                    onClick={() => navigate(`/returns/${ret.saleReturnId}`)}
                    style={{ cursor: 'pointer', borderBottom: index < returns.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none' }}
                  >
                    <td style={{ fontWeight: 500 }}>
                      {ret.invoiceNumber || ret.originalSaleId.slice(0, 8) + '…'}
                    </td>
                    <td>
                      {new Date(ret.returnDate).toLocaleDateString('en-IN')}
                    </td>
                    <td>
                      {ret.isExchange
                        ? <span style={{ fontSize: '11px', fontWeight: 500, padding: '2px 10px', borderRadius: '12px', background: 'var(--rs-info-bg)', color: 'var(--rs-info)' }}>Exchange</span>
                        : <span style={{ fontSize: '11px', fontWeight: 500, padding: '2px 10px', borderRadius: '12px', background: 'var(--rs-neutral-100)', color: 'var(--rs-neutral-600)' }}>Return</span>}
                    </td>
                    <td>
                      <span style={{ fontSize: '11px', fontWeight: 500, padding: '2px 10px', borderRadius: '12px', background: badge.bg, color: badge.color }}>
                        {ret.status}
                      </span>
                    </td>
                    <td style={{ maxWidth: '220px', overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{ret.returnReason}</td>
                    <td className="num" style={{ fontWeight: 600 }}>
                      {/* C4 P1-E: refundedAmount is Confirmed-only money-out; null means no
                          refund attempt exists yet - never fall back to the refundable amount,
                          that would show an unrefunded return as if it had been paid. */}
                      {ret.refundedAmount == null
                        ? <span style={{ color: 'var(--rs-neutral-600)', fontWeight: 400 }}>Not refunded</span>
                        : formatMoney(ret.refundedAmount)}
                      {ret.hasPendingConfirmation && (
                        <span style={{ display: 'block', fontSize: '11px', fontWeight: 500, color: 'var(--rs-warning)' }}>UPI pending confirmation</span>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        )}

        {/* Pagination */}
        {totalPages > 1 && (
          <div style={{ padding: '16px 24px', borderTop: '1px solid var(--rs-neutral-300)', display: 'flex', alignItems: 'center', justifyContent: 'space-between' }}>
            <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: 0 }}>Page {page} of {totalPages}</p>
            <div style={{ display: 'flex', gap: '8px' }}>
              <button disabled={page === 1} onClick={() => setPage(p => p - 1)}
                style={{ padding: '6px 14px', fontSize: '13px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', color: 'var(--rs-neutral-900)', cursor: page === 1 ? 'not-allowed' : 'pointer', opacity: page === 1 ? 0.4 : 1 }}>
                Previous
              </button>
              <button disabled={page === totalPages} onClick={() => setPage(p => p + 1)}
                style={{ padding: '6px 14px', fontSize: '13px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', color: 'var(--rs-neutral-900)', cursor: page === totalPages ? 'not-allowed' : 'pointer', opacity: page === totalPages ? 0.4 : 1 }}>
                Next
              </button>
            </div>
          </div>
        )}
      </div>
    </div>
  );
}