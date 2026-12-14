// src/pages/inventory/DamagedStockPage.tsx
// C4 review Section C: DisposeStock_Command/Handler and DamagedStockController
// existed on the backend (Sellable/Damaged/Quarantined/WrittenOff state
// machine with manager approval for Quarantine, WriteOff and Reinstatement)
// with zero frontend - not even a way to obtain the approval token, until
// this follow-up added POST /api/damaged-stock/approval-token.

import { useEffect, useState } from 'react';
import { productService } from '../../services/catalog/productService';
import { variantService } from '../../services/catalog/variantService';
import { damagedStockService } from '../../services/damagedStock/damagedStockService';
import type { StockDisposition } from '../../types/damagedStock';
import type { ProductVariant } from '../../types/catalog';
import { getApiError } from '../../api/apiError';

interface VariantOption { variantId: string; label: string; }

const DISPOSITIONS: StockDisposition[] = ['Sellable', 'Damaged', 'Quarantined', 'WrittenOff'];

// Mirrors DisposeStock_Handler's requiresApproval rule exactly, so the UI
// only shows the manager-PIN panel when the server will actually ask for one.
function requiresApproval(from: StockDisposition, to: StockDisposition): boolean {
  return (from === 'Sellable' && to === 'Quarantined')
    || to === 'WrittenOff'
    || (to === 'Sellable' && from !== 'Sellable');
}

const inputStyle: React.CSSProperties = {
  width: '100%', padding: '8px 12px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)',
  fontSize: '14px', boxSizing: 'border-box', background: 'var(--rs-white)', color: 'var(--rs-neutral-900)',
};
const labelStyle: React.CSSProperties = { display: 'block', fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)', marginBottom: '6px' };

export default function DamagedStockPage() {
  const [variantOptions, setVariantOptions] = useState<VariantOption[]>([]);
  const [variantId, setVariantId] = useState('');
  const [from, setFrom] = useState<StockDisposition>('Sellable');
  const [to, setTo] = useState<StockDisposition>('Damaged');
  const [quantity, setQuantity] = useState('');
  const [reason, setReason] = useState('');
  const [managerEmail, setManagerEmail] = useState('');
  const [managerPin, setManagerPin] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [success, setSuccess] = useState<string | null>(null);

  useEffect(() => {
    void (async () => {
      try {
        const productsRes = await productService.getAll({ isActive: true });
        const variantPromises = productsRes.data.map(p =>
          variantService.getAll(p.id, true).then(res =>
            res.data.map((v: ProductVariant) => ({
              variantId: v.id,
              label: `${p.name} — ${v.sku}`,
            }))
          ).catch(() => [])
        );
        setVariantOptions((await Promise.all(variantPromises)).flat());
      } catch {
        setError('Failed to load product variants.');
      }
    })();
  }, []);

  const needsApproval = requiresApproval(from, to);
  const invalidPair = from === to
    || from === 'WrittenOff'
    || (to === 'Quarantined' && from !== 'Sellable')
    || (from === 'Quarantined' && to === 'Damaged');

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setSuccess(null);

    if (!variantId) { setError('Select a product variant.'); return; }
    const qty = Number(quantity);
    if (!Number.isFinite(qty) || qty <= 0) { setError('Quantity must be greater than zero.'); return; }
    if (invalidPair) { setError('That disposition pair is not allowed.'); return; }
    if (!reason.trim()) { setError('A reason is required.'); return; }
    if (needsApproval && (!managerEmail.trim() || !managerPin.trim())) {
      setError('A manager must enter their email and PIN to approve this.');
      return;
    }

    setSubmitting(true);
    try {
      let approvalTokenId: string | undefined;
      if (needsApproval) {
        const token = await damagedStockService.requestApprovalToken({
          productVariantId: variantId,
          quantity: qty,
          from, to,
          reason: reason.trim(),
          managerEmail: managerEmail.trim(),
          pin: managerPin.trim(),
        });
        approvalTokenId = token.approvalTokenId;
      }
      const result = await damagedStockService.dispose({
        productVariantId: variantId,
        quantity: qty,
        from, to,
        approvalTokenId,
        reason: reason.trim(),
      });
      setSuccess(
        `Done. Sellable ${result.sellableAfter}, Damaged ${result.damagedAfter}, ` +
        `Quarantined ${result.quarantinedAfter}, Written off ${result.writtenOffAfter}.`
      );
      setQuantity(''); setReason(''); setManagerEmail(''); setManagerPin('');
    } catch (err) {
      setError(getApiError(err, 'Failed to record the disposition.').message);
    } finally {
      setManagerPin('');
      setSubmitting(false);
    }
  };

  return (
    <div style={{ padding: '32px', maxWidth: '640px' }}>
      <h2 style={{ fontSize: '22px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: '0 0 6px 0' }}>
        Damaged Stock
      </h2>
      <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '0 0 24px 0' }}>
        Move stock between Sellable, Damaged, Quarantined and Written Off. Moving into Quarantined,
        writing off, or reinstating to Sellable needs a manager's approval.
      </p>

      {success && (
        <div style={{ background: 'var(--rs-success-bg)', border: '1px solid var(--rs-success)', borderRadius: 'var(--rs-radius)',
                      padding: '12px 16px', color: 'var(--rs-success)', marginBottom: '16px' }}>
          {success}
        </div>
      )}
      {error && (
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)',
                      padding: '12px 16px', color: 'var(--rs-danger)', marginBottom: '16px' }}>
          {error}
        </div>
      )}

      <form onSubmit={handleSubmit} style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '24px' }}>
        <div style={{ marginBottom: '16px' }}>
          <label style={labelStyle}>Product variant <span style={{ color: 'var(--rs-danger)' }}>*</span></label>
          <select value={variantId} onChange={e => setVariantId(e.target.value)} style={inputStyle}>
            <option value="">— Select a variant —</option>
            {variantOptions.map(v => <option key={v.variantId} value={v.variantId}>{v.label}</option>)}
          </select>
        </div>

        <div style={{ display: 'flex', gap: '12px', marginBottom: '16px' }}>
          <div style={{ flex: 1 }}>
            <label style={labelStyle}>From</label>
            <select value={from} onChange={e => setFrom(e.target.value as StockDisposition)} style={inputStyle}>
              {DISPOSITIONS.map(d => <option key={d} value={d}>{d}</option>)}
            </select>
          </div>
          <div style={{ flex: 1 }}>
            <label style={labelStyle}>To</label>
            <select value={to} onChange={e => setTo(e.target.value as StockDisposition)} style={inputStyle}>
              {DISPOSITIONS.map(d => <option key={d} value={d}>{d}</option>)}
            </select>
          </div>
        </div>
        {invalidPair && (
          <p style={{ fontSize: '12px', color: 'var(--rs-danger)', marginTop: '-8px', marginBottom: '16px' }}>
            {from === to ? 'From and To must differ.'
              : from === 'WrittenOff' ? 'Written off is terminal; nothing can move out of it.'
              : to === 'Quarantined' ? 'Only Sellable stock can move into Quarantined.'
              : 'Quarantined cannot move directly to Damaged — write off or reinstate instead.'}
          </p>
        )}

        <div style={{ marginBottom: '16px' }}>
          <label style={labelStyle}>Quantity <span style={{ color: 'var(--rs-danger)' }}>*</span></label>
          <input type="number" min="0" step="0.001" value={quantity} onChange={e => setQuantity(e.target.value)} style={inputStyle} />
        </div>

        <div style={{ marginBottom: '16px' }}>
          <label style={labelStyle}>Reason <span style={{ color: 'var(--rs-danger)' }}>*</span></label>
          <textarea value={reason} onChange={e => setReason(e.target.value)} maxLength={500} rows={3} style={{ ...inputStyle, resize: 'vertical' }} />
        </div>

        {needsApproval && !invalidPair && (
          <div style={{ marginBottom: '20px', padding: '12px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)' }}>
            <p style={{ fontSize: '13px', marginTop: 0 }}>
              {to === 'Sellable' ? 'Reinstating to Sellable' : to === 'WrittenOff' ? 'Writing off stock' : 'Moving into Quarantined'} needs manager approval.
            </p>
            <label style={labelStyle} htmlFor="mgr-email">Manager email</label>
            <input id="mgr-email" style={inputStyle} value={managerEmail} onChange={e => setManagerEmail(e.target.value)} autoComplete="off" />
            <label style={{ ...labelStyle, marginTop: '8px' }} htmlFor="mgr-pin">Manager PIN</label>
            <input id="mgr-pin" type="password" inputMode="numeric" style={inputStyle} value={managerPin} onChange={e => setManagerPin(e.target.value)} autoComplete="off" />
          </div>
        )}

        <div style={{ display: 'flex', justifyContent: 'flex-end' }}>
          <button type="submit" disabled={submitting || invalidPair} style={{
            padding: '8px 20px', background: 'var(--rs-primary)', color: 'var(--rs-white)', border: 'none',
            borderRadius: 'var(--rs-radius)', fontSize: '14px', fontWeight: 500,
            cursor: submitting || invalidPair ? 'not-allowed' : 'pointer', opacity: submitting ? 0.7 : 1,
          }}>
            {submitting ? 'Saving…' : 'Record disposition'}
          </button>
        </div>
      </form>
    </div>
  );
}
