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
    <div style={{ padding: '24px', maxWidth: '900px', margin: '0 auto' }}>

      {/* Page Header */}
      <div style={{
        background: 'var(--rs-white)',
        borderRadius: 'var(--rs-radius)',
        padding: '20px 24px',
        marginBottom: '20px',
        border: '1px solid var(--rs-neutral-300)',
        display: 'flex',
        alignItems: 'center',
        justifyContent: 'space-between'
      }}>
        <div style={{ textAlign: 'left' }}>
          <h1 style={{ fontSize: '20px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: 0 }}>
            Brands
          </h1>
          <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '4px 0 0 0' }}>
            Manage product brands for your store
          </p>
        </div>
        <button
          onClick={() => { setFormError(''); setModal({ mode: 'create' }); }}
          style={{
            background: 'var(--rs-primary)',
            color: 'var(--rs-white)',
            border: 'none',
            padding: '8px 16px',
            borderRadius: 'var(--rs-radius)',
            fontSize: '13px',
            fontWeight: '500',
            cursor: 'pointer'
          }}
        >
          + Add Brand
        </button>
      </div>

      {pageError && (
        <div style={{
          background: 'var(--rs-danger-bg)',
          border: '1px solid var(--rs-danger)',
          color: 'var(--rs-danger)',
          padding: '12px 16px',
          borderRadius: 'var(--rs-radius)',
          marginBottom: '16px',
          fontSize: '13px'
        }}>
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
        <div style={{
          background: 'var(--rs-white)',
          borderRadius: 'var(--rs-radius)',
          border: '1px solid var(--rs-neutral-300)',
          overflow: 'hidden'
        }}>
          <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '14px', tableLayout: 'fixed' }}>
            <colgroup>
              <col style={{ width: '25%' }} />
              <col style={{ width: '40%' }} />
              <col style={{ width: '15%' }} />
              <col style={{ width: '20%' }} />
            </colgroup>
            <thead>
              <tr style={{ background: 'var(--rs-neutral-100)', borderBottom: '1px solid var(--rs-neutral-300)' }}>
                <th style={{ textAlign: 'left', padding: '12px 16px', color: 'var(--rs-neutral-600)', fontWeight: '500' }}>Name</th>
                <th style={{ textAlign: 'left', padding: '12px 16px', color: 'var(--rs-neutral-600)', fontWeight: '500' }}>Description</th>
                <th style={{ textAlign: 'left', padding: '12px 16px', color: 'var(--rs-neutral-600)', fontWeight: '500' }}>Status</th>
                <th style={{ textAlign: 'right', padding: '12px 16px', color: 'var(--rs-neutral-600)', fontWeight: '500' }}>Actions</th>
              </tr>
            </thead>
            <tbody>
              {brands.map((brand, index) => (
                <tr
                  key={brand.id}
                  style={{
                    borderBottom: index < brands.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none',
                    transition: 'background 0.15s'
                  }}
                  onMouseEnter={e => (e.currentTarget.style.background = 'var(--rs-neutral-100)')}
                  onMouseLeave={e => (e.currentTarget.style.background = 'var(--rs-white)')}
                >
                  <td style={{ padding: '12px 16px', fontWeight: '500', color: 'var(--rs-neutral-900)', textAlign: 'left' }}>{brand.name}</td>
                  <td style={{ padding: '12px 16px', color: 'var(--rs-neutral-600)', textAlign: 'left' }}>{brand.description || '—'}</td>
                  <td style={{ padding: '12px 16px', textAlign: 'left' }}>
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
                  <td style={{ padding: '12px 16px', textAlign: 'right' }}>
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