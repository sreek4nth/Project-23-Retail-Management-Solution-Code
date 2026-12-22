// W3 slice 6 (NR-13; DOC-12, DOC-13, DOC-16; check W3-03): how each supplier's PDF bills are read, and
// which of their item names are which of our items. Saving a template makes a new version; old
// versions stay. Reading only fills a draft; a person still checks and approves every document.
import { useCallback, useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import VariantPicker, { variantLabel } from '../../components/catalog/VariantPicker';
import { supplierService } from '../../services/supplier/supplierService';
import { supplierDocumentService } from '../../services/purchasing/supplierDocumentService';
import { emptyRules, supplierTemplateService } from '../../services/purchasing/supplierTemplateService';
import type { SupplierListItem } from '../../types/supplier';
import type { SupplierDocumentListItem, SupplierDocumentTemplate, SupplierItemAlias, SupplierTemplateRules, TemplatePreview } from '../../types/supplierDocument';

type PatternKey = Exclude<keyof SupplierTemplateRules, 'dateFormats'>;
const FIELDS: { key: PatternKey; label: string; help: string }[] = [
  { key: 'matchText', label: 'Match text', help: 'Plain text always on this supplier\'s bills, for example their GSTIN. Used to pick this template by itself.' },
  { key: 'billNumberPattern', label: 'Bill number pattern *', help: 'Example: Invoice No:\\s*(?<v>\\S+)' },
  { key: 'billDatePattern', label: 'Bill date pattern', help: 'Example: Date:\\s*(?<v>\\d{2}-\\d{2}-\\d{4})' },
  { key: 'linePattern', label: 'Item line pattern *', help: 'One item line. Groups: item, qty, rate (needed); free, disc, gst, tax (optional).' },
  { key: 'billDiscountPattern', label: 'Bill discount pattern', help: '' },
  { key: 'freightPattern', label: 'Freight pattern', help: 'Example: Freight\\s+(?<v>[\\d,.]+)' },
  { key: 'otherChargesPattern', label: 'Other charges pattern', help: '' },
  { key: 'roundingPattern', label: 'Rounding pattern', help: '' },
  { key: 'totalPattern', label: 'Bill total pattern', help: 'Only to check the lines read. A difference is shown; nothing is changed.' },
];

const money = (n: number) => n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

export default function SupplierTemplatesPage() {
  const [suppliers, setSuppliers] = useState<SupplierListItem[]>([]);
  const [supplierId, setSupplierId] = useState('');
  const [templates, setTemplates] = useState<SupplierDocumentTemplate[]>([]);
  const [versions, setVersions] = useState<SupplierDocumentTemplate[] | null>(null);
  const [editing, setEditing] = useState<SupplierDocumentTemplate | null>(null);
  const [name, setName] = useState('');
  const [rules, setRules] = useState<SupplierTemplateRules>(emptyRules());
  const [documents, setDocuments] = useState<SupplierDocumentListItem[]>([]);
  const [tryDocumentId, setTryDocumentId] = useState('');
  const [preview, setPreview] = useState<TemplatePreview | null>(null);
  const [aliases, setAliases] = useState<SupplierItemAlias[]>([]);
  const [aliasText, setAliasText] = useState('');
  const [aliasVariant, setAliasVariant] = useState<{ id: string; label: string } | null>(null);
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');

  useEffect(() => {
    supplierService.getAll({ isActive: true }).then(l => setSuppliers(l.filter(s => s.isActive))).catch(() => setError('Suppliers could not be loaded.'));
    supplierDocumentService.list().then(l => setDocuments(l.items)).catch(() => undefined);
  }, []);

  const load = useCallback(() => {
    if (!supplierId) { setTemplates([]); setAliases([]); return; }
    supplierTemplateService.list(supplierId).then(setTemplates).catch(() => setError('Templates could not be loaded.'));
    supplierTemplateService.aliases(supplierId).then(setAliases).catch(() => undefined);
  }, [supplierId]);
  useEffect(load, [load]);

  const fail = (err: any, fallback: string) => setError(err?.response?.data?.error ?? fallback);
  const startNew = () => { setEditing(null); setName(''); setRules(emptyRules()); setPreview(null); setMessage(''); };
  const edit = (t: SupplierDocumentTemplate) => {
    setEditing(t); setName(t.name);
    setRules({ ...emptyRules(), ...t.rules, dateFormats: t.rules.dateFormats?.length ? t.rules.dateFormats : emptyRules().dateFormats });
    setPreview(null); setMessage('');
  };

  const save = async () => {
    setError(''); setMessage('');
    try {
      const saved = await supplierTemplateService.save({ familyId: editing?.familyId, expectedVersion: editing?.version, supplierId, name, rules });
      setEditing(saved);
      setMessage(`Saved as version ${saved.version}. Older versions are kept.`);
      load();
    } catch (err) { fail(err, 'The template could not be saved.'); }
  };

  const tryOn = async () => {
    setError('');
    try { setPreview(await supplierTemplateService.tryOn(supplierId, tryDocumentId, rules)); }
    catch (err) { fail(err, 'The template could not be tried.'); }
  };

  const addAlias = async () => {
    if (!aliasVariant || !aliasText.trim()) { setError('Type the text as on the bill and choose our item.'); return; }
    setError('');
    try {
      await supplierTemplateService.addAlias(supplierId, aliasText, aliasVariant.id);
      setAliasText(''); setAliasVariant(null); load();
    } catch (err) { fail(err, 'The match could not be saved.'); }
  };

  const input: React.CSSProperties = { width: '100%', padding: '6px 8px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', fontSize: '13px', boxSizing: 'border-box', fontFamily: 'monospace' };
  const box: React.CSSProperties = { background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '16px', marginBottom: '16px' };
  const cell: React.CSSProperties = { padding: '4px 6px', borderBottom: '1px solid var(--rs-neutral-200, #eee)', textAlign: 'left' };

  return (
    <div style={{ padding: '32px', maxWidth: '1100px' }}>
      <p><Link to="/supplier-documents">← Supplier documents</Link></p>
      <h2 style={{ fontSize: '22px', fontWeight: 600, margin: '0 0 4px 0' }}>Reading templates and item matches</h2>
      <p style={{ fontSize: '14px', color: 'var(--rs-neutral-600)', margin: '0 0 16px 0' }}>
        A template tells the system where the bill number, date and item lines are on one supplier's PDF bills. Reading is done on this server (no outside service) and only fills a draft. A person always checks and approves it.
      </p>
      {error && <div role="alert" style={{ ...box, background: 'var(--rs-danger-bg)', borderColor: 'var(--rs-danger)', color: 'var(--rs-danger)' }}>{error}</div>}
      {message && <div role="status" style={{ ...box, background: 'var(--rs-success-bg)', borderColor: 'var(--rs-success)' }}>{message}</div>}

      <div style={{ marginBottom: '16px' }}>
        <label htmlFor="tpl-supplier" style={{ fontSize: '13px', marginRight: '8px' }}>Supplier</label>
        <select id="tpl-supplier" value={supplierId} onChange={e => { setSupplierId(e.target.value); startNew(); setVersions(null); }}>
          <option value="">Choose…</option>
          {suppliers.map(s => <option key={s.supplierId} value={s.supplierId}>{s.supplierCode} – {s.name}</option>)}
        </select>
      </div>

      {supplierId && (
        <>
          <div style={box}>
            <p style={{ fontWeight: 600, margin: '0 0 8px 0' }}>Templates</p>
            {templates.length === 0 && <p style={{ fontSize: '13px' }}>No template yet for this supplier.</p>}
            {templates.length > 0 && (
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '13px' }} data-testid="tpl-list">
                <thead><tr>{['Name', 'Version', 'Used by itself', ''].map(h => <th key={h} style={cell}>{h}</th>)}</tr></thead>
                <tbody>
                  {templates.map(t => (
                    <tr key={t.familyId}>
                      <td style={cell}>{t.name}</td>
                      <td style={cell}>{t.version}</td>
                      <td style={cell}>
                        <input type="checkbox" aria-label={`Active ${t.name}`} checked={t.isActive}
                               onChange={e => supplierTemplateService.setActive(t.familyId, e.target.checked).then(load).catch(err => fail(err, 'Could not change.'))} />
                      </td>
                      <td style={cell}>
                        <button type="button" className="rms-button" onClick={() => edit(t)}>Edit</button>{' '}
                        <button type="button" className="rms-button" onClick={() => supplierTemplateService.versions(t.familyId).then(setVersions).catch(() => undefined)}>Versions</button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
            {versions && (
              <ul style={{ fontSize: '12px' }} data-testid="tpl-versions">
                {versions.map(v => <li key={v.templateId}>Version {v.version}{v.isCurrent ? ' (current)' : ''} – saved {new Date(v.createdAt).toLocaleString('en-IN')}</li>)}
              </ul>
            )}
            <button type="button" className="rms-button" onClick={startNew}>New template</button>
          </div>

          <div style={box}>
            <p style={{ fontWeight: 600, margin: '0 0 8px 0' }}>{editing ? `Edit "${editing.name}" (now version ${editing.version}; saving makes version ${editing.version + 1})` : 'New template'}</p>
            <label htmlFor="tpl-name" style={{ display: 'block', fontSize: '12px', fontWeight: 500 }}>Name *</label>
            <input id="tpl-name" maxLength={100} value={name} onChange={e => setName(e.target.value)} style={{ ...input, fontFamily: 'inherit', marginBottom: '8px' }} />
            {FIELDS.map(f => (
              <div key={f.key} style={{ marginBottom: '8px' }}>
                <label htmlFor={`tpl-${f.key}`} style={{ display: 'block', fontSize: '12px', fontWeight: 500 }}>{f.label}</label>
                <input id={`tpl-${f.key}`} maxLength={f.key === 'matchText' ? 200 : 500} value={rules[f.key] ?? ''} onChange={e => setRules({ ...rules, [f.key]: e.target.value })} style={input} />
                {f.help && <div style={{ fontSize: '11px', color: 'var(--rs-neutral-600)' }}>{f.help}</div>}
              </div>
            ))}
            <label htmlFor="tpl-dates" style={{ display: 'block', fontSize: '12px', fontWeight: 500 }}>Date formats (comma between)</label>
            <input id="tpl-dates" value={rules.dateFormats.join(', ')} onChange={e => setRules({ ...rules, dateFormats: e.target.value.split(',').map(x => x.trim()).filter(Boolean) })} style={input} />

            <div style={{ display: 'flex', gap: '8px', alignItems: 'center', marginTop: '12px', flexWrap: 'wrap' }}>
              <select aria-label="Document to try on" value={tryDocumentId} onChange={e => setTryDocumentId(e.target.value)}>
                <option value="">Choose a document to try on…</option>
                {documents.map(d => <option key={d.documentId} value={d.documentId}>{d.fileName}{d.billNumber ? ` (${d.billNumber})` : ''}</option>)}
              </select>
              <button type="button" className="rms-button" disabled={!tryDocumentId} onClick={tryOn}>Try (does not save)</button>
              <button type="button" className="rms-button" disabled={!name.trim()} onClick={save} style={{ background: 'var(--rs-primary)', color: 'var(--rs-white)', border: 'none' }}>
                {editing ? 'Save as new version' : 'Save template'}
              </button>
            </div>

            {preview && (
              <div style={{ marginTop: '12px', fontSize: '13px' }} data-testid="tpl-preview">
                {preview.ruleProblems.length > 0 && <ul style={{ color: 'var(--rs-danger)' }}>{preview.ruleProblems.map(p => <li key={p}>{p}</li>)}</ul>}
                {preview.ruleProblems.length === 0 && (
                  <>
                    <p>Match text {preview.matchTextFound ? 'found' : 'NOT found'} in the file · Bill {preview.draft.billNumber ?? '—'} · Date {preview.draft.billDate ?? '—'}
                      {preview.printedTotal != null ? ` · Printed total ${money(preview.printedTotal)}` : ''}</p>
                    <table style={{ width: '100%', borderCollapse: 'collapse' }}>
                      <thead><tr>{['As on bill', 'Our item', 'Qty', 'Free', 'Cost', 'Disc', 'GST %', 'Tax'].map(h => <th key={h} style={cell}>{h}</th>)}</tr></thead>
                      <tbody>
                        {preview.draft.lines.map((l, i) => (
                          <tr key={i}>
                            <td style={cell}>{l.supplierItemText}</td><td style={cell}>{l.productLabel ?? <em>not matched</em>}</td>
                            <td style={cell}>{l.quantity}</td><td style={cell}>{l.freeQuantity}</td><td style={cell}>{money(l.unitCost)}</td>
                            <td style={cell}>{money(l.lineDiscountAmount)}</td><td style={cell}>{l.taxRate}</td><td style={cell}>{money(l.taxAmount)}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                    {preview.draft.uncertainFields.length > 0 && <p>Not read / to check: {preview.draft.uncertainFields.join(', ')}</p>}
                    {preview.notes.map(n => <p key={n}>{n}</p>)}
                  </>
                )}
              </div>
            )}
          </div>

          <div style={box}>
            <p style={{ fontWeight: 600, margin: '0 0 8px 0' }}>Item matches for this supplier</p>
            <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '0 0 8px 0' }}>
              When a person approves a draft, the matches they chose are remembered here ("Learned"). A text with no match is never guessed.
            </p>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '13px' }} data-testid="alias-list">
              <thead><tr>{['Text on supplier bill', 'Our item', 'How', ''].map(h => <th key={h} style={cell}>{h}</th>)}</tr></thead>
              <tbody>
                {aliases.map(a => (
                  <tr key={a.aliasId}>
                    <td style={cell}>{a.supplierItemText}</td><td style={cell}>{a.productLabel}</td><td style={cell}>{a.source === 'Learned' ? 'Learned on approval' : 'Added by hand'}</td>
                    <td style={cell}><button type="button" className="rms-button" onClick={() => supplierTemplateService.removeAlias(a.aliasId).then(load).catch(err => fail(err, 'Could not remove.'))}>Remove</button></td>
                  </tr>
                ))}
              </tbody>
            </table>
            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr auto', gap: '8px', marginTop: '8px', alignItems: 'center' }}>
              <input aria-label="Text on supplier bill" maxLength={200} value={aliasText} onChange={e => setAliasText(e.target.value)} placeholder="Text as on the bill" style={{ ...input, fontFamily: 'inherit' }} />
              {aliasVariant
                ? <span>{aliasVariant.label} <button type="button" className="rms-button" onClick={() => setAliasVariant(null)}>Change</button></span>
                : <VariantPicker selectedLabel="" onSelect={v => setAliasVariant({ id: v.productVariantId, label: variantLabel(v) })} onClear={() => undefined} />}
              <button type="button" className="rms-button" onClick={addAlias}>Add match</button>
            </div>
          </div>
        </>
      )}
    </div>
  );
}
