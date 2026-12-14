// src/pages/reconciliation/DailyReconciliationPage.tsx
// C4 review Section C: "daily reconciliation" was named explicitly and had a
// working backend (GET /api/reconciliation/daily, RequireCashier) but no
// screen at all. Visible to every role, matching the backend policy.
//
// storeId is a required query param and there is no stores directory
// anywhere in this app yet (single-store tenants so far) - default it from
// the caller's current or most recently seen shift, with a manual override
// for anyone whose store differs.

import { useEffect, useState } from 'react';
import { shiftsService } from '../../services/shifts/shiftsService';
import { reconciliationService } from '../../services/reconciliation/reconciliationService';
import type { DailyReconciliationReport } from '../../types/reconciliation';
import { getApiError } from '../../api/apiError';

const inr = (n: number) => `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2 })}`;

function todayStr(): string {
  return new Date().toISOString().slice(0, 10);
}

const inputStyle: React.CSSProperties = {
  border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)',
  padding: '8px 12px', fontSize: '14px', background: 'var(--rs-white)', color: 'var(--rs-neutral-900)',
};
const row: React.CSSProperties = { display: 'flex', justifyContent: 'space-between', padding: '6px 0', fontSize: '14px', borderBottom: '1px solid var(--rs-neutral-100)' };
const rowBold: React.CSSProperties = { ...row, fontWeight: 700, borderTop: '2px solid var(--rs-neutral-300)', borderBottom: 'none' };

export default function DailyReconciliationPage() {
  const [businessDate, setBusinessDate] = useState(todayStr());
  const [storeId, setStoreId] = useState('');
  const [storeIdLocked, setStoreIdLocked] = useState(false);
  const [report, setReport] = useState<DailyReconciliationReport | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');

  useEffect(() => {
    void (async () => {
      try {
        const current = await shiftsService.getCurrent();
        if (current) {
          setStoreId(current.storeId);
          setStoreIdLocked(true);
        }
      } catch {
        // No open shift, or not reachable - the manual field below still works.
      }
    })();
  }, []);

  const load = async () => {
    if (!storeId.trim()) { setError('Store ID is required.'); return; }
    setLoading(true);
    setError('');
    try {
      setReport(await reconciliationService.getDaily({ businessDate, storeId: storeId.trim() }));
    } catch (err) {
      setError(getApiError(err, 'Failed to load the daily reconciliation.').message);
      setReport(null);
    } finally {
      setLoading(false);
    }
  };

  return (
    <div style={{ padding: '32px', maxWidth: '720px' }}>
      <h2 style={{ fontSize: '22px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: '0 0 6px 0' }}>
        Daily Reconciliation
      </h2>
      <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '0 0 24px 0' }}>
        Cash movements, sales/returns and credit activity for one business day at one store.
      </p>

      <div style={{ display: 'flex', alignItems: 'flex-end', gap: '12px', flexWrap: 'wrap', marginBottom: '24px' }}>
        <div>
          <label style={{ display: 'block', fontSize: '13px', color: 'var(--rs-neutral-600)', marginBottom: '6px' }}>Business date</label>
          <input type="date" value={businessDate} onChange={e => setBusinessDate(e.target.value)} style={inputStyle} />
        </div>
        <div>
          <label style={{ display: 'block', fontSize: '13px', color: 'var(--rs-neutral-600)', marginBottom: '6px' }}>
            Store ID {storeIdLocked && <span style={{ color: 'var(--rs-success)' }}>(from your current shift)</span>}
          </label>
          <input
            value={storeId}
            onChange={e => { setStoreId(e.target.value); setStoreIdLocked(false); }}
            placeholder="store GUID"
            style={{ ...inputStyle, minWidth: '280px', fontFamily: 'monospace' }}
          />
        </div>
        <button onClick={load} disabled={loading} style={{
          background: loading ? 'var(--rs-neutral-300)' : 'var(--rs-primary)', color: 'var(--rs-white)', border: 'none',
          borderRadius: 'var(--rs-radius)', padding: '9px 20px', fontSize: '14px', fontWeight: 500,
          cursor: loading ? 'not-allowed' : 'pointer',
        }}>
          {loading ? 'Loading…' : 'Load'}
        </button>
      </div>

      {error && (
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)',
                      padding: '12px 16px', color: 'var(--rs-danger)', marginBottom: '20px' }}>
          {error}
        </div>
      )}

      {report && (
        <div style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '20px' }}>
          <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '0 0 16px 0' }}>
            Generated {new Date(report.generatedAtUtc).toLocaleString()} · Timezone {report.timezoneId} · Cutoff {report.cutoffLocal}
          </p>

          <h4 style={{ fontSize: '14px', margin: '0 0 8px 0' }}>Cash drawer</h4>
          <div style={row}><span>Opening float</span><span>{inr(report.openingFloat)}</span></div>
          <div style={row}><span>Cash sales</span><span>{inr(report.cashSales)}</span></div>
          <div style={row}><span>Cash refunds</span><span>-{inr(report.refundCash)}</span></div>
          <div style={row}><span>Cash collections</span><span>{inr(report.collectionCash)}</span></div>
          <div style={row}><span>Cash supplier payments</span><span>-{inr(report.supplierPaymentCash)}</span></div>
          <div style={row}><span>Paid in</span><span>{inr(report.paidIn)}</span></div>
          <div style={row}><span>Paid out</span><span>-{inr(report.paidOut)}</span></div>
          <div style={rowBold}><span>Expected cash</span><span>{inr(report.expectedCash)}</span></div>
          {report.countedCash !== 0 && (
            <>
              <div style={row}><span>Counted cash</span><span>{inr(report.countedCash)}</span></div>
              <div style={{ ...row, color: report.variance === 0 ? undefined : 'var(--rs-danger)' }}>
                <span>Variance</span><span>{report.variance > 0 ? '+' : ''}{inr(report.variance)}</span>
              </div>
            </>
          )}

          <h4 style={{ fontSize: '14px', margin: '20px 0 8px 0' }}>Sales &amp; tax</h4>
          <div style={row}><span>Sales (net)</span><span>{inr(report.salesNet)}</span></div>
          <div style={row}><span>Sales tax</span><span>{inr(report.salesTax)}</span></div>
          <div style={row}><span>Returns (net)</span><span>-{inr(report.returnsNet)}</span></div>
          <div style={row}><span>Returns tax</span><span>-{inr(report.returnsTax)}</span></div>
          <div style={row}><span>Net revenue</span><span>{inr(report.netRevenue)}</span></div>
          <div style={row}><span>Net tax</span><span>{inr(report.netTax)}</span></div>
          <div style={rowBold}><span>Net trade</span><span>{inr(report.netTrade)}</span></div>

          <h4 style={{ fontSize: '14px', margin: '20px 0 8px 0' }}>Credit &amp; other activity</h4>
          <div style={row}><span>Credit sales today</span><span>{inr(report.creditSalesToday)}</span></div>
          <div style={row}><span>Store credit redeemed today</span><span>{inr(report.storeCreditRedeemedToday)}</span></div>
          <div style={row}><span>Collections of old dues</span><span>{inr(report.collectionsOfOldDues)}</span></div>
          <div style={row}><span>Reversals today</span><span>{inr(report.reversalsToday)}</span></div>
          <div style={row}><span>Approvals consumed today</span><span>{report.approvalsConsumedToday}</span></div>
          <div style={row}><span>Voided sales</span><span>{report.voidedSalesCount} ({inr(report.voidedSalesGross)})</span></div>

          <h4 style={{ fontSize: '14px', margin: '20px 0 8px 0' }}>All lines</h4>
          <table style={{ width: '100%', fontSize: '13px', borderCollapse: 'collapse' }}>
            <thead>
              <tr style={{ textAlign: 'left', color: 'var(--rs-neutral-600)' }}>
                <th style={{ padding: '4px 0' }}>Name</th>
                <th style={{ padding: '4px 0', textAlign: 'right' }}>Amount</th>
                <th style={{ padding: '4px 0' }}>Source</th>
                <th style={{ padding: '4px 0' }}>Notes</th>
              </tr>
            </thead>
            <tbody>
              {report.lines.map((l, i) => (
                <tr key={i} style={{ borderTop: '1px solid var(--rs-neutral-100)' }}>
                  <td style={{ padding: '4px 0' }}>{l.name}</td>
                  <td style={{ padding: '4px 0', textAlign: 'right' }}>{/* C4 final run (B.13): count lines are counts, not rupees */}{l.name === 'ApprovalsConsumedToday' || l.name === 'VoidedSalesCount' ? l.amount : inr(l.amount)}</td>
                  <td style={{ padding: '4px 0', color: 'var(--rs-neutral-600)' }}>{l.source}</td>
                  <td style={{ padding: '4px 0', color: 'var(--rs-neutral-600)' }}>{l.notes ?? ''}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}
