import { useState, useEffect } from 'react';
import type { Category, CategoryFormData } from '../../types/catalog';

interface Props {
  initial?: Category;
  onSubmit: (data: CategoryFormData) => Promise<void>;
  onCancel: () => void;
  loading?: boolean;
  error?: string;
}

const inputStyle: React.CSSProperties = {
  width: '100%',
  border: '1px solid var(--rs-neutral-300)',
  borderRadius: 'var(--rs-radius)',
  padding: '8px 12px',
  fontSize: '13px',
  color: 'var(--rs-neutral-900)',
  background: 'var(--rs-white)',
  boxSizing: 'border-box',
};

const labelStyle: React.CSSProperties = {
  display: 'block',
  fontSize: '13px',
  fontWeight: 500,
  color: 'var(--rs-neutral-900)',
  marginBottom: '4px',
};

export function CategoryForm({ initial, onSubmit, onCancel, loading, error }: Props) {
  const [form, setForm] = useState<CategoryFormData>({
    name: initial?.name ?? '',
    description: initial?.description ?? '',
  });

  useEffect(() => {
    if (initial) {
      setForm({ name: initial.name, description: initial.description ?? '' });
    }
  }, [initial]);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    await onSubmit(form);
  };

  return (
    <form onSubmit={handleSubmit} style={{ display: 'flex', flexDirection: 'column', gap: '16px' }}>
      {error && (
        <div
          style={{
            background: 'var(--rs-danger-bg)',
            border: '1px solid var(--rs-danger)',
            color: 'var(--rs-danger)',
            padding: '10px 14px',
            borderRadius: 'var(--rs-radius)',
            fontSize: '13px',
          }}
        >
          {error}
        </div>
      )}

      <div>
        <label style={labelStyle}>
          Category Name <span style={{ color: 'var(--rs-danger)' }}>*</span>
        </label>
        <input
          type="text"
          value={form.name}
          onChange={(e) => setForm((f) => ({ ...f, name: e.target.value }))}
          placeholder="e.g. Sarees, Kurtis, Tops"
          maxLength={150}
          required
          style={inputStyle}
        />
      </div>

      <div>
        <label style={labelStyle}>Description</label>
        <textarea
          value={form.description}
          onChange={(e) => setForm((f) => ({ ...f, description: e.target.value }))}
          placeholder="Optional description"
          maxLength={500}
          rows={3}
          style={{ ...inputStyle, resize: 'vertical' }}
        />
      </div>

      <div style={{ display: 'flex', gap: '12px', justifyContent: 'flex-end', paddingTop: '8px' }}>
        <button
          type="button"
          onClick={onCancel}
          style={{
            padding: '8px 16px',
            fontSize: '13px',
            border: '1px solid var(--rs-neutral-300)',
            borderRadius: 'var(--rs-radius)',
            color: 'var(--rs-neutral-900)',
            background: 'var(--rs-white)',
            cursor: 'pointer',
          }}
        >
          Cancel
        </button>
        <button
          type="submit"
          disabled={loading}
          style={{
            padding: '8px 16px',
            fontSize: '13px',
            border: 'none',
            borderRadius: 'var(--rs-radius)',
            color: 'var(--rs-white)',
            background: 'var(--rs-primary)',
            cursor: loading ? 'not-allowed' : 'pointer',
            opacity: loading ? 0.6 : 1,
          }}
        >
          {loading ? 'Saving...' : initial ? 'Update Category' : 'Create Category'}
        </button>
      </div>
    </form>
  );
}