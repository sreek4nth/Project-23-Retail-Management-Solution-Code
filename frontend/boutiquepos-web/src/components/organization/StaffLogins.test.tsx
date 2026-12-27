// W6-C06: the owner's staff login controls - a reason is needed, switch off / on and role change are sent once with
// the reason, and the list is reloaded; a server refusal is shown. The server decides; this only sends the request.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { organizationService } from '../../services/organization/organizationService';
import StaffLogins from './StaffLogins';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../../services/organization/organizationService', () => ({
  organizationService: { getStaffAccounts: vi.fn(), setStaffActive: vi.fn(), setStaffRole: vi.fn() },
}));

const svc = vi.mocked(organizationService);
const asha = { id: 'u2', fullName: 'Asha', email: 'asha@example.com', role: 'Cashier' as const, isActive: true, activeShopGrants: 2 };

let box: HTMLDivElement; let root: Root;
beforeEach(() => {
  svc.getStaffAccounts.mockReset().mockResolvedValue({ data: [asha] } as never);
  svc.setStaffActive.mockReset().mockResolvedValue({ data: { ...asha, isActive: false } } as never);
  svc.setStaffRole.mockReset().mockResolvedValue({ data: { ...asha, role: 'StoreManager' } } as never);
  box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box);
});
afterEach(() => { act(() => root.unmount()); box.remove(); });

const flush = async () => { await act(async () => { await new Promise((r) => setTimeout(r, 0)); }); };
const render = async () => { await act(async () => { root.render(<StaffLogins />); }); await flush(); };
const typeReason = async (text: string) => {
  const input = box.querySelector('input[aria-label="Reason for the change"]') as HTMLInputElement;
  const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
  await act(async () => { setter.call(input, text); input.dispatchEvent(new Event('input', { bubbles: true })); });
};
const button = (label: string) => Array.from(box.querySelectorAll('button')).find((b) => b.textContent === label)!;

describe('W6-C06 staff logins', () => {
  it('needs a reason, then switches the login off once with the reason and reloads', async () => {
    await render();
    expect(box.textContent).toContain('Asha');
    expect(box.textContent).toContain('On');

    await act(async () => { button('Switch off').click(); });
    expect(svc.setStaffActive).not.toHaveBeenCalled();
    expect(box.textContent).toContain('Type the reason first');

    await typeReason('Synthetic: left the job');
    await act(async () => { button('Switch off').click(); });
    await flush();
    expect(svc.setStaffActive).toHaveBeenCalledTimes(1);
    expect(svc.setStaffActive).toHaveBeenCalledWith('u2', false, 'Synthetic: left the job');
    expect(svc.getStaffAccounts).toHaveBeenCalledTimes(2);
    expect(box.textContent).toContain('Earlier sign-ins of this login no longer work');
  });

  it('changes the role with the reason, and shows a refusal from the server', async () => {
    await render();
    await typeReason('Synthetic: counter work');
    const select = box.querySelector('select[aria-label="Role of Asha"]') as HTMLSelectElement;
    await act(async () => { select.value = 'StoreManager'; select.dispatchEvent(new Event('change', { bubbles: true })); });
    await flush();
    expect(svc.setStaffRole).toHaveBeenCalledWith('u2', 'StoreManager', 'Synthetic: counter work');

    svc.setStaffActive.mockRejectedValueOnce(Object.assign(new Error('Request failed with status code 403'), {
      isAxiosError: true, response: { status: 403, data: { error: 'You cannot change your own login here.' } },
    }));
    await typeReason('Synthetic');
    await act(async () => { button('Switch off').click(); });
    await flush();
    expect(box.textContent).toContain('You cannot change your own login here.');
  });
});
