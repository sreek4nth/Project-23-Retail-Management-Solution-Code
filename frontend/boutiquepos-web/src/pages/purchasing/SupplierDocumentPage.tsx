// W3 slice 5 (NR-13, NR-24; DOC-11..15; check W3-03): one supplier document - the source file, the
// draft a person types or checks, approval of that exact version, posting once, and the processing log.
import { useEffect, useState } from 'react';
import { Link, useParams, useSearchParams } from 'react-router-dom';
import VariantPicker, { variantLabel } from '../../components/catalog/VariantPicker';
import ReviewWorkspacePanel from '../../components/supplierDocuments/ReviewWorkspacePanel';
import { supplierService } from '../../services/supplier/supplierService';
import { parsePlace, placeValue, stockPlacesService } from '../../services/stock/stockPlacesService';
import { STATUS_LABEL, supplierDocumentService } from '../../services/purchasing/supplierDocumentService';
import { supplierTemplateService } from '../../services/purchasing/supplierTemplateService';
import { extractionProviderService } from '../../services/purchasing/extractionProviderService';
import type { SupplierListItem } from '../../types/supplier';
import type { StockPlace } from '../../types/stockPlaces';
import type { SupplierDocument, SupplierDocumentDraft, SupplierDocumentDraftLine, SupplierDocumentReview, SupplierDocumentTemplate } from '../../types/supplierDocument';

const money = (n: number) => `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;
const num = (v: string) => (v.trim() === '' ? 0 : Number(v));

// Bill total of a draft, as on the supplier's bill (for the reviewer to compare with the paper).
export function draftTotal(d: SupplierDocumentDraft): number {
  const lines = d.lines.reduce((s, l) => s + l.quantity * l.unitCost - l.lineDiscountAmount + l.taxAmount, 0);
  return Math.round((lines - d.billDiscountAmount + d.freightAmount + d.otherChargesAmount + d.roundingAmount) * 100) / 100;
}

const emptyLine = (): SupplierDocumentDraftLine => ({ supplierItemText: '', productVariantId: null, productLabel: null, quantity: 0, freeQuantity: 0, unitCost: 0, lineDiscountAmount: 0, taxRate: 0, taxAmount: 0 });

export default function SupplierDocumentPage() {
  const { documentId = '' } = useParams();
  const [search] = useSearchParams();
  const [doc, setDoc] = useState<SupplierDocument | null>(null);
  const [draft, setDraft] = useState<SupplierDocumentDraft | null>(null);
  const [dirty, setDirty] = useState(false);
  const [suppliers, setSuppliers] = useState<SupplierListItem[]>([]);
  const [places, setPlaces] = useState<StockPlace[]>([]);
  const [fileUrl, setFileUrl] = useState('');
  const [reason, setReason] = useState('');
  const [templates, setTemplates] = useState<SupplierDocumentTemplate[]>([]);   // W3 slice 6
  const [templateId, setTemplateId] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);

  const [review, setReview] = useState<SupplierDocumentReview | null>(null);   // W3 slice 8

  const show = (d: SupplierDocument) => {
    setDoc(d); setDraft(structuredClone(d.draft)); setDirty(false);
    supplierDocumentService.review(d.documentId).then(setReview).catch(() => setReview(null));
  };

  useEffect(() => {
    let active = true;
    supplierDocumentService.get(documentId).then(d => { if (active) show(d); }).catch(() => { if (active) setError('Document not found.'); });
    supplierService.getAll({ isActive: true }).then(l => { if (active) setSuppliers(l.filter(s => s.isActive)); }).catch(() => undefined);
    stockPlacesService.places().then(({ data }) => { if (active) setPlaces(data); }).catch(() => undefined);
    supplierTemplateService.list().then(l => { if (active) setTemplates(l.filter(t => t.isActive)); }).catch(() => undefined);
    let url = '';
    supplierDocumentService.file(documentId).then(b => { url = URL.createObjectURL(b); if (active) setFileUrl(url); }).catch(() => undefined);
    return () => { active = false; if (url) URL.revokeObjectURL(url); };
  }, [documentId]);

  if (!doc || !draft) return <div style={{ padding: '32px' }}>{error || 'Loading…'}</div>;
  const editable = doc.status === 'ReviewRequired' || doc.status === 'Approved' || doc.status === 'Received';
  const change = (patch: Partial<SupplierDocumentDraft>) => { setDraft({ ...draft, ...patch }); setDirty(true); };
  const changeLine = (i: number, patch: Partial<SupplierDocumentDraftLine>) =>
    change({ lines: draft.lines.map((l, j) => (j === i ? { ...l, ...patch } : l)) });

  const act = async (work: () => Promise<SupplierDocument>, fallback: string) => {
    setError('');
    setBusy(true);
    try { show(await work()); }
    catch (err: any) { setError(err?.response?.data?.error ?? fallback); }
    finally { setBusy(false); }
  };

  const input: React.CSSProperties = { width: '100%', padding: '6px 8px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', fontSize: '13px', boxSizing: 'border-box' };
  const label: React.CSSProperties = { display: 'block', fontSize: '12px', fontWeight: 500, marginBottom: '4px' };
  const box: React.CSSProperties = { background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '16px', marginBottom: '16px' };
  // W3 slice 8: values the reading was not sure of are shown with a red border and "to check" title.
  const toCheck = (field: string) => draft.uncertainFields.some(f => f === field || f.startsWith(field + '.'));
  const lineToCheck = (i: number, field: string) => draft.uncertainFields.some(f => f === `lines[${i}]` || f === `lines[${i}].${field}`);
  const mark = (flag: boolean): React.CSSProperties => (flag ? { ...input, border: '2px solid var(--rs-danger)' } : input);
  const numberBox = (aria: string, value: number, set: (n: number) => void, step = '0.01', flagged = false) => (
    <input aria-label={aria} type="number" step={step} disabled={!editable} value={value === 0 ? '' : value} onChange={e => set(num(e.target.value))}
           style={mark(flagged)} title={flagged ? 'To check against the file' : undefined} aria-invalid={flagged || undefined} />
  );
  const isPdf = doc.contentType === 'application/pdf';

  return (
    <div style={{ padding: '32px', maxWidth: '1300px' }}>
      <p><Link to="/supplier-documents">← Supplier documents</Link></p>
      <h2 style={{ fontSize: '20px', fontWeight: 600, margin: '0 0 4px 0' }}>{doc.fileName}</h2>
      <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '0 0 12px 0' }} data-testid="sd-state">
        {STATUS_LABEL[doc.status] ?? doc.status} · draft version {doc.draftVersion}
        {doc.approvedVersion ? ` · approved version ${doc.approvedVersion}` : ''} · {doc.pageCount ?? 1} page(s) · {(doc.sizeBytes / 1024).toFixed(0)} KB
        {' · '}{doc.extractionMethod === 'Manual' ? 'typed by hand'
          : doc.templateVersion ? `read with template "${doc.templateName ?? ''}" version ${doc.templateVersion}` : `read by ${doc.extractionMethod}`}
        {doc.textSource === 'Ocr' ? ' · scan read by OCR' : ''}
      </p>
      {(search.get('duplicate') === '1' || doc.isDuplicate) && (
        <div role="status" style={{ ...box, background: 'var(--rs-warning-bg, #fff7e0)' }}>This exact file was taken in before. This is the first document; no new one was made.</div>
      )}
      {error && <div role="alert" style={{ ...box, background: 'var(--rs-danger-bg)', borderColor: 'var(--rs-danger)', color: 'var(--rs-danger)' }}>{error}</div>}
      {doc.status === 'Posted' && (
        <div role="status" style={{ ...box, background: 'var(--rs-success-bg)', borderColor: 'var(--rs-success)' }}>
          Posted once through the normal direct purchase.{' '}
          {doc.postedPurchaseOrderId && <Link to={`/purchase-orders/${doc.postedPurchaseOrderId}/reconciliation`}>See quantities</Link>}
          {doc.postedSupplierBillId && <>{' · '}<Link to={`/supplier-bills/${doc.postedSupplierBillId}/costing`}>See bill and costing</Link></>}
        </div>
      )}
      {doc.status === 'Rejected' && <div role="status" style={box}>Rejected: {doc.rejectedReason}</div>}

      <div style={{ display: 'grid', gridTemplateColumns: 'minmax(300px, 1fr) minmax(500px, 1.4fr)', gap: '16px', alignItems: 'start' }}>
        <div style={box}>
          <p style={{ fontWeight: 600, margin: '0 0 8px 0' }}>Source file</p>
          {!fileUrl && <p>Loading file…</p>}
          {/* W3-10: Chrome refuses PDFs inside a sandboxed frame. The file is our own copy (checked as a PDF by its first
              bytes when taken in), shown by the browser's PDF viewer from a local blob address. */}
          {fileUrl && isPdf && <iframe title="Source file" src={fileUrl} style={{ width: '100%', height: '640px', border: 'none' }} />}
          {fileUrl && <p style={{ fontSize: '12px', margin: '4px 0' }}><a href={fileUrl} target="_blank" rel="noopener noreferrer">Open the file in a new tab</a></p>}
          {fileUrl && !isPdf && <img alt="Source file" src={fileUrl} style={{ maxWidth: '100%' }} />}
          <p style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', wordBreak: 'break-all' }}>SHA-256 {doc.sha256}</p>
          {doc.extractedText && (
            <details>
              <summary style={{ fontSize: '12px', cursor: 'pointer' }}>{doc.textSource === 'Ocr' ? 'Text read from the scan (OCR)' : 'Text read from the PDF'}</summary>
              <pre data-testid="sd-text" style={{ fontSize: '11px', whiteSpace: 'pre-wrap', maxHeight: '300px', overflow: 'auto' }}>{doc.extractedText}</pre>
            </details>
          )}
          {doc.textSource === 'Ocr' && (doc.unsureWords?.length ?? 0) > 0 && (
            <p data-testid="sd-unsure" style={{ fontSize: '12px', color: 'var(--rs-danger)' }}>
              The scan reader was not sure of: {doc.unsureWords!.slice(0, 20).join(', ')}{doc.unsureWords!.length > 20 ? '…' : ''}. Lines with these words are marked to check.
            </p>
          )}
          {editable && (
            <div style={{ marginTop: '8px', display: 'flex', gap: '6px', flexWrap: 'wrap', alignItems: 'center' }}>
              <select aria-label="Template" value={templateId} onChange={e => setTemplateId(e.target.value)} style={{ fontSize: '12px' }}>
                <option value="">Template that matches the file</option>
                {templates.map(t => <option key={t.templateId} value={t.templateId}>{t.supplierName}: {t.name} (v{t.version})</option>)}
              </select>
              <button type="button" disabled={busy || dirty} className="rms-button"
                      onClick={() => act(() => supplierTemplateService.readDocument(doc.documentId, templateId || undefined), 'The file could not be read with a template.')}>
                Read into draft
              </button>
              {doc.providerEnabled && (
                <button type="button" disabled={busy || dirty} className="rms-button"
                        onClick={() => act(() => extractionProviderService.readDocument(doc.documentId), 'The optional provider could not read the file.')}>
                  Read with optional provider
                </button>
              )}
              <span style={{ fontSize: '11px', color: 'var(--rs-neutral-600)' }}>Makes a new draft version; any approval must be given again.</span>
            </div>
          )}
        </div>

        <div>
          <div style={box}>
            <p style={{ fontWeight: 600, margin: '0 0 8px 0' }}>Draft (check every value against the file)</p>
            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(2, 1fr)', gap: '10px' }}>
              <div>
                <label htmlFor="sd-supplier" style={label}>Supplier</label>
                <select id="sd-supplier" disabled={!editable} value={draft.supplierId ?? ''} onChange={e => change({ supplierId: e.target.value || null })} style={input}>
                  <option value="">Choose…</option>
                  {suppliers.map(s => <option key={s.supplierId} value={s.supplierId}>{s.supplierCode} – {s.name}</option>)}
                </select>
              </div>
              <div>
                <label htmlFor="sd-bill" style={label}>Supplier bill number</label>
                <input id="sd-bill" maxLength={100} disabled={!editable} value={draft.billNumber ?? ''} onChange={e => change({ billNumber: e.target.value })} style={mark(toCheck('billNumber'))} aria-invalid={toCheck('billNumber') || undefined} />
              </div>
              <div>
                <label htmlFor="sd-date" style={label}>Bill date</label>
                <input id="sd-date" type="date" disabled={!editable} value={draft.billDate ?? ''} onChange={e => change({ billDate: e.target.value || null })} style={mark(toCheck('billDate'))} aria-invalid={toCheck('billDate') || undefined} />
              </div>
              <div>
                <label htmlFor="sd-place" style={label}>Receive at</label>
                <select id="sd-place" disabled={!editable}
                        value={draft.receivingKind && draft.receivingLocationId ? placeValue({ kind: draft.receivingKind, locationId: draft.receivingLocationId }) : ''}
                        onChange={e => { const p = parsePlace(e.target.value); change({ receivingKind: p?.kind ?? null, receivingLocationId: p?.locationId ?? null }); }} style={input}>
                  <option value="">Main place</option>
                  {places.map(p => <option key={placeValue(p)} value={placeValue(p)}>{p.label}</option>)}
                </select>
              </div>
            </div>

            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '12px', marginTop: '12px' }}>
              <thead><tr>{['As on bill', 'Our item', 'Qty', 'Free', 'Cost', 'Disc ₹', 'GST %', 'Tax ₹', ''].map(h => <th key={h} style={{ textAlign: 'left', padding: '4px' }}>{h}</th>)}</tr></thead>
              <tbody>
                {draft.lines.map((l, i) => (
                  <tr key={i}>
                    <td style={{ padding: '4px', minWidth: '120px' }}><input aria-label={`Bill text ${i + 1}`} maxLength={200} disabled={!editable} value={l.supplierItemText ?? ''} onChange={e => changeLine(i, { supplierItemText: e.target.value })} style={mark(lineToCheck(i, 'supplierItemText'))} /></td>
                    <td style={{ padding: '4px', minWidth: '180px' }}>
                      {l.productVariantId
                        ? <span>{l.productLabel ?? 'Chosen'} {editable && <button type="button" className="rms-button" onClick={() => changeLine(i, { productVariantId: null, productLabel: null })}>Change</button>}</span>
                        : editable
                          ? <VariantPicker selectedLabel="" onSelect={v => changeLine(i, { productVariantId: v.productVariantId, productLabel: variantLabel(v) })} onClear={() => undefined} />
                          : <em>Not matched</em>}
                    </td>
                    <td style={{ padding: '4px', width: '64px' }}>{numberBox(`Quantity ${i + 1}`, l.quantity, n => changeLine(i, { quantity: n }), '1', lineToCheck(i, 'quantity'))}</td>
                    <td style={{ padding: '4px', width: '56px' }}>{numberBox(`Free ${i + 1}`, l.freeQuantity, n => changeLine(i, { freeQuantity: n }), '1', lineToCheck(i, 'freeQuantity'))}</td>
                    <td style={{ padding: '4px', width: '84px' }}>{numberBox(`Cost ${i + 1}`, l.unitCost, n => changeLine(i, { unitCost: n }), undefined, lineToCheck(i, 'unitCost'))}</td>
                    <td style={{ padding: '4px', width: '72px' }}>{numberBox(`Discount ${i + 1}`, l.lineDiscountAmount, n => changeLine(i, { lineDiscountAmount: n }), undefined, lineToCheck(i, 'lineDiscountAmount'))}</td>
                    <td style={{ padding: '4px', width: '60px' }}>{numberBox(`GST ${i + 1}`, l.taxRate, n => changeLine(i, { taxRate: n }), undefined, lineToCheck(i, 'taxRate'))}</td>
                    <td style={{ padding: '4px', width: '80px' }}>{numberBox(`Tax ${i + 1}`, l.taxAmount, n => changeLine(i, { taxAmount: n }), undefined, lineToCheck(i, 'taxAmount'))}</td>
                    <td style={{ padding: '4px' }}>{editable && <button type="button" className="rms-button" onClick={() => change({ lines: draft.lines.filter((_, j) => j !== i) })}>Remove</button>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            {editable && <button type="button" className="rms-button" style={{ marginTop: '8px' }} onClick={() => change({ lines: [...draft.lines, emptyLine()] })}>Add line</button>}

            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(4, 1fr)', gap: '10px', marginTop: '12px' }}>
              <div><label style={label}>Bill discount ₹</label>{numberBox('Bill discount', draft.billDiscountAmount, n => change({ billDiscountAmount: n }))}</div>
              <div><label style={label}>Freight ₹</label>{numberBox('Freight', draft.freightAmount, n => change({ freightAmount: n }))}</div>
              <div><label style={label}>Other charges ₹</label>{numberBox('Other charges', draft.otherChargesAmount, n => change({ otherChargesAmount: n }))}</div>
              <div><label style={label}>Rounding ₹ (±1)</label>{numberBox('Rounding', draft.roundingAmount, n => change({ roundingAmount: n }))}</div>
            </div>
            <div style={{ display: 'flex', justifyContent: 'flex-end', alignItems: 'center', gap: '10px', marginTop: '10px' }}>
              <label htmlFor="sd-printed" style={{ ...label, margin: 0 }}>Total printed on the bill ₹</label>
              <input id="sd-printed" type="number" step="0.01" disabled={!editable} value={draft.printedTotal ?? ''}
                     onChange={e => change({ printedTotal: e.target.value.trim() === '' ? null : Number(e.target.value) })}
                     style={{ ...mark(toCheck('total')), width: '120px' }} />
            </div>
            <p style={{ textAlign: 'right', fontSize: '14px' }} data-testid="sd-total">Bill total <strong>{money(draftTotal(draft))}</strong>
              {draft.printedTotal != null && Math.round(draft.printedTotal * 100) !== Math.round(draftTotal(draft) * 100)
                ? <span style={{ color: 'var(--rs-danger)' }}> – not the printed total</span> : ' (must match the paper)'}</p>

            {draft.uncertainFields.length > 0 && (
              <div style={{ fontSize: '12px', marginBottom: '8px' }}>
                Not sure: {draft.uncertainFields.join(', ')}{' '}
                {editable && <button type="button" className="rms-button" onClick={() => change({ uncertainFields: [] })}>I checked these</button>}
              </div>
            )}
            {!dirty && doc.problems.length > 0 && (
              <ul data-testid="sd-problems" style={{ fontSize: '12px', color: 'var(--rs-danger)', margin: '0 0 8px 0' }}>{doc.problems.map(p => <li key={p}>{p}</li>)}</ul>
            )}

            {editable && (
              <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
                <button type="button" disabled={busy || !dirty} className="rms-button"
                        onClick={() => act(() => supplierDocumentService.saveDraft(doc.documentId, doc.draftVersion, draft), 'The draft could not be saved.')}>
                  Save draft
                </button>
                {doc.status !== 'Approved' && (
                  <button type="button" disabled={busy || dirty || doc.problems.length > 0} className="rms-button"
                          onClick={() => act(() => supplierDocumentService.approve(doc.documentId, doc.draftVersion), 'The draft could not be approved.')}>
                    Approve version {doc.draftVersion}
                  </button>
                )}
                {doc.status === 'Approved' && (
                  <button type="button" disabled={busy || dirty} className="rms-button" style={{ background: 'var(--rs-primary)', color: 'var(--rs-white)', border: 'none' }}
                          onClick={() => act(() => supplierDocumentService.post(doc.documentId), 'Posting failed. Press Post again: it will not be posted twice.')}>
                    Post purchase
                  </button>
                )}
              </div>
            )}
            {doc.status === 'Approved' && (
              <p className="ui-note is-warning" data-testid="sd-post-note" style={{ marginTop: '8px' }}>
                Post purchase makes a new direct purchase (stock and supplier balance). If these goods were ordered on a purchase order, do not post here: receive them on the order and post the bill from its goods receipt.
              </p>
            )}
            {dirty && <p style={{ fontSize: '12px' }}>Unsaved changes. Save the draft; any approval must then be given again.</p>}
          </div>

          {review && (
            <ReviewWorkspacePanel review={review} unsavedChanges={dirty} canPick={editable && !busy}
                                  onPick={(i, id, label) => changeLine(i, { productVariantId: id, productLabel: label })} />
          )}

          {editable && (
            <div style={box}>
              <label htmlFor="sd-reason" style={label}>Reject this document (reason)</label>
              <div style={{ display: 'flex', gap: '8px' }}>
                <input id="sd-reason" maxLength={300} value={reason} onChange={e => setReason(e.target.value)} style={input} />
                <button type="button" disabled={busy || !reason.trim()} className="rms-button"
                        onClick={() => act(() => supplierDocumentService.reject(doc.documentId, reason.trim()), 'The document could not be rejected.')}>Reject</button>
              </div>
            </div>
          )}

          <div style={box}>
            <p style={{ fontWeight: 600, margin: '0 0 8px 0' }}>Processing log</p>
            <table style={{ width: '100%', fontSize: '12px', borderCollapse: 'collapse' }} data-testid="sd-log">
              <tbody>
                {doc.events.map((e, i) => (
                  <tr key={i}>
                    <td style={{ padding: '3px', whiteSpace: 'nowrap' }}>{new Date(e.occurredAt).toLocaleString('en-IN')}</td>
                    <td style={{ padding: '3px' }}>{e.event}</td>
                    <td style={{ padding: '3px' }}>{e.message}{e.draftVersion ? ` (v${e.draftVersion})` : ''}{e.durationMs != null ? ` · ${e.durationMs} ms` : ''}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      </div>
    </div>
  );
}
