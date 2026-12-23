// W5 slice 3 (W5-03; DEC-09 open): manual share of a posted invoice. The user opens WhatsApp on this device (or copies
// the text) and sends it themselves; the system sends nothing and shows no "delivered" status. The server builds the
// text (invoice number, date, seller, total) and records that a share was opened. The message wording is not yet
// approved by the customer (DEC-09). To send the PDF, save the A4 invoice as PDF and attach it in WhatsApp.
import { useState } from 'react';
import { printService } from '../../services/gst/gstService';
import { getApiError } from '../../api/apiError';

export const whatsappLink = (phone: string, text: string) =>
  `https://wa.me/${phone}?text=${encodeURIComponent(text)}`;

export default function ShareInvoiceButtons({ saleId }: { saleId: string }) {
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);

  const share = async (channel: 'whatsapp' | 'copy') => {
    setBusy(true);
    setNote('');
    try {
      const r = await printService.share(saleId, channel);
      if (channel === 'whatsapp') {
        window.open(whatsappLink(r.phone, r.text), '_blank', 'noopener');
        setNote(r.phone
          ? 'WhatsApp opened with the bill\'s mobile. Check the number and press send yourself.'
          : 'WhatsApp opened without a number (the bill has no 10-digit mobile). Choose the chat and send yourself.');
      } else {
        await navigator.clipboard.writeText(r.text);
        setNote('Text copied. Paste it where you want to send it.');
      }
    } catch (err) {
      setNote(getApiError(err, 'The share could not be prepared.').message);
    } finally {
      setBusy(false);
    }
  };

  return (
    <div style={{ display: 'flex', flexWrap: 'wrap', gap: '8px', alignItems: 'center', marginBottom: '12px' }}>
      <button type="button" disabled={busy} onClick={() => void share('whatsapp')}
        style={{ padding: '7px 14px', background: 'white', border: '1px solid #16a34a', color: '#166534', borderRadius: '8px', fontSize: '13px', cursor: 'pointer' }}>
        Share on WhatsApp
      </button>
      <button type="button" disabled={busy} onClick={() => void share('copy')}
        style={{ padding: '7px 14px', background: 'white', border: '1px solid #d1d5db', color: '#374151', borderRadius: '8px', fontSize: '13px', cursor: 'pointer' }}>
        Copy text
      </button>
      <span style={{ fontSize: '12px', color: '#6b7280' }}>
        {note || 'You send it yourself; nothing is sent by the system. For the PDF, use "A4 invoice / PDF" and attach it.'}
      </span>
    </div>
  );
}
