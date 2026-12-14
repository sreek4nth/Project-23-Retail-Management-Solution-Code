// src/pages/hsn/HsnManagementPage.tsx
// Phase 7 — Module 7.2: HSN code master management.
// Create, view, and edit HSN codes. Admin and Manager only.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.

import { useEffect, useState } from 'react';
import { useAuth } from '../../auth/useAuth';
import { hsnService } from '../../services/gst/gstService';
import type { HsnCode, HsnCodeFormData } from '../../types/gst';

const card: React.CSSProperties = {
  background: 'var(--rs-white)',
  borderRadius: 'var(--rs-radius)',
  border: '1px solid var(--rs-neutral-300)',
  marginBottom: '20px',
};

const inputStyle: React.CSSProperties = {
  width: '100%',
  padding: '8px 12px',
  fontSize: '14px',
  border: '1px solid var(--rs-neutral-300)',
  borderRadius: 'var(--rs-radius)',
  outline: 'none',
  boxSizing: 'border-box',
  background: 'var(--rs-white)',
  color: 'var(--rs-neutral-900)',
};

const btn = (color = 'var(--rs-primary)', outline = false): React.CSSProperties => ({
  padding: '8px 16px',
  background: outline ? 'var(--rs-white)' : color,
  color: outline ? color : 'var(--rs-white)',
  border: outline ? `1px solid ${color}` : 'none',
  borderRadius: 'var(--rs-radius)',
  fontSize: '13px',
  fontWeight: 500,
  cursor: 'pointer',
});

const COMMON_GST_RATES = [0, 5, 12, 18, 28];

const emptyForm = (): HsnCodeFormData => ({ hsnCode: '', description: '', gstRatePercent: 5 });

export default function HsnManagementPage() {
  const { user } = useAuth();

  const [codes, setCodes] = useState<HsnCode[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');

  // Form
  const [showForm, setShowForm] = useState(false);
  const [editingId, setEditingId] = useState<string | null>(null);
  const [form, setForm] = useState<HsnCodeFormData>(emptyForm());
  const [formErrors, setFormErrors] = useState<Partial<HsnCodeFormData>>({});
  const [saving, setSaving] = useState(false);
  const [saveSuccess, setSaveSuccess] = useState('');

  // Search
  const [search, setSearch] = useState('');

  useEffect(() => { load(); }, []);

  const load = async () => {
    setLoading(true);
    try {
      const data = await hsnService.getAll();
      setCodes(data);
    } catch {
      setError('Failed to load HSN codes.');
    } finally {
      setLoading(false);
    }
  };

  const validate = (): boolean => {
    const errs: Partial<HsnCodeFormData> = {};
    if (!form.hsnCode.trim()) errs.hsnCode = 'HSN code is required.';
    else if (!/^\d{4,8}$/.test(form.hsnCode.trim())) errs.hsnCode = 'HSN code must be 4–8 digits.';
    if (!form.description.trim()) errs.description = 'Description is required.';
    if (form.gstRatePercent < 0 || form.gstRatePercent > 100)
      errs.gstRatePercent = 0; // use 0 as sentinel
    setFormErrors(errs);
    return Object.keys(errs).length === 0;
  };

  const handleSave = async () => {
    if (!validate()) return;
    setSaving(true);
    setError('');
    try {
      if (editingId) {
        const updated = await hsnService.update(editingId, form);
        setCodes(prev => prev.map(c => c.id === editingId ? updated : c));
        setSaveSuccess(`HSN code "${updated.hsnCode}" updated.`);
      } else {
        const created = await hsnService.create(form);
        setCodes(prev => [created, ...prev]);
        setSaveSuccess(`HSN code "${created.hsnCode}" created.`);
      }
      cancelForm();
      setTimeout(() => setSaveSuccess(''), 3000);
    } catch (err: unknown) {
      const msg = (err as { response?: { data?: { message?: string } } })?.response?.data?.message;
      setError(msg || 'Failed to save. HSN code may already exist for this tenant.');
    } finally {
      setSaving(false);
    }
  };

  const handleEdit = (code: HsnCode) => {
    setEditingId(code.id);
    setForm({ hsnCode: code.hsnCode, description: code.description, gstRatePercent: code.gstRatePercent });
    setFormErrors({});
    setShowForm(true);
    window.scrollTo({ top: 0, behavior: 'smooth' });
  };

  const cancelForm = () => {
    setShowForm(false);
    setEditingId(null);
    setForm(emptyForm());
    setFormErrors({});
  };

  const filtered = codes.filter(c =>
    c.hsnCode.includes(search) ||
    c.description.toLowerCase().includes(search.toLowerCase())
  );

  if (user?.role === 'Cashier') {
    return (
      <div style={{ padding: '32px' }}>
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '20px' }}>
          <p style={{ color: 'var(--rs-danger)', margin: 0 }}>
            Access Denied — HSN Management is restricted to Admin and Manager roles.
          </p>
        </div>
      </div>
    );
  }

  return (
    <div style={{ padding: '32px', maxWidth: '900px' }}>
      {/* Header */}
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', marginBottom: '24px' }}>
        <div>
          <h2 style={{ fontSize: '22px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: '0 0 4px 0' }}>
            HSN Management
          </h2>
          <p style={{ color: 'var(--rs-neutral-600)', fontSize: '14px', margin: 0 }}>
            Manage HSN codes and tax classifications. These codes appear on GST invoices.
          </p>
        </div>
        {!showForm && (
          <button style={btn()} onClick={() => { setShowForm(true); setEditingId(null); setForm(emptyForm()); }}>
            + Add HSN Code
          </button>
        )}
      </div>

      {/* Success / Error banners */}
      {saveSuccess && (
        <div style={{ background: 'var(--rs-success-bg)', border: '1px solid var(--rs-success)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', marginBottom: '16px', fontSize: '13px', color: 'var(--rs-success)' }}>
          ✅ {saveSuccess}
        </div>
      )}
      {error && (
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', marginBottom: '16px', fontSize: '13px', color: 'var(--rs-danger)' }}>
          {error}
        </div>
      )}

      {/* Add / Edit form */}
      {showForm && (
        <div style={{ ...card, padding: '24px', marginBottom: '20px' }}>
          <h3 style={{ fontSize: '16px', fontWeight: 600, margin: '0 0 20px 0', color: 'var(--rs-neutral-900)' }}>
            {editingId ? 'Edit HSN Code' : 'Add New HSN Code'}
          </h3>

          <div style={{ display: 'grid', gridTemplateColumns: '1fr 2fr 1fr', gap: '16px', marginBottom: '16px' }}>
            {/* HSN Code */}
            <div>
              <label style={{ display: 'block', fontSize: '13px', fontWeight: 600, color: 'var(--rs-neutral-900)', marginBottom: '6px' }}>
                HSN Code <span style={{ color: 'var(--rs-danger)' }}>*</span>
              </label>
              <input
                style={{ ...inputStyle, borderColor: formErrors.hsnCode ? 'var(--rs-danger)' : 'var(--rs-neutral-300)' }}
                value={form.hsnCode}
                onChange={e => { setForm(f => ({ ...f, hsnCode: e.target.value })); setFormErrors(fe => ({ ...fe, hsnCode: undefined })); }}
                placeholder="e.g. 6204"
                maxLength={8}
                disabled={!!editingId}
              />
              {formErrors.hsnCode && <p style={{ fontSize: '12px', color: 'var(--rs-danger)', marginTop: '4px' }}>{formErrors.hsnCode}</p>}
            </div>

            {/* Description */}
            <div>
              <label style={{ display: 'block', fontSize: '13px', fontWeight: 600, color: 'var(--rs-neutral-900)', marginBottom: '6px' }}>
                Description <span style={{ color: 'var(--rs-danger)' }}>*</span>
              </label>
              <input
                style={{ ...inputStyle, borderColor: formErrors.description ? 'var(--rs-danger)' : 'var(--rs-neutral-300)' }}
                value={form.description}
                onChange={e => { setForm(f => ({ ...f, description: e.target.value })); setFormErrors(fe => ({ ...fe, description: undefined })); }}
                placeholder="e.g. Women's suits, ensembles and trousers"
              />
              {formErrors.description && <p style={{ fontSize: '12px', color: 'var(--rs-danger)', marginTop: '4px' }}>{formErrors.description}</p>}
            </div>

            {/* GST Rate */}
            <div>
              <label style={{ display: 'block', fontSize: '13px', fontWeight: 600, color: 'var(--rs-neutral-900)', marginBottom: '6px' }}>
                GST Rate % <span style={{ color: 'var(--rs-danger)' }}>*</span>
              </label>
              <select
                style={inputStyle}
                value={form.gstRatePercent}
                onChange={e => setForm(f => ({ ...f, gstRatePercent: Number(e.target.value) }))}
              >
                {COMMON_GST_RATES.map(r => (
                  <option key={r} value={r}>{r}%</option>
                ))}
              </select>
            </div>
          </div>

          <div style={{ display: 'flex', gap: '10px' }}>
            <button style={btn()} onClick={handleSave} disabled={saving}>
              {saving ? 'Saving…' : editingId ? 'Update HSN Code' : 'Create HSN Code'}
            </button>
            <button style={btn('var(--rs-neutral-600)', true)} onClick={cancelForm}>
              Cancel
            </button>
          </div>
        </div>
      )}

      {/* Search */}
      <div style={{ marginBottom: '16px' }}>
        <input
          style={{ ...inputStyle, maxWidth: '320px' }}
          value={search}
          onChange={e => setSearch(e.target.value)}
          placeholder="Search HSN codes or descriptions…"
        />
      </div>

      {/* Table */}
      <div style={card}>
        {loading ? (
          <div style={{ padding: '40px', textAlign: 'center', color: 'var(--rs-neutral-600)' }}>Loading HSN codes…</div>
        ) : filtered.length === 0 ? (
          <div style={{ padding: '40px', textAlign: 'center', color: 'var(--rs-neutral-600)', fontSize: '14px' }}>
            {search ? 'No HSN codes match your search.' : 'No HSN codes created yet. Add your first HSN code above.'}
          </div>
        ) : (
          <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '14px' }}>
            <thead>
              <tr style={{ borderBottom: '1px solid var(--rs-neutral-300)', background: 'var(--rs-neutral-100)' }}>
                <th style={{ padding: '12px 16px', textAlign: 'left', fontWeight: 600, color: 'var(--rs-neutral-600)', fontSize: '13px' }}>HSN Code</th>
                <th style={{ padding: '12px 16px', textAlign: 'left', fontWeight: 600, color: 'var(--rs-neutral-600)', fontSize: '13px' }}>Description</th>
                <th style={{ padding: '12px 16px', textAlign: 'center', fontWeight: 600, color: 'var(--rs-neutral-600)', fontSize: '13px' }}>GST Rate</th>
                <th style={{ padding: '12px 16px', textAlign: 'center', fontWeight: 600, color: 'var(--rs-neutral-600)', fontSize: '13px' }}>Status</th>
                <th style={{ padding: '12px 16px', textAlign: 'center', fontWeight: 600, color: 'var(--rs-neutral-600)', fontSize: '13px' }}>Actions</th>
              </tr>
            </thead>
            <tbody>
              {filtered.map((code, i) => (
                <tr key={code.id} style={{ borderBottom: i < filtered.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none' }}>
                  <td style={{ padding: '12px 16px', fontFamily: 'monospace', fontWeight: 600, color: 'var(--rs-primary)' }}>
                    {code.hsnCode}
                  </td>
                  <td style={{ padding: '12px 16px', color: 'var(--rs-neutral-900)' }}>{code.description}</td>
                  <td style={{ padding: '12px 16px', textAlign: 'center' }}>
                    <span style={{
                      display: 'inline-block',
                      padding: '2px 10px',
                      background: 'var(--rs-primary-tint)',
                      color: 'var(--rs-primary)',
                      borderRadius: '12px',
                      fontSize: '12px',
                      fontWeight: 600,
                    }}>
                      {code.gstRatePercent}%
                    </span>
                  </td>
                  <td style={{ padding: '12px 16px', textAlign: 'center' }}>
                    <span style={{
                      display: 'inline-block',
                      padding: '2px 10px',
                      background: code.isActive ? 'var(--rs-success-bg)' : 'var(--rs-neutral-100)',
                      color: code.isActive ? 'var(--rs-success)' : 'var(--rs-neutral-600)',
                      borderRadius: '12px',
                      fontSize: '12px',
                      fontWeight: 500,
                    }}>
                      {code.isActive ? 'Active' : 'Inactive'}
                    </span>
                  </td>
                  <td style={{ padding: '12px 16px', textAlign: 'center' }}>
                    <button
                      style={{ ...btn('var(--rs-neutral-600)', true), fontSize: '12px', padding: '5px 12px' }}
                      onClick={() => handleEdit(code)}
                    >
                      Edit
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}

        {/* Footer count */}
        {!loading && filtered.length > 0 && (
          <div style={{ padding: '10px 16px', borderTop: '1px solid var(--rs-neutral-300)', fontSize: '12px', color: 'var(--rs-neutral-600)' }}>
            Showing {filtered.length} of {codes.length} HSN codes
          </div>
        )}
      </div>
    </div>
  );
}