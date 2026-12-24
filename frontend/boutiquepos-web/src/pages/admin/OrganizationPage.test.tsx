import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { AuthContext } from '../../auth/AuthContext';
import { organizationService } from '../../services/organization/organizationService';
import OrganizationPage from './OrganizationPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../../services/organization/organizationService', () => ({
  organizationService: { getStructure: vi.fn(), updateEntity: vi.fn() },
}));

const structure = [{
  id: 'e1', name: 'Sample Entity', gstin: null,
  shops: [{ id: 's1', code: 'S1', name: 'Main', godowns: [], counters: [{ id: 'c1', code: 'C1', name: 'Front' }] }],
}];

let root: Root;
let box: HTMLDivElement;

beforeEach(() => {
  vi.mocked(organizationService.getStructure).mockReset().mockResolvedValue({ data: structure } as never);
  box = document.createElement('div');
  root = createRoot(box);
});

afterEach(() => act(() => root.unmount()));

const showAs = (role: string) =>
  act(async () => {
    const user = { userId: 'u1', email: '', fullName: '', role, token: '' };
    root.render(
      <AuthContext.Provider value={{ user, login: () => {}, logout: () => {}, isAuthenticated: true }}>
        <OrganizationPage />
      </AuthContext.Provider>,
    );
  });

const buttons = () => Array.from(box.querySelectorAll('button')).map((b) => b.textContent);

describe('OrganizationPage', () => {
  it('shows the structure and the add buttons to the owner', async () => {
    await showAs('BoutiqueOwner');
    expect(box.textContent).toContain('S1 – Main');
    expect(box.textContent).toContain('C1 – Front');
    expect(buttons()).toEqual(['Add legal entity', 'Edit name / GSTIN', 'Add godown', 'Add counter', 'Add shop']);
  });

  it('shows the structure to a manager without add buttons', async () => {
    await showAs('StoreManager');
    expect(box.textContent).toContain('S1 – Main');
    expect(buttons()).toEqual([]);
  });

  it('does not load the structure for a cashier', async () => {
    await showAs('Cashier');
    expect(box.textContent).toContain('Only owners and managers');
    expect(organizationService.getStructure).not.toHaveBeenCalled();
  });

  it('lets the owner set a business GSTIN and says saved bills keep theirs (W6 F-84)', async () => {
    vi.mocked(organizationService.updateEntity).mockReset().mockResolvedValue({ data: {} } as never);
    await showAs('BoutiqueOwner');
    const click = (label: string) =>
      act(async () => {
        Array.from(box.querySelectorAll('button')).find((b) => b.textContent === label)!.click();
      });
    await click('Edit name / GSTIN');
    const inputs = box.querySelectorAll('input');
    const type = (el: HTMLInputElement, value: string) =>
      act(async () => {
        const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
        setter.call(el, value);
        el.dispatchEvent(new Event('input', { bubbles: true }));
      });
    await type(inputs[1] as HTMLInputElement, '32abcde1234f1z5');
    await click('Save');
    expect(organizationService.updateEntity).toHaveBeenCalledWith('e1', 'Sample Entity', '32ABCDE1234F1Z5');
    expect(box.textContent).toContain('bills already made keep their details');
  });

  it('shows no edit button to a manager', async () => {
    await showAs('StoreManager');
    expect(buttons()).not.toContain('Edit name / GSTIN');
  });
});
