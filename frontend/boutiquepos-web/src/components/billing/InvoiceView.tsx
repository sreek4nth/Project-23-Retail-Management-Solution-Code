import { useNavigate } from 'react-router-dom';
import type { InvoicePreview } from '../../types/billing';

interface InvoiceViewProps {
  invoice: InvoicePreview;
  onClose: () => void;
}

export default function InvoiceView({ invoice, onClose }: InvoiceViewProps) {
  const navigate = useNavigate();

  const handleGstInvoice = () => {
    onClose();
    navigate(`/invoices/${invoice.saleId}`);
  };

  const handlePrint = () => {
    window.open(`/receipts/${invoice.saleId}/print`, '_blank');
  };

  const handleReturn = () => {
    const saleId = invoice.saleId;
    console.log('=== RETURN CLICKED ===');
    console.log('saleId:', saleId);
    console.log('invoiceNumber:', invoice.invoiceNumber);
    // Navigate FIRST then close — prevents state loss
    navigate('/returns/process', { state: { saleId } });
    onClose();
  };

  return (
    <div
      style={{
        position: 'fixed',
        inset: 0,
        background: 'rgba(0,0,0,0.4)',
        display: 'flex',
        alignItems: 'center',
        justifyContent: 'center',
        zIndex: 100,
      }}
    >
      <div
        style={{
          background: 'white',
          borderRadius: '12px',
          width: '100%',
          maxWidth: '480px',
          maxHeight: '85vh',
          overflowY: 'auto',
          padding: '24px',
        }}
      >
        <div style={{ textAlign: 'center', marginBottom: '16px' }}>
          <h2 style={{ margin: 0, fontSize: '18px', fontWeight: 700 }}>Retail Management Solution</h2>
          <p style={{ margin: '4px 0 0 0', fontSize: '13px', color: '#6b7280' }}>Tax Invoice</p>
        </div>

        <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '13px', marginBottom: '12px' }}>
          <span>
            <strong>Invoice No:</strong> {invoice.invoiceNumber}
          </span>
          <span>
            <strong>Date:</strong> {new Date(invoice.invoiceDate).toLocaleDateString()}
          </span>
        </div>

        <table style={{ width: '100%', fontSize: '12px', borderCollapse: 'collapse', marginBottom: '12px' }}>
          <thead>
            <tr style={{ borderBottom: '1px solid #e5e7eb', textAlign: 'left' }}>
              <th style={{ padding: '4px 0' }}>Item</th>
              <th style={{ textAlign: 'center' }}>Qty</th>
              <th style={{ textAlign: 'right' }}>Rate</th>
              <th style={{ textAlign: 'right' }}>GST</th>
              <th style={{ textAlign: 'right' }}>Total</th>
            </tr>
          </thead>
          <tbody>
            {invoice.items.map((item) => (
              <tr key={item.sku} style={{ borderBottom: '1px solid #f3f4f6' }}>
                <td style={{ padding: '4px 0' }}>
                  {item.productName}
                  <div style={{ color: '#9ca3af', fontSize: '11px' }}>{item.sku}</div>
                </td>
                <td style={{ textAlign: 'center' }}>{item.quantity}</td>
                <td style={{ textAlign: 'right' }}>₹{item.unitPrice.toFixed(2)}</td>
                <td style={{ textAlign: 'right' }}>
                  {item.gstRate}% (₹{item.gstAmount.toFixed(2)})
                </td>
                <td style={{ textAlign: 'right' }}>₹{item.lineTotal.toFixed(2)}</td>
              </tr>
            ))}
          </tbody>
        </table>

        <div style={{ fontSize: '13px', display: 'flex', flexDirection: 'column', gap: '4px', marginBottom: '12px' }}>
          <Row label="Subtotal"         value={invoice.subTotal} />
          <Row label="Item Discounts"   value={-invoice.itemDiscountTotal} />
          <Row label="Invoice Discount" value={-invoice.invoiceDiscountAmount} />
          <Row label="Taxable Total"    value={invoice.taxableTotal} />
          <Row label="GST"              value={invoice.gstTotal} />
          <Row label="Grand Total"      value={invoice.grandTotal} bold large />
        </div>

        <div style={{ borderTop: '1px solid #e5e7eb', paddingTop: '8px', marginBottom: '16px' }}>
          <p style={{ fontSize: '12px', fontWeight: 600, margin: '0 0 4px 0' }}>Payment</p>
          {invoice.payments.map((p) => (
            <div
              key={p.id}
              style={{ display: 'flex', justifyContent: 'space-between', fontSize: '12px' }}
            >
              <span>
                {p.paymentMode}
                {p.referenceNumber ? ` (${p.referenceNumber})` : ''}
              </span>
              <span>₹{p.amount.toFixed(2)}</span>
            </div>
          ))}
          {/* C4 final run, G-02: credit portion of a credit sale */}
          {invoice.creditAmount != null && invoice.creditAmount > 0 && (
            <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '12px', fontWeight: 600 }} data-testid="invoice-credit-line">
              <span>On credit (customer account)</span>
              <span>₹{invoice.creditAmount.toFixed(2)}</span>
            </div>
          )}
        </div>

        {/* Phase 7 — Action buttons */}
        <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>

          {/* Print */}
          <button
            onClick={handlePrint}
            style={{
              flex: 1,
              padding: '10px',
              borderRadius: '8px',
              border: '1px solid #16a34a',
              background: 'white',
              color: '#16a34a',
              fontSize: '13px',
              fontWeight: 600,
              cursor: 'pointer',
              minWidth: '100px',
            }}
          >
            🖨️ Print
          </button>

          {/* GST Invoice */}
          <button
            onClick={handleGstInvoice}
            style={{
              flex: 1,
              padding: '10px',
              borderRadius: '8px',
              border: '1px solid #f59e0b',
              background: 'white',
              color: '#b45309',
              fontSize: '13px',
              fontWeight: 600,
              cursor: 'pointer',
              minWidth: '100px',
            }}
          >
            🧾 GST Invoice
          </button>

          {/* Return */}
          <button
            onClick={handleReturn}
            style={{
              flex: 1,
              padding: '10px',
              borderRadius: '8px',
              border: '1px solid #4f46e5',
              background: 'white',
              color: '#4f46e5',
              fontSize: '13px',
              fontWeight: 600,
              cursor: 'pointer',
              minWidth: '100px',
            }}
          >
            ↩ Return
          </button>

          {/* Close */}
          <button
            onClick={onClose}
            style={{
              flex: 1,
              padding: '10px',
              borderRadius: '8px',
              border: 'none',
              background: '#4f46e5',
              color: 'white',
              fontSize: '13px',
              fontWeight: 600,
              cursor: 'pointer',
              minWidth: '100px',
            }}
          >
            Close
          </button>

        </div>
      </div>
    </div>
  );
}

function Row({
  label, value, bold, large,
}: {
  label: string; value: number; bold?: boolean; large?: boolean;
}) {
  return (
    <div
      style={{
        display: 'flex',
        justifyContent: 'space-between',
        fontWeight: bold ? 700 : 400,
        fontSize: large ? '15px' : '13px',
      }}
    >
      <span>{label}</span>
      <span>
        {value < 0 ? '−' : ''}₹{Math.abs(value).toFixed(2)}
      </span>
    </div>
  );
}