// W3 slice 5 (NR-13, NR-24; check W3-03): supplier invoice files taken in for review.
// Taking in a file changes no stock and no money. The same file twice opens the first document.
import { useCallback, useEffect, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { STATUS_LABEL, supplierDocumentService } from '../../services/purchasing/supplierDocumentService';
import type { SupplierDocumentList, SupplierDocumentStatus } from '../../types/supplierDocument';

const ALLOWED = ['application/pdf', 'image/png', 'image/jpeg'];

export default function SupplierDocumentsPage() {
  const navigate = useNavigate();
  const [status, setStatus] = useState<SupplierDocumentStatus | ''>('');
  const [list, setList] = useState<SupplierDocumentList | null>(null);
  const [file, setFile] = useState<File | null>(null);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);

  const load = useCallback(() => {
    supplierDocumentService.list(status || undefined)
      .then(setList)
      .catch(() => setError('Documents could not be loaded.'));
  }, [status]);
  useEffect(load, [load]);

  const takeIn = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');
    if (!file) { setError('Choose a PDF, PNG or JPEG file.'); return; }
    if (file.type && !ALLOWED.includes(file.type)) { setError('Only PDF, PNG and JPEG files can be taken in.'); return; }
    setBusy(true);
    try {
      const doc = await supplierDocumentService.takeIn(file);
      navigate(`/supplier-documents/${doc.documentId}${doc.isDuplicate ? '?duplicate=1' : ''}`);
    } catch (err: any) {
      setError(err?.response?.data?.error ?? 'The file could not be taken in.');
    } finally {
      setBusy(false);
    }
  };

  const cell: React.CSSProperties = { padding: '8px', borderBottom: '1px solid var(--rs-neutral-200, #eee)' };
  return (
    <div style={{ padding: '32px', maxWidth: '1000px' }}>
      <h2 style={{ fontSize: '22px', fontWeight: 600, margin: '0 0 4px 0' }}>Supplier documents</h2>
      <p style={{ margin: '0 0 8px 0', fontSize: '13px' }}><Link to="/supplier-documents/templates">Reading templates and item matches →</Link></p>
      <p style={{ fontSize: '14px', color: 'var(--rs-neutral-600)', margin: '0 0 20px 0' }}>
        Take in a supplier's bill (PDF or photo). A person checks the draft and approves it. Nothing is added to stock or the supplier balance until an approved draft is posted.
      </p>
      {error && <div role="alert" style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', color: 'var(--rs-danger)', marginBottom: '16px' }}>{error}</div>}

      <form onSubmit={takeIn} style={{ display: 'flex', gap: '12px', alignItems: 'center', marginBottom: '24px' }}>
        <input aria-label="Supplier bill file" type="file" accept=".pdf,.png,.jpg,.jpeg,application/pdf,image/png,image/jpeg"
               onChange={e => setFile(e.target.files?.[0] ?? null)} />
        <button type="submit" disabled={busy} className="rms-button">{busy ? 'Taking in…' : 'Take in file'}</button>
      </form>

      <div style={{ marginBottom: '12px' }}>
        <label htmlFor="sd-status" style={{ fontSize: '13px', marginRight: '8px' }}>Show</label>
        <select id="sd-status" value={status} onChange={e => setStatus(e.target.value as SupplierDocumentStatus | '')}>
          <option value="">All</option>
          {(Object.keys(STATUS_LABEL) as SupplierDocumentStatus[]).map(s => <option key={s} value={s}>{STATUS_LABEL[s]}</option>)}
        </select>
      </div>

      {/* W3 slice 8: review queue counts (all documents). "Needs review" is listed oldest first. */}
      {list?.statusCounts && (
        <div data-testid="sd-counts" style={{ display: 'flex', gap: '8px', flexWrap: 'wrap', marginBottom: '12px' }}>
          {(Object.keys(STATUS_LABEL) as SupplierDocumentStatus[]).map(st => (
            <button key={st} type="button" className="rms-button" onClick={() => setStatus(st)}
                    style={{ fontWeight: status === st ? 600 : 400 }}>
              {STATUS_LABEL[st]}: {list.statusCounts?.[st] ?? 0}
            </button>
          ))}
        </div>
      )}
      {list && list.items.length === 0 && <p>No documents.</p>}
      {list && list.items.length > 0 && (
        <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '13px' }}>
          <thead><tr>{['Taken in', 'File', 'Bill number', 'Status', 'How read', 'Lines', 'Not matched', 'To check'].map(h => <th key={h} style={{ ...cell, textAlign: 'left' }}>{h}</th>)}</tr></thead>
          <tbody>
            {list.items.map(d => (
              <tr key={d.documentId}>
                <td style={cell}>{new Date(d.createdAt).toLocaleString('en-IN')}</td>
                <td style={cell}><Link to={`/supplier-documents/${d.documentId}`}>{d.fileName}</Link></td>
                <td style={cell}>{d.billNumber || '—'}</td>
                <td style={cell}>{STATUS_LABEL[d.status] ?? d.status}</td>
                <td style={cell}>{d.extractionMethod === 'Manual' ? 'Typed by hand' : d.extractionMethod}</td>
                <td style={cell}>{d.lineCount ?? '—'}</td>
                <td style={{ ...cell, color: (d.notMatchedCount ?? 0) > 0 ? 'var(--rs-danger)' : undefined }}>{d.notMatchedCount ?? '—'}</td>
                <td style={{ ...cell, color: (d.toCheckCount ?? 0) > 0 ? 'var(--rs-danger)' : undefined }}>{d.toCheckCount ?? '—'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  );
}
