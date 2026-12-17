// W1 slice 4c: give one permission in one shop to one staff member.
import { useState } from 'react';
import { getApiError } from '../../api/apiError';
import { isPastDate, toExpiryTime } from '../../services/organization/accessExpiry';
import { organizationService } from '../../services/organization/organizationService';
import type { MyShop, ShopCapability, StaffMember } from '../../types/organization';

export const CAPABILITY_LABEL: Record<ShopCapability, string> = {
  View: 'View shop',
  Sell: 'Sell',
  Refund: 'Refund',
  ManageStock: 'Manage stock',
  ViewCost: 'View cost price',
  OverrideRate: 'Change rate',
  Export: 'Export data',
  ManageShop: 'Manage shop',
};

interface Props {
  staff: StaffMember[];
  shops: MyShop[];
  onSaved: () => void;
}

export default function GrantAccessForm({ staff, shops, onSaved }: Props) {
  const [userId, setUserId] = useState('');
  const [shopId, setShopId] = useState('');
  const [capability, setCapability] = useState<ShopCapability>('View');
  const [expiryDate, setExpiryDate] = useState('');
  const [error, setError] = useState('');
  const [saving, setSaving] = useState(false);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!userId || !shopId) return setError('Choose a staff member and a shop.');
    if (isPastDate(expiryDate)) return setError('The expiry date must be today or later.');

    setSaving(true);
    setError('');
    try {
      await organizationService.grantAccess({ userId, shopId, capability, expiresAt: toExpiryTime(expiryDate) });
      onSaved();
    } catch (err) {
      setError(getApiError(err).message);
    } finally {
      setSaving(false);
    }
  };

  return (
    <form className="rms-form" onSubmit={handleSubmit} aria-label="Give access">
      <label>
        Staff member
        <select value={userId} onChange={(e) => setUserId(e.target.value)}>
          <option value="">Select</option>
          {staff.map((s) => (
            <option key={s.id} value={s.id}>{s.fullName} ({s.email})</option>
          ))}
        </select>
      </label>
      <label>
        Shop
        <select value={shopId} onChange={(e) => setShopId(e.target.value)}>
          <option value="">Select</option>
          {shops.map((s) => (
            <option key={s.shopId} value={s.shopId}>{s.code} – {s.name}</option>
          ))}
        </select>
      </label>
      <label>
        Permission
        <select value={capability} onChange={(e) => setCapability(e.target.value as ShopCapability)}>
          {Object.entries(CAPABILITY_LABEL).map(([value, label]) => (
            <option key={value} value={value}>{label}</option>
          ))}
        </select>
      </label>
      <label>
        Expiry date (optional)
        <input type="date" value={expiryDate} onChange={(e) => setExpiryDate(e.target.value)} />
      </label>
      <button type="submit" className="rms-button rms-button-primary" disabled={saving}>
        {saving ? 'Saving…' : 'Give access'}
      </button>
      {error && <p className="rms-error" role="alert">{error}</p>}
    </form>
  );
}