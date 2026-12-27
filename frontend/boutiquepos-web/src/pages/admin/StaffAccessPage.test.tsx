import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { AuthContext } from '../../auth/AuthContext';
import { organizationService } from '../../services/organization/organizationService';
import StaffAccessPage from './StaffAccessPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../../services/organization/organizationService', () => ({
  organizationService: { getStaff: vi.fn(), getGrants: vi.fn(), revokeAccess: vi.fn(), getStaffAccounts: vi.fn().mockResolvedValue({ data: [] }) },
}));

vi.mock('../../shop/ShopContext', () => ({
  useShop: () => ({ scope: { allShops: true, shops: [{ shopId: 's1', code: 'S1', name: 'Main' }] } }),
}));

let root: Root;
let box: HTMLDivElement;

beforeEach(() => {
  vi.mocked(organizationService.getStaff).mockReset()
    .mockResolvedValue({ data: [{ id: 'u2', fullName: 'Asha', email: 'asha@example.com', role: 'Cashier' }] } as never);
  vi.mocked(organizationService.getGrants).mockReset()
    .mockResolvedValue({ data: [{ id: 'g1', userId: 'u2', shopId: 's1', capability: 'Sell', expiresAt: null }] } as never);
  vi.mocked(organizationService.revokeAccess).mockReset().mockResolvedValue({} as never);
  box = document.createElement('div');
  document.body.appendChild(box);
  root = createRoot(box);
});

afterEach(() => {
  act(() => root.unmount());
  box.remove();
  vi.unstubAllGlobals();
});

const showAs = (role: string) =>
  act(async () => {
    const user = { userId: 'u1', email: '', fullName: '', role, token: '' };
    root.render(
      <AuthContext.Provider value={{ user, login: () => {}, logout: () => {}, isAuthenticated: true }}>
        <StaffAccessPage />
      </AuthContext.Provider>,
    );
  });

const clickRemove = (answer: boolean) => {
  vi.stubGlobal('confirm', () => answer);
  const button = Array.from(box.querySelectorAll('button')).find((b) => b.textContent === 'Remove')!;
  return act(async () => button.click());
};

describe('StaffAccessPage', () => {
  it('shows current access to the owner', async () => {
    await showAs('BoutiqueOwner');
    const row = box.querySelector('tbody tr')!;
    expect(Array.from(row.children).map((c) => c.textContent))
      .toEqual(['Asha', 'S1 – Main', 'Sell', 'No expiry', 'Remove']);
  });

  it('does not load anything for a manager', async () => {
    await showAs('StoreManager');
    expect(box.textContent).toContain('Only the owner');
    expect(organizationService.getStaff).not.toHaveBeenCalled();
  });

  it('removes access only after the owner confirms', async () => {
    await showAs('BoutiqueOwner');
    await clickRemove(false);
    expect(organizationService.revokeAccess).not.toHaveBeenCalled();
    await clickRemove(true);
    expect(organizationService.revokeAccess).toHaveBeenCalledWith('g1');
  });
});