import { useState, useEffect, useCallback } from 'react';
import { BrandForm } from '../../components/catalog/BrandForm';
import { brandService } from '../../services/catalog/brandService';
import type { Brand, BrandFormData } from '../../types/catalog';

type Modal = { mode: 'create' } | { mode: 'edit'; brand: Brand } | null;

export default function BrandsPage() {
  const [brands, setBrands] = useState<Brand[]>([]);
  const [loading, setLoading] = useState(true);
  const [modal, setModal] = useState<Modal>(null);
  const [submitting, setSubmitting] = useState(false);
  const [formError, setFormError] = useState('');
  const [pageError, setPageError] = useState('');

  const load = useCallback(async () => {
    setLoading(true);
    setPageError('');
    try {
      const res = await brandService.getAll(true);
      setBrands(res.data);
    } catch {
      setPageError('Failed to load brands. Please try again.');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => { load(); }, [load]);

  const handleSubmit = async (data: BrandFormData) => {
    setSubmitting(true);
    setFormError('');
    try {
      if (modal?.mode === 'edit') {
        await brandService.update(modal.brand.id, data);
      } else {
        await brandService.create(data);
      }
      setModal(null);
      await load();
    } catch (err: any) {
      setFormError(err?.response?.data?.error ?? 'An error occurred. Please try again.');
    } finally {
      setSubmitting(false);
    }
  };

  const handleDeactivate = async (id: string, name: string) => {
    if (!confirm(`Deactivate brand "${name}"?`)) return;
    try {
      await brandService.deactivate(id);
      await load();
    } catch (err: any) {
      alert(err?.response?.data?.error ?? 'Failed to deactivate brand.');
    }
  };

  return (
    <div className="ui-page rms-legacy">

      {/* Page Header */}
      <div className="ui-head">
        <div>
          <h1 className="ui-title">
            Brands
          </h1>
          <p className="ui-sub">
            Manage product brands for your store
          </p>
        </div>
        <button
          onClick={() => { setFormError(''); setModal({ mode: 'create' }); }}
          className="ui-button is-primary"
        >
          + Add Brand
        </button>
      </div>

      {pageError && (
        <div className="ui-note is-danger">
          {pageError}
        </div>
      )}

      {loading ? (
        <div style={{ textAlign: 'center', padding: '64px', color: 'var(--rs-neutral-600)' }}>
          Loading brands...
        </div>
      ) : brands.length === 0 ? (
        <div style={{ textAlign: 'center', padding: '64px', color: 'var(--rs-neutral-600)' }}>
          <p style={{ fontSize: '16px', margin: 0 }}>No brands yet</p>
          <p style={{ fontSize: '13px', marginTop: '4px' }}>Create your first brand to get started</p>
        </div>
      ) : (
        <div className="ui-panel is-flush ui-table-wrap">
          <table className="ui-table" style={{ tableLayout: 'fixed' }}>
            <colgroup>
              <col style={{ width: '25%' }} />
              <col style={{ width: '40%' }} />
              <col style={{ width: '15%' }} />
              <col style={{ width: '20%' }} />
            </colgroup>
            <thead>
              <tr>
                <th>Name</th>
                <th>Description</th>
                <th>Status</th>
                <th className="num">Actions</th>
              </tr>
            </thead>
            <tbody>
              {brands.map((brand) => (
                <tr
                  key={brand.id}
                >
                  <td style={{ fontWeight: '500' }}>{brand.name}</td>
                  <td>{brand.description || '—'}</td>
                  <td>
                    <span style={{
                      display: 'inline-block',
                      padding: '2px 8px',
                      borderRadius: '4px',
                      fontSize: '12px',
                      fontWeight: '500',
                      background: 'var(--rs-success-bg)',
                      color: 'var(--rs-success)'
                    }}>
                      Active
                    </span>
                  </td>
                  <td className="num">
                    <button
                      onClick={() => { setFormError(''); setModal({ mode: 'edit', brand }); }}
                      style={{
                        color: 'var(--rs-primary)',
                        background: 'none',
                        border: 'none',
                        fontSize: '13px',
                        fontWeight: '500',
                        cursor: 'pointer',
                        marginRight: '12px'
                      }}
                    >
                      Edit
                    </button>
                    <button
                      onClick={() => handleDeactivate(brand.id, brand.name)}
                      style={{
                        color: 'var(--rs-danger)',
                        background: 'none',
                        border: 'none',
                        fontSize: '13px',
                        fontWeight: '500',
                        cursor: 'pointer'
                      }}
                    >
                      Deactivate
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {modal && (
        <div style={{
          position: 'fixed',
          inset: 0,
          background: 'rgba(0,0,0,0.4)',
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'center',
          zIndex: 50,
          padding: '16px'
        }}>
          <div style={{
            background: 'var(--rs-white)',
            borderRadius: 'var(--rs-radius)',
            boxShadow: '0 20px 60px rgba(0,0,0,0.2)',
            width: '100%',
            maxWidth: '440px',
            padding: '24px'
          }}>
            <h2 style={{ fontSize: '16px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: '0 0 16px 0' }}>
              {modal.mode === 'edit' ? 'Edit Brand' : 'New Brand'}
            </h2>
            <BrandForm
              initial={modal.mode === 'edit' ? modal.brand : undefined}
              onSubmit={handleSubmit}
              onCancel={() => setModal(null)}
              loading={submitting}
              error={formError}
            />
          </div>
        </div>
      )}
    </div>
  );
}