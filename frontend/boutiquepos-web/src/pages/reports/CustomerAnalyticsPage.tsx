// src/pages/reports/CustomerAnalyticsPage.tsx
// Phase 6 — Module 6.5: Top customers, repeat customers, spend analytics.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.

import { useState } from 'react';
import DateRangeFilter from '../../components/reports/DateRangeFilter';
import KpiCard from '../../components/reports/KpiCard';
import ReportTable, { type ReportColumn } from '../../components/reports/ReportTable';
import { customerAnalyticsService } from '../../services/reports/reportsService';
import type { CustomerAnalyticsResponse, CustomerAnalyticsItem } from '../../types/reports';

const fmt = (n: number) =>
  '₹' + n.toLocaleString('en-IN', { minimumFractionDigits: 0 });

const fmtDate = (d: string) =>
  new Date(d).toLocaleDateString('en-IN', { day: 'numeric', month: 'short', year: 'numeric' });

const CUSTOMER_COLS: ReportColumn<CustomerAnalyticsItem>[] = [
  { key: 'customerName',        label: 'Customer',      align: 'left',  sortable: true },
  { key: 'mobileNumber',        label: 'Mobile',        align: 'left' },
  { key: 'invoiceCount',        label: 'Invoices',      align: 'right', sortable: true,
    render: r => (
      <span>
        {r.invoiceCount}
        {r.isRepeat && (
          <span style={{ marginLeft: '6px', background: 'var(--rs-primary-tint)', color: 'var(--rs-primary)',
                         fontSize: '10px', fontWeight: 600, padding: '2px 6px',
                         borderRadius: '99px' }}>
            Repeat
          </span>
        )}
      </span>
    )},
  { key: 'totalSpend',          label: 'Total Spend',   align: 'right', sortable: true,
    render: r => <strong style={{ color: 'var(--rs-success)' }}>{fmt(r.totalSpend)}</strong> },
  { key: 'averageInvoiceValue', label: 'Avg Invoice',   align: 'right', sortable: true,
    render: r => fmt(r.averageInvoiceValue) },
  { key: 'lastPurchaseDate',    label: 'Last Purchase', align: 'left',  sortable: true,
    render: r => fmtDate(r.lastPurchaseDate) },
];

type Tab = 'top' | 'repeat';

export default function CustomerAnalyticsPage() {
  const [data,    setData   ] = useState<CustomerAnalyticsResponse | null>(null);
  const [loading, setLoading] = useState(false);
  const [error,   setError  ] = useState('');
  const [tab,     setTab    ] = useState<Tab>('top');
  const [search,  setSearch ] = useState('');

  const load = async (fromDate: string, toDate: string) => {
    setLoading(true);
    setError('');
    setSearch('');
    try {
      const result = await customerAnalyticsService.getAnalytics({ fromDate, toDate, topN: 20 });
      setData(result);
    } catch {
      setError('Failed to load customer analytics. Please try again.');
    } finally {
      setLoading(false);
    }
  };

  const tabStyle = (active: boolean): React.CSSProperties => ({
    padding: '7px 18px', borderRadius: 'var(--rs-radius)', fontSize: '13px', fontWeight: 500,
    border: 'none', cursor: 'pointer',
    background: active ? 'var(--rs-primary)' : 'var(--rs-neutral-100)',
    color:      active ? 'var(--rs-white)'    : 'var(--rs-neutral-900)',
  });

  const filterRows = (rows: CustomerAnalyticsItem[]) =>
    rows.filter(r =>
      r.customerName.toLowerCase().includes(search.toLowerCase()) ||
      r.mobileNumber.includes(search)
    );

  const displayRows =
    tab === 'top'
      ? filterRows(data?.topCustomers ?? [])
      : filterRows(data?.repeatCustomers ?? []);

  return (
    <div className="ui-page rms-legacy">
      <h2 className="ui-title">
        Customer Analytics
      </h2>
      <p className="ui-sub">
        Spend rankings and repeat purchase visibility. Only invoices linked to a registered
        customer are counted.
      </p>

      <DateRangeFilter onApply={load} loading={loading} />

      {error && (
        <div className="ui-note is-danger">
          {error}
        </div>
      )}

      {data && (
        <>
          {/* KPI summary */}
          <div style={{ display: 'grid', gap: '14px',
                        gridTemplateColumns: 'repeat(auto-fill, minmax(200px, 1fr))',
                        marginBottom: '28px' }}>
            <KpiCard title="Customers with Purchases" value={data.totalCustomersWithPurchases} accent="var(--rs-primary)" />
            <KpiCard title="Repeat Customers"         value={data.repeatCustomerCount}
                     subValue="≥ 2 invoices in period"                                         accent="var(--rs-accent)" />
            <KpiCard title="Top Customer Spend"
                     value={data.topCustomers[0] ? fmt(data.topCustomers[0].totalSpend) : '—'}
                     subValue={data.topCustomers[0]?.customerName}                             accent="var(--rs-success)" />
          </div>

          {/* Tab + search */}
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center',
                        flexWrap: 'wrap', gap: '12px', marginBottom: '16px' }}>
            <div style={{ display: 'flex', gap: '8px' }}>
              <button style={tabStyle(tab === 'top')}    onClick={() => setTab('top')}>
                Top by Spend
              </button>
              <button style={tabStyle(tab === 'repeat')} onClick={() => setTab('repeat')}>
                Repeat Customers
                {data.repeatCustomerCount > 0 && (
                  <span style={{ marginLeft: '6px', background: 'rgba(255,255,255,0.25)',
                                 padding: '1px 7px', borderRadius: '99px' }}>
                    {data.repeatCustomerCount}
                  </span>
                )}
              </button>
            </div>
            <input
              placeholder="Search by name or mobile…"
              value={search}
              onChange={e => setSearch(e.target.value)}
              style={{
                border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '7px 14px',
                fontSize: '13px', width: '240px', outline: 'none',
                background: 'var(--rs-white)', color: 'var(--rs-neutral-900)',
              }}
            />
          </div>

          {tab === 'repeat' && data.repeatCustomerCount === 0 && !search && (
            <div className="ui-note is-success">
              No customers made more than one purchase in this period. Expand the date range to see repeat buyers.
            </div>
          )}

          <ReportTable
            columns={CUSTOMER_COLS}
            rows={displayRows}
            rowKey={r => r.customerId}
            emptyMessage={
              tab === 'top'
                ? 'No customer-linked invoices found for the selected period.'
                : 'No repeat customers found for the selected period.'
            }
          />
        </>
      )}
    </div>
  );
}