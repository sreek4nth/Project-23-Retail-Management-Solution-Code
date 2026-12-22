// W4 slice 7 (OPS-08, CTL-06, CTL-09; W4-06): inventory and payment problems that need a person, for the shops
// the owner or manager can see. Read only: each line opens the screen where the problem is fixed.
import { useCallback, useEffect, useRef, useState } from 'react';
import { DeniedNotice, LoadingNotice, ScrollBox } from '../../components/common/StateNotices';
import { Link } from 'react-router-dom';
import apiClient from '../../api/apiClient';
import { getApiError } from '../../api/apiError';
import { useShop } from '../../shop/ShopContext';

export interface ExceptionItem { kind: string; shop: string; reference: string; detail: string; amount: number | null; at: string; businessDate?: string; link: string }

// W4 slice 9a (F-06): the shop's business day (it changes at 04:00, not midnight), as dd/mm/yyyy.
const day = (i: ExceptionItem) => i.businessDate ? i.businessDate.split('-').reverse().join('/') : new Date(i.at).toLocaleDateString('en-IN');

export const exceptionsService = {
  list: async (shopId?: string): Promise<ExceptionItem[]> =>
    (await apiClient.get<ExceptionItem[]>('/exceptions', { params: { shopId } })).data,
};

export default function ExceptionListPage() {
  const { scope } = useShop();
  const [shopId, setShopId] = useState('');
  const [items, setItems] = useState<ExceptionItem[] | null>(null);
  const [error, setError] = useState('');
  const [denied, setDenied] = useState('');
  const request = useRef(0);

  // W4 slice 8 (UX-05): an older answer for another shop is ignored; the list is cleared while loading.
  const load = useCallback(async () => {
    const mine = ++request.current;
    setError(''); setDenied('');
    try {
      const list = await exceptionsService.list(shopId || undefined);
      if (mine === request.current) setItems(list);
    } catch (err) {
      if (mine !== request.current) return;
      setItems([]);
      const info = getApiError(err, 'Could not load the exception list.');
      if (info.status === 403) setDenied(info.message); else setError(info.message);
    }
  }, [shopId]);
  useEffect(() => { setItems(null); void load(); }, [load]);

  const kinds = items ? Array.from(new Set(items.map(i => i.kind))) : [];
  return (
    <div style={{ padding: '32px', maxWidth: '980px' }}>
      <h2 style={{ fontSize: '22px', fontWeight: 700, margin: '0 0 6px 0' }}>Exceptions</h2>
      <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '0 0 16px 0' }}>
        Stock and payment problems that need someone: payment exceptions, deliveries not done, stock below zero, counts to approve, refunds not settled and customers over their credit limit.
      </p>
      <label style={{ fontSize: '13px' }}>Shop{' '}
        <select aria-label="Shop" value={shopId} onChange={e => setShopId(e.target.value)}>
          <option value="">All my shops</option>
          {(scope?.shops ?? []).map(s => <option key={s.shopId} value={s.shopId}>{s.code} · {s.name}</option>)}
        </select>
      </label>
      {error && <p role="alert" style={{ color: 'var(--rs-danger)', fontSize: '13px' }}>{error}</p>}
      {denied && <DeniedNotice message={denied} />}
      {items === null && <LoadingNotice what="the exceptions" />}
      {items && items.length === 0 && !error && !denied && <p style={{ fontSize: '13px' }} data-testid="no-exceptions">Nothing needs attention.</p>}
      {items && items.length > 0 && (
        <>
          <p style={{ fontSize: '13px' }} data-testid="exception-counts">{kinds.map(k => `${k}: ${items.filter(i => i.kind === k).length}`).join(' · ')}</p>
          <ScrollBox><table className="rms-data-table" style={{ width: '100%', fontSize: '13px', borderCollapse: 'collapse' }}>
            <thead><tr style={{ textAlign: 'left' }}><th>Business day</th><th>Problem</th><th>Shop</th><th>What</th><th>Detail</th><th style={{ textAlign: 'right' }}>Amount / qty</th><th /></tr></thead>
            <tbody>
              {items.map((i, n) => (
                <tr key={n} style={{ borderTop: '1px solid var(--rs-neutral-200)' }}>
                  <td>{day(i)}</td>
                  <td>{i.kind}</td><td>{i.shop}</td><td>{i.reference}</td><td>{i.detail}</td>
                  <td style={{ textAlign: 'right' }}>{i.amount === null ? '' : i.amount.toLocaleString('en-IN', { maximumFractionDigits: 3 })}</td>
                  <td><Link to={i.link}>Open</Link></td>
                </tr>
              ))}
            </tbody>
          </table></ScrollBox>
        </>
      )}
    </div>
  );
}
