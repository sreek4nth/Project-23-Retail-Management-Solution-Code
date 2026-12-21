// W2 slice 6a (NR-08): list of estimates, newest first, with search.
import { useEffect, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { estimatesService, ESTIMATE_STATUS_TEXT } from '../../services/estimates/estimatesService';
import { getApiError } from '../../api/apiError';
import type { EstimateListItem } from '../../types/estimates';

const inr = (n: number) => `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;

export default function EstimatesPage() {
  const navigate = useNavigate();
  const [items, setItems] = useState<EstimateListItem[]>([]);
  const [search, setSearch] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);

  const load = async (term: string) => {
    setLoading(true);
    setError(null);
    try {
      const { data } = await estimatesService.list({ search: term || undefined, pageSize: 50 });
      setItems(data.items);
    } catch (err) {
      setError(getApiError(err, 'Could not load estimates.').message);
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => { void load(''); }, []);

  return (
    <div style={{ padding: '24px', maxWidth: '1000px' }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '16px' }}>
        <h1 style={{ margin: 0 }}>Estimates</h1>
        <Link to="/estimates/new" className="rms-button">New estimate</Link>
      </div>
      <form onSubmit={(e) => { e.preventDefault(); void load(search.trim()); }} style={{ marginBottom: '12px' }}>
        <input
          aria-label="Search estimates"
          placeholder="Estimate number, customer name or phone"
          value={search}
          onChange={(e) => setSearch(e.target.value)}
          style={{ padding: '8px', width: '320px' }}
        />
        <button type="submit" className="rms-button" style={{ marginLeft: '8px' }}>Search</button>
      </form>
      {error && <div role="alert" style={{ color: 'var(--rs-danger)', marginBottom: '12px' }}>{error}</div>}
      {loading ? <p>Loading…</p> : items.length === 0 ? <p>No estimates yet.</p> : (
        <table style={{ width: '100%', borderCollapse: 'collapse' }}>
          <thead>
            <tr style={{ textAlign: 'left' }}>
              <th>Number</th><th>Customer</th><th>Status</th><th>Copied from</th><th>Lines</th><th style={{ textAlign: 'right', paddingRight: '24px' }}>Total</th><th>Date</th>
            </tr>
          </thead>
          <tbody>
            {items.map((e) => (
              <tr key={e.estimateId} onClick={() => navigate(`/estimates/${e.estimateId}`)} style={{ cursor: 'pointer', borderTop: '1px solid var(--rs-neutral-200)' }}>
                <td><Link to={`/estimates/${e.estimateId}`}>{e.estimateNumber}</Link></td>
                <td>{e.customerName ?? '—'}</td>
                <td>{ESTIMATE_STATUS_TEXT[e.status]}</td>
                <td>{e.originEstimateNumber ?? '—'}</td>
                <td>{e.lineCount}</td>
                <td style={{ textAlign: 'right', paddingRight: '24px' }}>{inr(e.grandTotal)}</td>
                <td>{new Date(e.createdAt).toLocaleDateString('en-IN')}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  );
}
