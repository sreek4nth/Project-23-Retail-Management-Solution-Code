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
    <div className="ui-page rms-legacy">

      {/* Page Header */}
      <div className="ui-head">
        <div>
          <h1 className="ui-title">
            Categories
          </h1>
          <p className="ui-sub">
            Manage product categories for your store
          </p>
        </div>
        <button
          onClick={openCreate}
          className="ui-button is-primary"
        >
          + Add Category
        </button>
      </div>

      {pageError && (
        <div className="ui-note is-danger">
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
              {categories.map((cat) => (
                <tr
                  key={cat.id}
                >
                  <td style={{ fontWeight: '500' }}>{cat.name}</td>
                  <td>{cat.description || '—'}</td>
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