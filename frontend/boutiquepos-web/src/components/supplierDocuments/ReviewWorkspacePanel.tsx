// W3 slice 8 (UX-04; check W3-04): the invoice review workspace figures for the SAVED draft, from the
// server: matching (with possible items a person can pick), paid/free quantities with stock now and
// after posting, the server bill total against the printed total, and a costing preview. Showing it
// changes nothing; the costing is frozen only when the bill is posted.
import type { SupplierDocumentReview } from '../../types/supplierDocument';

const money = (n?: number | null) => (n == null ? '—' : n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 }));
const qty = (n?: number | null) => (n == null ? '—' : n.toLocaleString('en-IN', { maximumFractionDigits: 3 }));

const MATCH_TEXT: Record<string, string> = { Matched: 'Matched', NotMatched: 'Not matched', ToCheck: 'Matched – to check' };
const MATCH_COLOR: Record<string, string> = { Matched: 'var(--rs-success)', NotMatched: 'var(--rs-danger)', ToCheck: 'var(--rs-warning, #b26a00)' };

interface Props {
  review: SupplierDocumentReview;
  unsavedChanges: boolean;
  canPick: boolean;
  onPick: (lineIndex: number, productVariantId: string, label: string) => void;
}

export default function ReviewWorkspacePanel({ review, unsavedChanges, canPick, onPick }: Props) {
  const cell: React.CSSProperties = { padding: '4px 6px', borderBottom: '1px solid var(--rs-neutral-200, #eee)', textAlign: 'left', verticalAlign: 'top' };
  const num: React.CSSProperties = { ...cell, textAlign: 'right' };
  const chip = (text: string, color: string) => (
    <span style={{ display: 'inline-block', border: `1px solid ${color}`, color, borderRadius: '10px', padding: '1px 8px', fontSize: '12px', marginRight: '6px' }}>{text}</span>
  );
  const differs = review.difference != null && review.difference !== 0;

  return (
    <div data-testid="review-workspace" style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '16px', marginBottom: '16px' }}>
      <p style={{ fontWeight: 600, margin: '0 0 4px 0' }}>Review (server figures for saved version {review.draftVersion})</p>
      {unsavedChanges && <p role="status" style={{ fontSize: '12px', color: 'var(--rs-warning, #b26a00)', margin: '0 0 8px 0' }}>You have unsaved changes. Save the draft to see them here.</p>}
      <div style={{ marginBottom: '8px' }} data-testid="review-chips">
        {chip(`${review.matchedLines} matched`, 'var(--rs-success)')}
        {chip(`${review.notMatchedLines} not matched`, review.notMatchedLines > 0 ? 'var(--rs-danger)' : 'var(--rs-neutral-600)')}
        {chip(`${review.valuesToCheck} to check`, review.valuesToCheck > 0 ? 'var(--rs-warning, #b26a00)' : 'var(--rs-neutral-600)')}
        {chip(review.status === 'Posted' ? 'Posted' : 'Draft – not posted', review.status === 'Posted' ? 'var(--rs-success)' : 'var(--rs-neutral-600)')}
      </div>

      <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '12px' }} data-testid="review-lines">
        <thead>
          <tr>
            <th style={cell}>As on bill</th><th style={cell}>Our item</th><th style={num}>Paid</th><th style={num}>Free</th>
            <th style={num}>Stock now</th><th style={num}>After posting</th><th style={num}>Line total</th>
            <th style={num}>Landed value</th><th style={num}>Landed per unit</th>
          </tr>
        </thead>
        <tbody>
          {review.lines.map(l => (
            <tr key={l.index}>
              <td style={cell}>{l.supplierItemText || `Line ${l.index + 1}`}</td>
              <td style={cell}>
                <span style={{ color: MATCH_COLOR[l.match] }}>{MATCH_TEXT[l.match] ?? l.match}</span>
                {l.productLabel && <div>{l.productLabel}</div>}
                {l.match === 'NotMatched' && l.suggestions.length > 0 && (
                  <div style={{ marginTop: '4px' }}>
                    <span style={{ fontSize: '11px', color: 'var(--rs-neutral-600)' }}>Possible items (you choose):</span>
                    {l.suggestions.map(sg => (
                      <button key={sg.productVariantId} type="button" className="rms-button" disabled={!canPick}
                              style={{ display: 'block', fontSize: '11px', marginTop: '2px' }}
                              onClick={() => onPick(l.index, sg.productVariantId, sg.label)}>
                        Use {sg.label}
                      </button>
                    ))}
                  </div>
                )}
              </td>
              <td style={num}>{qty(l.paidQuantity)}</td>
              <td style={num}>{qty(l.freeQuantity)}</td>
              <td style={num}>{qty(l.stockNow)}</td>
              <td style={num}>{qty(l.stockAfterPosting)}</td>
              <td style={num}>{money(l.lineTotal)}</td>
              <td style={num}>{money(l.landedValue)}</td>
              <td style={num}>{l.landedUnitCost == null ? '—' : l.landedUnitCost.toFixed(4)}</td>
            </tr>
          ))}
        </tbody>
      </table>

      <table style={{ marginTop: '10px', fontSize: '13px', marginLeft: 'auto' }} data-testid="review-totals">
        <tbody>
          <tr><td style={cell}>Lines (value − line discount + tax)</td><td style={num}>{money(review.linesTotal)}</td></tr>
          <tr><td style={cell}>Bill discount</td><td style={num}>{review.billDiscountAmount ? `− ${money(review.billDiscountAmount)}` : money(0)}</td></tr>
          <tr><td style={cell}>Freight and other charges</td><td style={num}>{money(review.charges)}</td></tr>
          <tr><td style={cell}>Rounding</td><td style={num}>{money(review.roundingAmount)}</td></tr>
          <tr><td style={cell}><strong>Total (server)</strong></td><td style={num}><strong>{money(review.serverTotal)}</strong></td></tr>
          <tr><td style={cell}>Total printed on the bill</td><td style={num}>{money(review.printedTotal)}</td></tr>
          <tr>
            <td style={cell}>Difference</td>
            <td style={{ ...num, color: differs ? 'var(--rs-danger)' : undefined }}>
              {review.difference == null ? 'not given' : differs ? `${money(review.difference)} – does not agree` : '0.00 – agrees'}
            </td>
          </tr>
        </tbody>
      </table>

      <p style={{ fontSize: '12px', margin: '8px 0 0 0' }} data-testid="review-costing">
        <strong>Costing:</strong> {review.costingStatus}
        {review.allocationRemainder != null && review.allocationRemainder !== 0 ? ` · remainder kept separate ${money(review.allocationRemainder)}` : ''}
      </p>
      {review.costingPolicy && <p style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', margin: '2px 0 0 0' }}>Rules: {review.costingPolicy}</p>}
    </div>
  );
}
