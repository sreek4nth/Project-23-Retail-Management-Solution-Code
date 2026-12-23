// C3 - Catalog bulk import.
// Upload CSV -> preview per-row status -> commit.
// Surfaces ImportCommitOutcome.Conflict (DEF-C3-04) with per-field Notes.
// CSV parsing lives in services/catalog/catalogImportCsv.ts (pure, testable).

// W5 slice 4 (W5-04): the commit runs as a bulk job with a receipt (job number, time taken, rows not imported) and an
// operation ID (a lost answer is "not confirmed"; pressing again returns the first receipt). The catalog can be
// exported from here; all receipts are on the Import / export jobs page.
import { useState, type ChangeEvent, type CSSProperties } from 'react';
import { Link } from 'react-router-dom';
import { importService } from '../../services/catalog/importService';
import { UncertainResult } from '../../services/operations/operationKey';
import { UncertainNotice } from '../../components/common/StateNotices';
import ExportCsvButton from '../../components/reports/ExportCsvButton';
import { parseCsv } from '../../services/catalog/catalogImportCsv';
import type {
  ImportRowInput,
  ImportPreviewResponse,
  ImportCommitResponse,
  ImportRowStatus,
  ImportCommitOutcome,
} from '../../types/catalogImport';

const previewStatusStyle: Record<ImportRowStatus, { bg: string; fg: string }> = {
  Valid:             { bg: '#e6f4ea', fg: '#1a7f37' },
  Invalid:           { bg: 'var(--rs-danger-bg)', fg: 'var(--rs-danger)' },
  DuplicateInFile:   { bg: '#fff4ce', fg: '#8a6d00' },
  DuplicateInDb:     { bg: '#fff4ce', fg: '#8a6d00' },
};

const commitOutcomeStyle: Record<ImportCommitOutcome, { bg: string; fg: string }> = {
  Imported:         { bg: '#e6f4ea', fg: '#1a7f37' },
  AlreadyImported:  { bg: 'var(--rs-neutral-100)', fg: 'var(--rs-neutral-600)' },
  SkippedInvalid:   { bg: 'var(--rs-danger-bg)', fg: 'var(--rs-danger)' },
  Conflict:         { bg: '#fde2e1', fg: '#a8071a' },
};

function pill(text: string, style: { bg: string; fg: string }) {
  return (
    <span style={{
      display: 'inline-block',
      background: style.bg,
      color: style.fg,
      padding: '2px 8px',
      borderRadius: '4px',
      fontSize: '12px',
      fontWeight: 500,
    }}>
      {text}
    </span>
  );
}

export default function CatalogImportPage() {
  const [rows, setRows] = useState<ImportRowInput[]>([]);
  const [fileName, setFileName] = useState('');
  const [preview, setPreview] = useState<ImportPreviewResponse | null>(null);
  const [committed, setCommitted] = useState<ImportCommitResponse | null>(null);
  const [loading, setLoading] = useState(false);
  const [committing, setCommitting] = useState(false);
  const [pageError, setPageError] = useState('');
  const [uncertainKey, setUncertainKey] = useState('');

  const reset = () => {
    setRows([]); setFileName(''); setPreview(null); setCommitted(null); setPageError('');
  };

  const handleFile = async (e: ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file) return;
    setPageError('');
    setPreview(null);
    setCommitted(null);
    setFileName(file.name);
    try {
      const text = await file.text();
      const parsed = parseCsv(text);
      if (parsed.length === 0) {
        setPageError('No data rows found in the file.');
        setRows([]);
        return;
      }
      setRows(parsed);
    } catch {
      setPageError('Could not read the file.');
      setRows([]);
    }
  };

  const handlePreview = async () => {
    if (rows.length === 0) return;
    setLoading(true); setPageError(''); setCommitted(null);
    try {
      const res = await importService.preview(rows);
      setPreview(res.data);
    } catch (err: any) {
      setPageError(err?.response?.data?.error ?? 'Preview failed.');
    } finally {
      setLoading(false);
    }
  };

  const handleCommit = async () => {
    if (!preview) return;
    setCommitting(true); setPageError(''); setUncertainKey('');
    try {
      const res = await importService.commit({
        previewBatchId: preview.previewBatchId,
        batchHash: preview.batchHash,
        fileName: fileName || undefined,
        rows,
      });
      setCommitted(res);
    } catch (err: any) {
      if (err instanceof UncertainResult) setUncertainKey(err.operationKey);
      else if (err?.response?.status === 429) setPageError(err?.response?.data?.error ?? 'Another import or export is running. Try again in a minute.');
      else setPageError(err?.response?.data?.error ?? 'Commit failed.');
    } finally {
      setCommitting(false);
    }
  };

  const validCount = preview?.validRows ?? 0;
  const canCommit = preview !== null && validCount > 0 && !committing && !committed;

  return (
    <div style={{ padding: '24px', maxWidth: '1100px', margin: '0 auto' }}>
      <div style={{
        background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', padding: '20px 24px',
        marginBottom: '20px', border: '1px solid var(--rs-neutral-300)',
        display: 'flex', alignItems: 'center', justifyContent: 'space-between',
      }}>
        <div>
          <h1 style={{ fontSize: '20px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: 0 }}>
            Catalog Bulk Import
          </h1>
          <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '4px 0 0 0' }}>
            Upload a CSV, review the preview, then commit. Manager only.
          </p>
        </div>
        <div style={{ display: 'flex', gap: '8px', alignItems: 'center' }}>
          <ExportCsvButton path="/catalog/export/master" fallbackFileName="catalog-master-export.csv" />
          <Link to="/bulk-jobs" style={{ fontSize: '13px' }}>Import / export jobs</Link>
          <button onClick={reset} style={{
            background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)',
            color: 'var(--rs-neutral-900)', padding: '8px 16px', borderRadius: 'var(--rs-radius)',
            fontSize: '13px', cursor: 'pointer',
          }}>
            Reset
          </button>
        </div>
      </div>
      {uncertainKey && <UncertainNotice operationKey={uncertainKey} />}

      {pageError && (
        <div style={{
          background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)',
          color: 'var(--rs-danger)', padding: '12px 16px', borderRadius: 'var(--rs-radius)',
          marginBottom: '16px', fontSize: '13px',
        }}>
          {pageError}
        </div>
      )}

      <div style={{
        background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)',
        border: '1px solid var(--rs-neutral-300)', padding: '16px 20px', marginBottom: '16px',
      }}>
        <div style={{ fontSize: '13px', fontWeight: 600, color: 'var(--rs-neutral-900)', marginBottom: '8px' }}>
          1. Select CSV file
        </div>
        <input type="file" accept=".csv,text/csv" onChange={handleFile} data-testid="csv-input" />
        {fileName && (
          <div style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', marginTop: '8px' }}>
            {fileName} - {rows.length} row{rows.length === 1 ? '' : 's'} parsed
          </div>
        )}
      </div>

      {rows.length > 0 && (
        <div style={{
          background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)',
          border: '1px solid var(--rs-neutral-300)', padding: '16px 20px', marginBottom: '16px',
        }}>
          <div style={{
            display: 'flex', alignItems: 'center', justifyContent: 'space-between', marginBottom: '12px',
          }}>
            <div style={{ fontSize: '13px', fontWeight: 600, color: 'var(--rs-neutral-900)' }}>
              2. Preview
            </div>
            <button
              onClick={handlePreview}
              disabled={loading}
              data-testid="preview-button"
              style={{
                background: 'var(--rs-primary)', color: 'var(--rs-white)', border: 'none',
                padding: '8px 16px', borderRadius: 'var(--rs-radius)', fontSize: '13px',
                fontWeight: 500, cursor: loading ? 'not-allowed' : 'pointer',
                opacity: loading ? 0.6 : 1,
              }}
            >
              {loading ? 'Validating...' : 'Validate batch'}
            </button>
          </div>

          {preview && (
            <>
              <div style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', marginBottom: '8px' }}>
                {preview.totalRows} row{preview.totalRows === 1 ? '' : 's'} -{' '}
                <strong>{preview.validRows}</strong> valid,{' '}
                <strong>{preview.invalidRows}</strong> invalid,{' '}
                <strong>{preview.duplicateInFileRows}</strong> duplicate in file,{' '}
                <strong>{preview.duplicateInDbRows}</strong> already in catalog
              </div>
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '13px' }}>
                <thead>
                  <tr style={{ background: 'var(--rs-neutral-100)', borderBottom: '1px solid var(--rs-neutral-300)' }}>
                    <th style={th}>Row</th>
                    <th style={th}>SKU</th>
                    <th style={th}>Product Code</th>
                    <th style={th}>Status</th>
                    <th style={th}>Errors</th>
                  </tr>
                </thead>
                <tbody>
                  {preview.rows.map((r, i) => (
                    <tr key={r.rowNumber} style={{
                      borderBottom: i < preview.rows.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none',
                    }}>
                      <td style={td}>{r.rowNumber}</td>
                      {/* The preview result carries only the row number; the SKU and code come from the parsed file row. */}
                      <td style={tdMono}>{r.sku || rows.find((x) => x.rowNumber === r.rowNumber)?.sku || '-'}</td>
                      <td style={tdMono}>{r.productCode || rows.find((x) => x.rowNumber === r.rowNumber)?.productCode || '-'}</td>
                      <td style={td}>{pill(r.status, previewStatusStyle[r.status])}</td>
                      <td style={td}>{r.errors.length === 0 ? '-' : r.errors.join('; ')}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </>
          )}
        </div>
      )}

      {preview && (
        <div style={{
          background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)',
          border: '1px solid var(--rs-neutral-300)', padding: '16px 20px', marginBottom: '16px',
        }}>
          <div style={{
            display: 'flex', alignItems: 'center', justifyContent: 'space-between', marginBottom: '12px',
          }}>
            <div style={{ fontSize: '13px', fontWeight: 600, color: 'var(--rs-neutral-900)' }}>
              3. Commit
            </div>
            <button
              onClick={handleCommit}
              disabled={!canCommit}
              data-testid="commit-button"
              style={{
                background: 'var(--rs-primary)', color: 'var(--rs-white)', border: 'none',
                padding: '8px 16px', borderRadius: 'var(--rs-radius)', fontSize: '13px',
                fontWeight: 500, cursor: canCommit ? 'pointer' : 'not-allowed',
                opacity: canCommit ? 1 : 0.5,
              }}
            >
              {committing ? 'Committing...' : `Commit ${validCount} valid row${validCount === 1 ? '' : 's'}`}
            </button>
          </div>
          {validCount === 0 && (
            <div style={{ fontSize: '13px', color: 'var(--rs-danger)' }}>
              No valid rows to commit. Correct the file and re-preview.
            </div>
          )}

          {committed && (
            <>
              <div style={{ fontSize: '13px', color: 'var(--rs-neutral-900)', marginBottom: '8px' }}>
                Committed {committed.importedRows} imported,{' '}
                {committed.alreadyImportedRows} already imported,{' '}
                {committed.skippedInvalidRows} skipped invalid,{' '}
                <strong data-testid="conflict-count" style={{ color: committed.conflictRows > 0 ? '#a8071a' : undefined }}>
                  {committed.conflictRows} conflict{committed.conflictRows === 1 ? '' : 's'}
                </strong>.
              </div>
              {committed.jobId && (
                <div data-testid="job-receipt" style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginBottom: '8px' }}>
                  Job {committed.jobId.slice(0, 8)} · {committed.durationMs ?? 0} ms · {committed.rejectedRows ?? 0} row(s) not imported
                  {' '}(see <Link to="/bulk-jobs">Import / export jobs</Link> for the rejection log).
                </div>
              )}
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '13px' }}>
                <thead>
                  <tr style={{ background: 'var(--rs-neutral-100)', borderBottom: '1px solid var(--rs-neutral-300)' }}>
                    <th style={th}>Row</th>
                    <th style={th}>SKU</th>
                    <th style={th}>Outcome</th>
                    <th style={th}>Notes</th>
                  </tr>
                </thead>
                <tbody>
                  {committed.rows.map((r, i) => (
                    <tr
                      key={r.rowNumber}
                      data-testid={`commit-row-${r.rowNumber}`}
                      style={{
                        borderBottom: i < committed.rows.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none',
                      }}
                    >
                      <td style={td}>{r.rowNumber}</td>
                      <td style={tdMono}>{r.sku || '-'}</td>
                      <td style={td}>{pill(r.outcome, commitOutcomeStyle[r.outcome])}</td>
                      <td style={td}>
                        {r.notes.length === 0 ? '-' : r.notes.join(', ')}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </>
          )}
        </div>
      )}
    </div>
  );
}

const th: CSSProperties = {
  textAlign: 'left', padding: '10px 12px', color: 'var(--rs-neutral-600)', fontWeight: 500,
};
const td: CSSProperties = { padding: '10px 12px', color: 'var(--rs-neutral-900)' };
const tdMono: CSSProperties = {
  padding: '10px 12px', fontFamily: 'monospace', fontSize: '12px', color: 'var(--rs-neutral-600)',
};