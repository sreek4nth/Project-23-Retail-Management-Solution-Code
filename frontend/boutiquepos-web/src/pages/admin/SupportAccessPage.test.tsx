import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { supportAccessService } from '../../services/organization/supportAccessService';
import SupportAccessPage from './SupportAccessPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../../services/organization/supportAccessService', () => ({
  supportAccessService: { get: vi.fn(), setSupportAccount: vi.fn(), open: vi.fn(), stop: vi.fn() },
}));

const account = (id: string, name: string, role: string, isSupportAccount: boolean) =>
  ({ userId: id, fullName: name, email: `${id}@test`, role, isActive: true, isSupportAccount, openUntil: null });

let root: Root;
let box: HTMLDivElement;
const button = (text: string) => Array.from(box.querySelectorAll('button')).find((b) => b.textContent === text)!;

const show = async (grants: unknown[] = []) => {
  vi.mocked(supportAccessService.get).mockResolvedValue({
    data: {
      accounts: [account('o1', 'Owner', 'BoutiqueOwner', false), account('v1', 'Vendor', 'StoreManager', true), account('c1', 'Cashier', 'Cashier', false)],
      grants,
    },
  } as never);
  await act(async () => root.render(<SupportAccessPage />));
};

beforeEach(() => {
  vi.mocked(supportAccessService.setSupportAccount).mockReset().mockResolvedValue({} as never);
  vi.mocked(supportAccessService.open).mockReset().mockResolvedValue({ data: {} } as never);
  vi.mocked(supportAccessService.stop).mockReset().mockResolvedValue({} as never);
  box = document.createElement('div');
  document.body.appendChild(box);
  root = createRoot(box);
});

afterEach(() => {
  act(() => root.unmount());
  box.remove();
});

describe('SupportAccessPage', () => {
  it('lists support accounts, and offers other staff (not the owner) to mark', async () => {
    await show();
    expect(box.textContent).toContain('Closed');
    expect(box.textContent).toContain('Mark as support');
    const markTable = box.querySelectorAll('table')[1];
    expect(markTable.textContent).toContain('Cashier');
    expect(markTable.textContent).not.toContain('Owner');
  });

  it('gives support access with hours and a reason', async () => {
    await show();
    await act(async () => button('Give access').click());
    const reason = box.querySelector<HTMLInputElement>('input[placeholder^="e.g."]')!;
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(reason, 'Set up printer');
      reason.dispatchEvent(new Event('input', { bubbles: true }));
    });
    await act(async () => box.querySelector<HTMLFormElement>('form[aria-label="Give support access"]')!.requestSubmit());
    expect(supportAccessService.open).toHaveBeenCalledWith('v1', 4, 'Set up printer');
  });

  it('stops open support access', async () => {
    await show([{ id: 'g1', userId: 'v1', userName: 'Vendor', reason: 'Printer', startsAt: '2026-12-18T10:00:00Z',
      endsAt: '2026-12-18T14:00:00Z', revokedAt: null, grantedByName: 'Owner', status: 'Open' }]);
    expect(box.textContent).toContain('Open until');
    await act(async () => button('Stop access').click());
    expect(supportAccessService.stop).toHaveBeenCalledWith('g1');
  });

  it('asks before marking a staff account', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true);
    await show();
    await act(async () => button('Mark as support').click());
    expect(confirm).toHaveBeenCalled();
    expect(supportAccessService.setSupportAccount).toHaveBeenCalledWith('c1', true);
    confirm.mockRestore();
  });
});
