// src/pages/audit/AuditLogPage.tsx
// Phase 7 — Module 7.5: Tenant-scoped audit log viewer.
// Phase 9 — added Purchase Order / Goods Receipt action labels & colors.
// Admin and Manager only. Paginated, filterable by date and action type.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.
// Phase 10.1 Responsive Review: table wrapped in horizontal-scroll container;
// Entity/User/Role cells set to nowrap so short values don't wrap and inflate
// row height. Description intentionally still wraps (long free text). Logic unchanged.

import { useEffect, useState } from 'react';
import { useAuth } from '../../auth/useAuth';
import { auditLogService } from '../../services/gst/gstService';
import type { AuditLogEntry, AuditLogQueryParams, AuditActionLabel } from '../../types/gst';
import { localizeUtcTimes } from '../../services/audit/localTimeText'; // W2 slice 7 (GAP-W1-036)

const PAGE_SIZE = 20;

const ACTION_LABELS: Record<AuditActionLabel, string> = {
  GstConfigurationCreated: 'GST Config Created',
  GstConfigurationUpdated: 'GST Config Updated',
  HsnCodeCreated: 'HSN Code Created',
  HsnCodeUpdated: 'HSN Code Updated',
  ProductTaxMappingSet: 'Tax Mapping Set',
  InvoiceGenerated: 'Invoice Generated',
  InvoicePrinted: 'Invoice Printed',
  InvoiceReprinted: 'Invoice Reprinted',
  StockEntryAdded: 'Stock Entry Added',
  StockAdjusted: 'Stock Adjusted',
  SaleReturn: 'Sale Return',
  ExchangeProcessed: 'Exchange Processed',
  RefundRecorded: 'Refund Recorded',
  UserLoggedIn: 'User Login',
  UserRegistered: 'User Registered',
  // Phase 9 — Purchase Orders
  PurchaseOrderCreated: 'PO Created',
  PurchaseOrderUpdated: 'PO Updated',
  PurchaseOrderSubmitted: 'PO Submitted',
  PurchaseOrderApproved: 'PO Approved',
  PurchaseOrderCancelled: 'PO Cancelled',
  PurchaseOrderClosed: 'PO Closed',
  GoodsReceiptPosted: 'Goods Receipt Posted',
  // W1 slice 8a: login events
  LoginFailed: 'Login Failed',
  LoginRefusedLocked: 'Login Refused (Locked)',
  AccountLocked: 'Account Locked',
  // W1 slice 8b: support access
  SupportAccountChanged: 'Support Account Changed',
  SupportAccessGranted: 'Support Access Given',
  SupportAccessRevoked: 'Support Access Stopped',
  SupportAccessRefused: 'Support Login Refused',
};

// Mapped onto the app-wide 4-tone badge system (success / warning / danger /
// info / neutral) instead of 20+ bespoke colors, so this page's badges read
// consistently with every other badge in the app.
const ACTION_COLOR: Record<string, { bg: string; text: string }> = {
  InvoiceGenerated: { bg: 'var(--rs-success-bg)', text: 'var(--rs-success)' },
  InvoicePrinted:   { bg: 'var(--rs-info-bg)',    text: 'var(--rs-info)' },
  InvoiceReprinted: { bg: 'var(--rs-warning-bg)', text: 'var(--rs-warning)' },
  StockEntryAdded:  { bg: 'var(--rs-success-bg)', text: 'var(--rs-success)' },
  StockAdjusted:    { bg: 'var(--rs-warning-bg)', text: 'var(--rs-warning)' },
  SaleReturn:       { bg: 'var(--rs-danger-bg)',  text: 'var(--rs-danger)' },
  ExchangeProcessed: { bg: 'var(--rs-warning-bg)', text: 'var(--rs-warning)' },
  RefundRecorded:   { bg: 'var(--rs-danger-bg)',  text: 'var(--rs-danger)' },
  UserLoggedIn:     { bg: 'var(--rs-neutral-100)', text: 'var(--rs-neutral-600)' },
  LoginFailed:      { bg: 'var(--rs-warning-bg)', text: 'var(--rs-warning)' },
  LoginRefusedLocked: { bg: 'var(--rs-danger-bg)', text: 'var(--rs-danger)' },
  AccountLocked:    { bg: 'var(--rs-danger-bg)', text: 'var(--rs-danger)' },
  SupportAccessGranted: { bg: 'var(--rs-warning-bg)', text: 'var(--rs-warning)' },
  SupportAccessRefused: { bg: 'var(--rs-danger-bg)', text: 'var(--rs-danger)' },
  GstConfigurationCreated: { bg: 'var(--rs-info-bg)', text: 'var(--rs-info)' },
  GstConfigurationUpdated: { bg: 'var(--rs-info-bg)', text: 'var(--rs-info)' },
  HsnCodeCreated:   { bg: 'var(--rs-info-bg)', text: 'var(--rs-info)' },
  HsnCodeUpdated:   { bg: 'var(--rs-info-bg)', text: 'var(--rs-info)' },
  ProductTaxMappingSet: { bg: 'var(--rs-info-bg)', text: 'var(--rs-info)' },
  UserRegistered:   { bg: 'var(--rs-neutral-100)', text: 'var(--rs-neutral-600)' },
  // Phase 9 — Purchase Orders
  PurchaseOrderCreated:   { bg: 'var(--rs-info-bg)',    text: 'var(--rs-info)' },
  PurchaseOrderUpdated:   { bg: 'var(--rs-info-bg)',    text: 'var(--rs-info)' },
  PurchaseOrderSubmitted: { bg: 'var(--rs-warning-bg)', text: 'var(--rs-warning)' },
  PurchaseOrderApproved:  { bg: 'var(--rs-success-bg)', text: 'var(--rs-success)' },
  PurchaseOrderCancelled: { bg: 'var(--rs-danger-bg)',  text: 'var(--rs-danger)' },
  PurchaseOrderClosed:    { bg: 'var(--rs-success-bg)', text: 'var(--rs-success)' },
  GoodsReceiptPosted:     { bg: 'var(--rs-success-bg)', text: 'var(--rs-success)' },
};

const card: React.CSSProperties = {
  background: 'var(--rs-white)',
  borderRadius: 'var(--rs-radius)',
  border: '1px solid var(--rs-neutral-300)',
};

const inputStyle: React.CSSProperties = {
  padding: '8px 12px',
  fontSize: '13px',
  border: '1px solid var(--rs-neutral-300)',
  borderRadius: 'var(--rs-radius)',
  outline: 'none',
  background: 'var(--rs-white)',
  color: 'var(--rs-neutral-900)',
};

export default function AuditLogPage() {
  const { user } = useAuth();

  const [entries, setEntries] = useState<AuditLogEntry[]>([]);
  const [totalCount, setTotalCount] = useState(0);
  const [page, setPage] = useState(1);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');

  // Filters
  const [fromDate, setFromDate] = useState('');
  const [toDate, setToDate] = useState('');
  const [actionFilter, setActionFilter] = useState<AuditActionLabel | ''>('');

  useEffect(() => {
    load(1);
  }, []);

  const load = async (p: number) => {
    setLoading(true);
    setError('');
    const params: AuditLogQueryParams = {
      page: p,
      pageSize: PAGE_SIZE,
      ...(fromDate && { fromDate }),
      ...(toDate && { toDate }),
      ...(actionFilter && { action: actionFilter }),
    };
    try {
      const data = await auditLogService.getLogs(params);
      setEntries(data.items);
      setTotalCount(data.totalCount);
      setPage(p);
    } catch {
      setError('Failed to load audit log. You may not have the required permissions.');
    } finally {
      setLoading(false);
    }
  };

  const applyFilters = () => load(1);

  const clearFilters = () => {
    setFromDate('');
    setToDate('');
    setActionFilter('');
    // Load after state clears on next tick
    setTimeout(() => load(1), 0);
  };

  const totalPages = Math.ceil(totalCount / PAGE_SIZE);

  if (user?.role === 'Cashier') {
    return (
      <div style={{ padding: '32px' }}>
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '20px' }}>
          <p style={{ color: 'var(--rs-danger)', margin: 0 }}>
            Access Denied — Audit Log is restricted to Admin and Manager roles.
          </p>
        </div>
      </div>
    );
  }

  return (
    <div style={{ padding: '32px', maxWidth: '1100px' }}>
      {/* Header */}
      <div style={{ marginBottom: '24px' }}>
        <h2 style={{ fontSize: '22px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: '0 0 4px 0' }}>
          Audit Log
        </h2>
        <p style={{ color: 'var(--rs-neutral-600)', fontSize: '14px', margin: 0 }}>
          Track operational actions across billing, inventory, returns, and GST configuration.
          {totalCount > 0 && ` · ${totalCount.toLocaleString()} entries total`}
        </p>
      </div>

      {/* Filters */}
      <div style={{ ...card, padding: '16px', marginBottom: '16px' }}>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: '12px', alignItems: 'flex-end' }}>
          <div>
            <label style={{ display: 'block', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-900)', marginBottom: '4px' }}>
              From Date
            </label>
            <input
              type="date"
              style={inputStyle}
              value={fromDate}
              onChange={e => setFromDate(e.target.value)}
            />
          </div>
          <div>
            <label style={{ display: 'block', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-900)', marginBottom: '4px' }}>
              To Date
            </label>
            <input
              type="date"
              style={inputStyle}
              value={toDate}
              onChange={e => setToDate(e.target.value)}
            />
          </div>
          <div>
            <label style={{ display: 'block', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-900)', marginBottom: '4px' }}>
              Action Type
            </label>
            <select
              style={inputStyle}
              value={actionFilter}
              onChange={e => setActionFilter(e.target.value as AuditActionLabel | '')}
            >
              <option value="">All Actions</option>
              {(Object.keys(ACTION_LABELS) as AuditActionLabel[]).map(a => (
                <option key={a} value={a}>{ACTION_LABELS[a]}</option>
              ))}
            </select>
          </div>
          <button
            onClick={applyFilters}
            style={{ padding: '8px 16px', background: 'var(--rs-primary)', color: 'var(--rs-white)', border: 'none', borderRadius: 'var(--rs-radius)', fontSize: '13px', cursor: 'pointer', fontWeight: 500 }}
          >
            Apply Filters
          </button>
          <button
            onClick={clearFilters}
            style={{ padding: '8px 16px', background: 'var(--rs-white)', color: 'var(--rs-neutral-600)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', fontSize: '13px', cursor: 'pointer' }}
          >
            Clear
          </button>
        </div>
      </div>

      {/* Error */}
      {error && (
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', marginBottom: '16px', fontSize: '13px', color: 'var(--rs-danger)' }}>
          {error}
        </div>
      )}

      {/* Table */}
      <div style={card}>
        {loading ? (
          <div style={{ padding: '48px', textAlign: 'center', color: 'var(--rs-neutral-600)', fontSize: '14px' }}>
            Loading audit log…
          </div>
        ) : entries.length === 0 ? (
          <div style={{ padding: '48px', textAlign: 'center', color: 'var(--rs-neutral-600)', fontSize: '14px' }}>
            No audit entries match your filters.
          </div>
        ) : (
          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', minWidth: '820px', borderCollapse: 'collapse', fontSize: '13px' }}>
              <thead>
                <tr style={{ background: 'var(--rs-neutral-100)', borderBottom: '1px solid var(--rs-neutral-300)' }}>
                  <th style={th}>Date &amp; Time</th>
                  <th style={th}>Action</th>
                  <th style={th}>Entity</th>
                  <th style={th}>Description</th>
                  <th style={th}>User</th>
                  <th style={th}>Role</th>
                </tr>
              </thead>
              <tbody>
                {entries.map((entry, i) => {
                  const color = ACTION_COLOR[entry.action] ?? { bg: 'var(--rs-neutral-100)', text: 'var(--rs-neutral-600)' };
                  return (
                    <tr key={entry.id} style={{ borderBottom: i < entries.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none' }}>
                      <td style={{ ...td, color: 'var(--rs-neutral-600)', whiteSpace: 'nowrap', fontSize: '12px' }}>
                        {new Date(entry.occurredAt).toLocaleString('en-IN', {
                          day: '2-digit', month: 'short',
                          hour: '2-digit', minute: '2-digit',
                        })}
                      </td>
                      <td style={td}>
                        <span style={{
                          display: 'inline-block',
                          padding: '2px 8px',
                          borderRadius: '10px',
                          fontSize: '11px',
                          fontWeight: 500,
                          background: color.bg,
                          color: color.text,
                          whiteSpace: 'nowrap',
                        }}>
                          {ACTION_LABELS[entry.action] ?? entry.action}
                        </span>
                      </td>
                      <td style={{ ...td, color: 'var(--rs-neutral-600)', fontSize: '12px', whiteSpace: 'nowrap' }}>{entry.entityType}</td>
                      <td style={{ ...td, maxWidth: '340px', minWidth: '220px', lineHeight: '1.4', color: 'var(--rs-neutral-900)' }}>{localizeUtcTimes(entry.description)}</td>
                      <td style={{ ...td, fontSize: '12px', color: 'var(--rs-neutral-900)', whiteSpace: 'nowrap' }}>
                        {entry.userId.substring(0, 8)}…
                      </td>
                      <td style={{ ...td, whiteSpace: 'nowrap' }}>
                        <span style={{
                          display: 'inline-block',
                          padding: '2px 8px',
                          borderRadius: '10px',
                          fontSize: '11px',
                          background: 'var(--rs-neutral-100)',
                          color: 'var(--rs-neutral-600)',
                          whiteSpace: 'nowrap',
                        }}>
                          {entry.userRole}
                        </span>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}

        {/* Pagination */}
        {!loading && totalPages > 1 && (
          <div style={{
            display: 'flex',
            justifyContent: 'space-between',
            alignItems: 'center',
            padding: '12px 16px',
            borderTop: '1px solid var(--rs-neutral-300)',
            fontSize: '13px',
            color: 'var(--rs-neutral-600)',
          }}>
            <span>Page {page} of {totalPages} · {totalCount} entries</span>
            <div style={{ display: 'flex', gap: '8px' }}>
              <PageBtn label="← Prev" disabled={page <= 1} onClick={() => load(page - 1)} />
              <PageBtn label="Next →" disabled={page >= totalPages} onClick={() => load(page + 1)} />
            </div>
          </div>
        )}

        {/* Entry count footer */}
        {!loading && entries.length > 0 && totalPages <= 1 && (
          <div style={{ padding: '10px 16px', borderTop: '1px solid var(--rs-neutral-300)', fontSize: '12px', color: 'var(--rs-neutral-600)' }}>
            Showing {entries.length} of {totalCount} entries
          </div>
        )}
      </div>
    </div>
  );
}

function PageBtn({ label, disabled, onClick }: { label: string; disabled: boolean; onClick: () => void }) {
  return (
    <button
      onClick={onClick}
      disabled={disabled}
      style={{
        padding: '6px 12px',
        background: 'var(--rs-white)',
        color: disabled ? 'var(--rs-neutral-300)' : 'var(--rs-neutral-900)',
        border: `1px solid ${disabled ? 'var(--rs-neutral-300)' : 'var(--rs-neutral-300)'}`,
        borderRadius: '6px',
        fontSize: '12px',
        cursor: disabled ? 'not-allowed' : 'pointer',
      }}
    >
      {label}
    </button>
  );
}

const th: React.CSSProperties = {
  padding: '10px 14px',
  textAlign: 'left',
  fontWeight: 600,
  color: 'var(--rs-neutral-900)',
  fontSize: '12px',
  whiteSpace: 'nowrap',
};

const td: React.CSSProperties = {
  padding: '10px 14px',
  verticalAlign: 'top',
};