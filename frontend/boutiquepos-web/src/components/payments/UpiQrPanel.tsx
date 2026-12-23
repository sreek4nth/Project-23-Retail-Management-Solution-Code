// W5 slice 0 (W4 review 5.4, GAP-W4-001): the owner sets a shop's static UPI QR picture issued by its bank.
// The picture is shown at the counter with the UPI ID and payee name, only while the shop's UPI ID setting is the
// UPI ID confirmed here. It does not check any payment: UPI stays "not checked" until matched to the statement.
import { useEffect, useState } from 'react';
import { getApiError } from '../../api/apiError';
import { readPicture, upiQrService } from '../../services/payments/upiQrService';
import type { MyShop } from '../../types/organization';
import type { UpiQrItem } from '../../types/upiQr';

export default function UpiQrPanel({ shops }: { shops: MyShop[] }) {
  const [shopId, setShopId] = useState(shops[0]?.shopId ?? '');
  const [item, setItem] = useState<UpiQrItem | null>(null);
  const [file, setFile] = useState<File | null>(null);
  const [confirm, setConfirm] = useState('');
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');

  useEffect(() => {
    if (!shopId) return;
    let stale = false;
    setItem(null); setError(''); setMessage('');
    upiQrService.get(shopId)
      .then((data) => { if (!stale) setItem(data); })
      .catch((err) => { if (!stale) setError(getApiError(err).message); });
    return () => { stale = true; };
  }, [shopId]);

  const upload = async () => {
    if (!file) return;
    setBusy(true); setError(''); setMessage('');
    try {
      const base64 = await readPicture(file);
      setItem(await upiQrService.set(shopId, base64, confirm.trim()));
      setFile(null); setConfirm('');
      setMessage('Picture saved. The counter shows it with the UPI ID.');
    } catch (err) {
      setError(getApiError(err).message);
    } finally {
      setBusy(false);
    }
  };

  const remove = async () => {
    setBusy(true); setError(''); setMessage('');
    try {
      setItem(await upiQrService.remove(shopId, reason.trim()));
      setReason('');
      setMessage('Picture removed. It is kept in the history.');
    } catch (err) {
      setError(getApiError(err).message);
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="rms-card" data-testid="upi-qr-panel" style={{ marginTop: '16px' }}>
      <h3>UPI QR picture for a shop</h3>
      <p className="rms-muted">
        Upload the QR picture your bank gave the shop (PNG or JPEG, up to 300 KB). It is shown at the counter with the UPI ID.
        It does not check payments: a UPI amount stays "not checked" until it is matched to the bank statement.
      </p>
      <div className="rms-form">
        <label>
          Shop
          <select value={shopId} onChange={(e) => setShopId(e.target.value)}>
            {shops.map((s) => <option key={s.shopId} value={s.shopId}>{s.code} – {s.name} ({s.legalEntityName})</option>)}
          </select>
        </label>
      </div>
      {item && (
        <>
          <p>
            UPI ID set for this shop: <strong>{item.currentVpa || 'none'}</strong>{item.currentName ? ` (${item.currentName})` : ''}
          </p>
          {item.hasPicture ? (
            <div>
              {item.imageDataUrl && <img src={item.imageDataUrl} alt={`UPI QR for ${item.pictureVpa ?? ''}`} style={{ width: '160px', height: 'auto', border: '1px solid var(--rs-neutral-300)' }} />}
              <p className="rms-muted">
                Picture for <strong>{item.pictureVpa}</strong>{item.pictureName ? ` (${item.pictureName})` : ''}
                {item.uploadedBy ? `, uploaded by ${item.uploadedBy}` : ''}{item.uploadedAt ? ` on ${new Date(item.uploadedAt).toLocaleString('en-IN')}` : ''}.
              </p>
              {!item.matchesCurrent && (
                <p className="rms-error" role="alert" data-testid="upi-qr-mismatch">
                  The shop's UPI ID changed since this picture was uploaded, so the counter does not show it. Upload the new picture.
                </p>
              )}
            </div>
          ) : <p className="rms-muted">No picture for this shop.</p>}

          {!item.currentVpa ? (
            <p className="rms-muted">Set the shop's UPI ID above (UPI ID setting, shop level) before adding a picture.</p>
          ) : (
            <div className="rms-form">
              <label>
                Picture file
                <input type="file" accept="image/png,image/jpeg" aria-label="QR picture file" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
              </label>
              <label>
                Type the UPI ID printed on the picture
                <input value={confirm} onChange={(e) => setConfirm(e.target.value)} placeholder={item.currentVpa} aria-label="UPI ID on the picture" />
              </label>
              <button type="button" disabled={busy || !file || !confirm.trim()} onClick={upload}>Save picture</button>
            </div>
          )}
          {item.hasPicture && (
            <div className="rms-form">
              <label>
                Reason to remove
                <input value={reason} onChange={(e) => setReason(e.target.value)} aria-label="Reason to remove the picture" />
              </label>
              <button type="button" disabled={busy || reason.trim().length < 3} onClick={remove}>Remove picture</button>
            </div>
          )}
        </>
      )}
      {message && <p className="rms-success" role="status">{message}</p>}
      {error && <p className="rms-error" role="alert">{error}</p>}
    </section>
  );
}
