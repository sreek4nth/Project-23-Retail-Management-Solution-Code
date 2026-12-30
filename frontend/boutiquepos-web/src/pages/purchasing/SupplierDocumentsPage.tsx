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

  // P3 (productization): the design package's layout, rebuilt here. Same upload checks, filter, counts and list.
  // The note says how a bill for a purchase order is posted (from its goods receipt), so stock is not added twice.
  const tone = (s: string) => ({ ReviewRequired: 'is-warning', Approved: 'is-info', Posted: 'is-success', Rejected: 'is-danger' } as Record<string, string>)[s] ?? '';
  const howRead = (m: string) => ({ Manual: 'Typed by hand', PdfText: 'PDF text', Ocr: 'Photo (OCR)' } as Record<string, string>)[m] ?? m;
  return (
    <div className="ui-page rms-sd">
      <div className="ui-head">
        <div>
          <h1 className="ui-title">Supplier documents</h1>
          <p className="ui-sub">
            Take in a supplier's bill (PDF or photo). A person checks the draft and approves it. Nothing is added to stock or the supplier balance until an approved draft is posted.
          </p>
        </div>
        <div className="ui-actions">
          <Link className="ui-button" to="/supplier-documents/templates">Reading templates and item matches →</Link>
        </div>
      </div>
      <p className="ui-note is-info" data-testid="sd-po-note">
        Posting an approved bill here makes a new direct purchase. If the goods were ordered on a purchase order, receive them on that order and post the bill from its goods receipt instead, or the stock is added twice.
      </p>
      {error && <div role="alert" className="ui-note is-danger">{error}</div>}

      <form onSubmit={takeIn} className="ui-panel rms-sd-upload">
        <strong>Take in a bill</strong>
        <input aria-label="Supplier bill file" type="file" accept=".pdf,.png,.jpg,.jpeg,application/pdf,image/png,image/jpeg"
               onChange={e => setFile(e.target.files?.[0] ?? null)} />
        <button type="submit" disabled={busy} className="ui-button is-primary">{busy ? 'Taking in…' : 'Take in file'}</button>
        <span className="ui-sub">PDF, PNG or JPEG. The same file twice opens the first one.</span>
      </form>

      <div className="ui-filters" style={{ marginTop: '16px' }}>
        <label htmlFor="sd-status">Show
          <select id="sd-status" value={status} onChange={e => setStatus(e.target.value as SupplierDocumentStatus | '')}>
            <option value="">All</option>
            {(Object.keys(STATUS_LABEL) as SupplierDocumentStatus[]).map(s => <option key={s} value={s}>{STATUS_LABEL[s]}</option>)}
          </select>
        </label>
      </div>

      {/* W3 slice 8: review queue counts (all documents). "Needs review" is listed oldest first. */}
      {list?.statusCounts && (
        <div data-testid="sd-counts" className="rms-sd-counts">
          {(Object.keys(STATUS_LABEL) as SupplierDocumentStatus[]).map(st => (
            <button key={st} type="button" className="ui-button" aria-pressed={status === st} onClick={() => setStatus(st)}>
              {STATUS_LABEL[st]}: {list.statusCounts?.[st] ?? 0}
            </button>
          ))}
        </div>
      )}
      {list && list.items.length === 0 && <div className="ui-panel rms-empty"><p>No documents.</p></div>}
      {list && list.items.length > 0 && (
        <div className="ui-panel is-flush">
          <div className="ui-table-wrap">
            <table className="ui-table">
              <thead><tr><th>Taken in</th><th>File</th><th>Bill number</th><th>Status</th><th>How read</th><th className="num">Lines</th><th className="num">Not matched</th><th className="num">To check</th></tr></thead>
              <tbody>
                {list.items.map(d => (
                  <tr key={d.documentId}>
                    <td>{new Date(d.createdAt).toLocaleString('en-IN')}</td>
                    <td><Link to={`/supplier-documents/${d.documentId}`}>{d.fileName}</Link></td>
                    <td>{d.billNumber || '—'}</td>
                    <td><span className={`ui-status ${tone(d.status)}`}>{STATUS_LABEL[d.status] ?? d.status}</span></td>
                    <td>{howRead(d.extractionMethod)}</td>
                    <td className="num">{d.lineCount ?? '—'}</td>
                    <td className="num" style={{ color: (d.notMatchedCount ?? 0) > 0 ? 'var(--rs-danger)' : undefined }}>{d.notMatchedCount ?? '—'}</td>
                    <td className="num" style={{ color: (d.toCheckCount ?? 0) > 0 ? 'var(--rs-danger)' : undefined }}>{d.toCheckCount ?? '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
    </div>
  );
}
