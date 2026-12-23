// src/components/printing/PrintHistoryPanel.tsx
// Phase 7 — Module 7.4: Shows print/reprint history for a given sale invoice.
// Used inside GstInvoicePage when the user toggles "View Print History".

import { useEffect, useState } from 'react';
import { printService } from '../../services/gst/gstService';
import type { PrintHistoryEntry } from '../../types/gst';

interface PrintHistoryPanelProps {
  saleId: string;
}

export default function PrintHistoryPanel({ saleId }: PrintHistoryPanelProps) {
  const [entries, setEntries] = useState<PrintHistoryEntry[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');

  useEffect(() => {
    load();
  }, [saleId]);

  const load = async () => {
    setLoading(true);
    try {
      const data = await printService.getHistory(saleId);
      setEntries(data);
    } catch {
      setError('Failed to load print history.');
    } finally {
      setLoading(false);
    }
  };

  return (
    <div style={{
      background: '#f9fafb',
      border: '1px solid #e5e7eb',
      borderRadius: '10px',
      padding: '16px',
    }}>
      <h4 style={{ fontSize: '14px', fontWeight: 600, color: '#374151', margin: '0 0 12px 0' }}>
        🖨️ Print History
      </h4>

      {loading && <p style={{ fontSize: '13px', color: '#6b7280', margin: 0 }}>Loading…</p>}
      {error && <p style={{ fontSize: '13px', color: '#dc2626', margin: 0 }}>{error}</p>}

      {!loading && !error && entries.length === 0 && (
        <p style={{ fontSize: '13px', color: '#9ca3af', margin: 0 }}>
          No prints recorded yet for this invoice.
        </p>
      )}

      {!loading && entries.length > 0 && (
        <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '12px' }}>
          <thead>
            <tr style={{ borderBottom: '1px solid #e5e7eb' }}>
              <th style={th}>Type</th>
              <th style={th}>Format</th>
              <th style={th}>Printed By</th>
              <th style={{ ...th, textAlign: 'right' }}>Date & Time</th>
            </tr>
          </thead>
          <tbody>
            {entries.map((e) => (
              <tr key={e.id} style={{ borderBottom: '1px solid #f3f4f6' }}>
                <td style={td}>
                  <span style={{
                    display: 'inline-block',
                    padding: '2px 8px',
                    borderRadius: '10px',
                    fontSize: '11px',
                    fontWeight: 500,
                    background: e.printType === 'Original' ? '#eef2ff' : '#fef9c3',
                    color: e.printType === 'Original' ? '#4f46e5' : '#854d0e',
                  }}>
                    {e.printType}{e.copyNumber ? ` · copy ${e.copyNumber}` : ''}
                  </span>
                  {e.reason && <div style={{ fontSize: '11px', color: '#6b7280', marginTop: '2px' }}>Reason: {e.reason}</div>}
                </td>
                <td style={td}>{e.receiptFormat}</td>
                <td style={td}>{e.printedByUserName}</td>
                <td style={{ ...td, textAlign: 'right', color: '#6b7280' }}>
                  {new Date(e.printedAt).toLocaleString('en-IN', {
                    day: '2-digit', month: 'short', year: 'numeric',
                    hour: '2-digit', minute: '2-digit',
                  })}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  );
}

const th: React.CSSProperties = {
  padding: '6px 8px',
  textAlign: 'left',
  fontWeight: 600,
  color: '#374151',
  fontSize: '11px',
};

const td: React.CSSProperties = {
  padding: '7px 8px',
  color: '#374151',
};