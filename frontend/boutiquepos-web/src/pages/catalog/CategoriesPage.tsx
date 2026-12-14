import { useState, useEffect, useCallback } from 'react';
import { CategoryForm } from '../../components/catalog/CategoryForm';
import { categoryService } from '../../services/catalog/categoryService';
import type { Category, CategoryFormData } from '../../types/catalog';

type Modal = { mode: 'create' } | { mode: 'edit'; category: Category } | null;

export default function CategoriesPage() {
  const [categories, setCategories] = useState<Category[]>([]);
  const [loading, setLoading] = useState(true);
  const [modal, setModal] = useState<Modal>(null);
  const [submitting, setSubmitting] = useState(false);
  const [formError, setFormError] = useState('');
  const [pageError, setPageError] = useState('');

  const load = useCallback(async () => {
    setLoading(true);
    setPageError('');
    try {
      const res = await categoryService.getAll(true);
      setCategories(res.data);
    } catch {
      setPageError('Failed to load categories. Please try again.');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => { load(); }, [load]);

  const handleSubmit = async (data: CategoryFormData) => {
    setSubmitting(true);
    setFormError('');
    try {
      if (modal?.mode === 'edit') {
        await categoryService.update(modal.category.id, data);
      } else {
        await categoryService.create(data);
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
    if (!confirm(`Deactivate category "${name}"? It will no longer appear in product listings.`)) return;
    try {
      await categoryService.deactivate(id);
      await load();
    } catch (err: any) {
      alert(err?.response?.data?.error ?? 'Failed to deactivate category.');
    }
  };

  const openEdit = (category: Category) => {
    setFormError('');
    setModal({ mode: 'edit', category });
  };

  const openCreate = () => {
    setFormError('');
    setModal({ mode: 'create' });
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
            Categories
          </h1>
          <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '4px 0 0 0' }}>
            Manage product categories for your store
          </p>
        </div>
        <button
          onClick={openCreate}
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
          + Add Category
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

      {/* Table */}
      {loading ? (
        <div style={{ textAlign: 'center', padding: '64px', color: 'var(--rs-neutral-600)' }}>
          Loading categories...
        </div>
      ) : categories.length === 0 ? (
        <div style={{ textAlign: 'center', padding: '64px', color: 'var(--rs-neutral-600)' }}>
          <p style={{ fontSize: '16px', margin: 0 }}>No categories yet</p>
          <p style={{ fontSize: '13px', marginTop: '4px' }}>Create your first category to get started</p>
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
              {categories.map((cat, index) => (
                <tr
                  key={cat.id}
                  style={{
                    borderBottom: index < categories.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none',
                    transition: 'background 0.15s'
                  }}
                  onMouseEnter={e => (e.currentTarget.style.background = 'var(--rs-neutral-100)')}
                  onMouseLeave={e => (e.currentTarget.style.background = 'var(--rs-white)')}
                >
                  <td style={{ padding: '12px 16px', fontWeight: '500', color: 'var(--rs-neutral-900)', textAlign: 'left' }}>{cat.name}</td>
                  <td style={{ padding: '12px 16px', color: 'var(--rs-neutral-600)', textAlign: 'left' }}>{cat.description || '—'}</td>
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
                      onClick={() => openEdit(cat)}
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
                      onClick={() => handleDeactivate(cat.id, cat.name)}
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

      {/* Modal */}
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
              {modal.mode === 'edit' ? 'Edit Category' : 'New Category'}
            </h2>
            <CategoryForm
              initial={modal.mode === 'edit' ? modal.category : undefined}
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