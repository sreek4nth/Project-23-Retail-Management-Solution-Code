import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { AuthContext } from '../../auth/AuthContext';
import { organizationService } from '../../services/organization/organizationService';
import { settingsService } from '../../services/settings/settingsService';
import SettingsPage from './SettingsPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../../services/organization/organizationService', () => ({
  organizationService: { getStructure: vi.fn() },
}));
vi.mock('../../services/settings/settingsService', () => ({
  settingsService: { getDefinitions: vi.fn(), getEffective: vi.fn(), save: vi.fn() },
}));

const rules = { min: null, max: null, maxLength: null, options: null };
const definitions = [
  { ...rules, key: 'ui.theme', type: 'Choice', description: 'Colour theme.', options: ['light', 'dark'], allowedLevels: ['Group', 'User'] },
  { ...rules, key: 'receipt.footer_text', type: 'Text', description: 'Receipt text.', allowedLevels: ['Group'] },
];
const values = [
  { key: 'ui.theme', value: 'dark', source: 'Group' },
  { key: 'receipt.footer_text', value: '', source: 'Platform' },
];

let root: Root;
let box: HTMLDivElement;

beforeEach(() => {
  vi.mocked(settingsService.getDefinitions).mockReset().mockResolvedValue({ data: definitions } as never);
  vi.mocked(settingsService.getEffective).mockReset().mockResolvedValue({ data: values } as never);
  vi.mocked(settingsService.save).mockReset().mockResolvedValue({} as never);
  vi.mocked(organizationService.getStructure).mockReset().mockResolvedValue({ data: [] } as never);
  box = document.createElement('div');
  document.body.appendChild(box);
  root = createRoot(box);
});

afterEach(() => {
  act(() => root.unmount());
  box.remove();
});

const showAs = (role: string) =>
  act(async () => {
    const user = { userId: 'u1', email: '', fullName: '', role, token: '' };
    root.render(
      <AuthContext.Provider value={{ user, login: () => {}, logout: () => {}, isAuthenticated: true }}>
        <MemoryRouter><SettingsPage /></MemoryRouter>
      </AuthContext.Provider>,
    );
  });

describe('SettingsPage', () => {
  it('lets a cashier change only personal settings', async () => {
    await showAs('Cashier');
    expect(box.textContent).not.toContain('Change settings for');
    expect(organizationService.getStructure).not.toHaveBeenCalled();
    expect(box.querySelectorAll('form').length).toBe(1);
    expect(box.textContent).toContain('This setting is not personal');
  });

  it('shows the value and where it comes from', async () => {
    await showAs('Cashier');
    expect(box.textContent).toContain('Value now: dark from all shops');
  });

  it('clears a personal setting with null', async () => {
    await showAs('Cashier');
    const clear = Array.from(box.querySelectorAll('button')).find((b) => b.textContent === 'Clear')!;
    await act(async () => clear.click());
    expect(settingsService.save).toHaveBeenCalledWith('ui.theme', expect.objectContaining({ level: 'User' }), null);
    expect(box.textContent).toContain('Cleared for: Only for me.');
  });

  it('lets the owner choose all shops', async () => {
    await showAs('BoutiqueOwner');
    const options = Array.from(box.querySelector('select')!.options).map((o) => o.textContent);
    expect(options).toEqual(['Only for me', 'All shops']);
  });
});