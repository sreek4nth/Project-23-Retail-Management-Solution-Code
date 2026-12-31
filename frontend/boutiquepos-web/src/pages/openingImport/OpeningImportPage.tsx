// W6-1a (W6-01; NR-23, NR-24): opening data import for the owner.
// Choose what the file holds, pick the CSV, Preview (a dry run: nothing is saved), check the status of each row and the
// dues per business, then Import. Only "New" rows are saved; the rest go to the rejection log of the job. The same file
// again adds nothing. Import customers before customer dues, and suppliers before supplier dues.
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useAuth } from '../../auth/useAuth';
import { getApiError } from '../../api/apiError';
import { DeniedNotice, ScrollBox, UncertainNotice } from '../../components/common/StateNotices';
import { UncertainResult } from '../../services/operations/operationKey';
import { COLUMNS, parseOpeningCsv } from '../../services/openingImport/openingImportCsv';
import { openingImportService } from '../../services/openingImport/openingImportService';
import type { OpeningImportKind, OpeningImportReceipt, OpeningPreview, OpeningRowInput } from '../../types/openingImport';

const KINDS: { kind: OpeningImportKind; label: string }[] = [
  { kind: 'Customers', label: 'Customers' },
  { kind: 'Suppliers', label: 'Suppliers' },
  { kind: 'CustomerDues', label: 'Customer opening dues (they owe us)' },
  { kind: 'SupplierDues', label: 'Supplier opening dues (we owe them)' },
  { kind: 'OpeningStock', label: 'Opening stock by shop / godown (with unit cost)' },
];
const STATUS_TEXT: Record<string, string> = {
  New: 'New',
  AlreadyImported: 'Already imported',
  Conflict: 'Conflict (not changed)',
  Invalid: 'Not valid',
  DuplicateInFile: 'Twice in this file',
};
const money = (n: number) => n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const th: React.CSSProperties = { textAlign: 'left', padding: '6px 8px', borderBottom: '1px solid var(--rs-neutral-300)', fontSize: 12 };
const td: React.CSSProperties = { padding: '6px 8px', borderBottom: '1px solid var(--rs-neutral-200)', fontSize: 13, verticalAlign: 'top' };

export default function OpeningImportPage() {
  const { user } = useAuth();
  const isOwner = user?.role === 'BoutiqueOwner' || user?.role === 'SuperAdmin';
  const [kind, setKind] = useState<OpeningImportKind>('Customers');
  const [fileName, setFileName] = useState<string | null>(null);
  const [rows, setRows] = useState<OpeningRowInput[]>([]);
  const [preview, setPreview] = useState<OpeningPreview | null>(null);
  const [receipt, setReceipt] = useState<OpeningImportReceipt | null>(null);
  const [error, setError] = useState('');
  const [uncertainKey, setUncertainKey] = useState('');
  const [busy, setBusy] = useState(false);

  if (!isOwner) return <div className="rms-page"><DeniedNotice message="Only the owner can import opening data." /></div>;

  const reset = () => { setPreview(null); setReceipt(null); setError(''); setUncertainKey(''); };

  const pickFile = async (file: File | undefined) => {
    reset();
    if (!file) return;
    const parsed = parseOpeningCsv(await file.text());
    setFileName(file.name);
    setRows(parsed.rows);
    if (parsed.rows.length === 0) setError('The file has no rows under the header.');
    else if (parsed.badAmountRows.length > 0) setError(`An amount, quantity or cost is not a plain number on row(s) ${parsed.badAmountRows.join(', ')}. Those rows will show as not valid.`);
  };

  const runPreview = async () => {
    reset();
    setBusy(true);
    try {
      setPreview(await openingImportService.preview(kind, rows));
    } catch (err) {
      setError(getApiError(err, 'The file could not be checked.').message);
    } finally {
      setBusy(false);
    }
  };

  const runImport = async () => {
    if (!preview) return;
    setBusy(true);
    setError('');
    setUncertainKey('');
    try {
      setReceipt(await openingImportService.commit(kind, preview.batchHash, fileName, rows));
    } catch (err) {
      if (err instanceof UncertainResult) setUncertainKey(err.operationKey);
      else setError(getApiError(err, 'The import failed. Nothing was imported.').message);
    } finally {
      setBusy(false);
    }
  };

  const result = receipt ?? preview;
  const isStock = kind === 'OpeningStock';
  const isDues = kind === 'CustomerDues' || kind === 'SupplierDues' || isStock;   // money per business

  return (
    <div className="ui-page rms-page">
      <h1 className="ui-title">Opening data import</h1>
      <p className="rms-muted">
        Preview first: it only checks the file and saves nothing. Import then saves only the rows marked New. Running the same
        file again adds nothing. Import customers before customer dues, and suppliers before supplier dues.
      </p>

      <div className="rms-form">
        <label>
          The file holds
          <select value={kind} onChange={(e) => { setKind(e.target.value as OpeningImportKind); reset(); }}>
            {KINDS.map((k) => <option key={k.kind} value={k.kind}>{k.label}</option>)}
          </select>
        </label>
        <p className="rms-muted" aria-label="Columns">
          CSV columns: <code>{COLUMNS[kind].join(',')}</code>
          {isDues && !isStock && ' — shop_code chooses the business books (main shop when empty); as_of_date is yyyy-mm-dd or dd-mm-yyyy.'}
          {isStock && ' — quantity in the item\'s base unit; shop_code (main shop when empty) and godown_code choose the place; unit_cost sets the stock value. Import the catalog first, without stock.'}
        </p>
        <label>
          CSV file
          <input type="file" accept=".csv,text/csv" onChange={(e) => void pickFile(e.target.files?.[0])} />
        </label>
        <button type="button" className="rms-button" disabled={busy || rows.length === 0} onClick={runPreview}>
          Preview {rows.length > 0 ? `${rows.length} rows` : ''}
        </button>
      </div>

      {error && <p className="rms-error" role="alert">{error}</p>}
      {uncertainKey && <UncertainNotice operationKey={uncertainKey} onCheck={runImport} />}

      {result && (
        <section className="rms-card" aria-label={receipt ? 'Import receipt' : 'Preview'}>
          <h3>{receipt ? 'Imported' : 'Preview (nothing saved yet)'}</h3>
          <p role="status">
            {receipt
              ? `${receipt.importedRows} imported, ${receipt.alreadyImportedRows} already there, ${receipt.rejectedRows} not imported (see the rejection log in `
              : `${result.newRows} new, ${result.alreadyImportedRows} already imported, ${result.conflictRows} conflicts, ${result.invalidRows} not valid, ${result.duplicateRows} twice in the file.`}
            {receipt && <><Link to="/bulk-jobs">Import / export jobs</Link>).</>}
          </p>

          {result.entityTotals.length > 0 && (
            <ScrollBox>
              <table aria-label={isStock ? 'Stock value per business' : 'Dues per business'}>
                <thead><tr><th style={th}>Business (books)</th><th style={th}>New rows</th><th style={th}>{isStock ? 'New stock value' : 'New amount'}</th><th style={th}>Already imported</th><th style={th}>{isStock ? 'Stock value already imported' : 'Amount already imported'}</th></tr></thead>
                <tbody>
                  {result.entityTotals.map((t) => (
                    <tr key={t.legalEntityId ?? 'none'}>
                      <td style={td}>{t.entityName}</td><td style={td}>{t.newRows}</td><td style={td}>{money(t.newAmount)}</td>
                      <td style={td}>{t.alreadyImportedRows}</td><td style={td}>{money(t.alreadyImportedAmount)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </ScrollBox>
          )}

          <ScrollBox>
            <table aria-label="Rows">
              <thead><tr><th style={th}>Row</th><th style={th}>Status</th><th style={th}>Key</th><th style={th}>Name</th>{isDues && <><th style={th}>Business</th><th style={th}>{isStock ? 'Value' : 'Amount'}</th></>}<th style={th}>Notes</th></tr></thead>
              <tbody>
                {result.rows.map((r) => (
                  <tr key={r.rowNumber}>
                    <td style={td}>{r.rowNumber}</td><td style={td}>{STATUS_TEXT[r.status] ?? r.status}</td><td style={td}>{r.key}</td><td style={td}>{r.name ?? ''}</td>
                    {isDues && <><td style={td}>{r.entityName ?? ''}</td><td style={td}>{r.amount == null ? '' : money(r.amount)}</td></>}
                    <td style={td}>{r.messages.join(' ')}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </ScrollBox>

          {!receipt && (
            <button type="button" className="rms-button" disabled={busy || result.newRows === 0} onClick={runImport}>
              Import {result.newRows} new rows
            </button>
          )}
        </section>
      )}
    </div>
  );
}
