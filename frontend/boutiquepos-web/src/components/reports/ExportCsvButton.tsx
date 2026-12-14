// src/components/reports/ExportCsvButton.tsx
// C4 final run (E.4, VAL-REPORT-03): the owner report endpoints return CSV with
// ?format=csv (formula-like text neutralised, commas/newlines quoted, HSN kept as
// text - CsvExporter) but no screen offered an export. Downloads the file the
// server produces; nothing is formatted client-side.

import { useState } from 'react';
import apiClient from '../../api/apiClient';
import { getApiError } from '../../api/apiError';

interface Props {
  path: string;                                   // e.g. '/reports/tax-hsn'
  params?: Record<string, string>;
  fallbackFileName: string;
  disabled?: boolean;
}

export default function ExportCsvButton({ path, params, fallbackFileName, disabled }: Props) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');

  const download = async () => {
    setBusy(true);
    setError('');
    try {
      const res = await apiClient.get(path, { params: { ...params, format: 'csv' }, responseType: 'blob' });
      const disposition: string = res.headers?.['content-disposition'] ?? '';
      const match = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(disposition);
      const fileName = match ? decodeURIComponent(match[1]) : fallbackFileName;
      const url = URL.createObjectURL(res.data as Blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = fileName;
      document.body.appendChild(a);
      a.click();
      a.remove();
      URL.revokeObjectURL(url);
    } catch (err) {
      setError(getApiError(err, 'Could not export the CSV.').message);
    } finally {
      setBusy(false);
    }
  };

  return (
    <span style={{ display: 'inline-flex', flexDirection: 'column', alignItems: 'flex-end', gap: '4px' }}>
      <button
        onClick={download}
        disabled={disabled || busy}
        data-testid="export-csv"
        style={{
          background: 'var(--rs-white)', border: '1px solid var(--rs-primary)', color: 'var(--rs-primary)',
          borderRadius: 'var(--rs-radius)', padding: '8px 16px', fontSize: '13px', fontWeight: 600,
          cursor: disabled || busy ? 'not-allowed' : 'pointer', opacity: disabled ? 0.5 : 1,
        }}
      >
        {busy ? 'Exporting…' : '⬇ Export CSV'}
      </button>
      {error && <span style={{ fontSize: '12px', color: 'var(--rs-danger)' }}>{error}</span>}
    </span>
  );
}
