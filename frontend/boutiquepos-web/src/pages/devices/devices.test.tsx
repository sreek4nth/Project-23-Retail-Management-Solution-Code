// W5.1-2a (W5.1-02; HW-02, HW-03): the scanner test shows what was read and adds nothing to a bill; the device page
// saves a new version with the version it was loaded at and shows a refusal from the server.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const get = vi.fn();
const post = vi.fn();
vi.mock('../../api/apiClient', () => ({ default: { get: (...a: unknown[]) => get(...a), post: (...a: unknown[]) => post(...a) } }));
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ user: { userId: 'o1', fullName: 'Demo Owner', role: 'BoutiqueOwner' } }) }));

import ScannerTestPage from './ScannerTestPage';
import DevicesPage from './DevicesPage';

const PROFILE = { id: 'd1', kind: 'Scanner', alias: 'Synthetic scanner', model: 'Synthetic model', connection: 'USB keyboard mode',
  scannerPrefix: ']C1', scannerSuffix: null, scannerTerminator: 'Enter', duplicateWindowMs: 80, version: 3, isActive: true };

let box: HTMLDivElement; let root: Root;
const flush = async () => { for (let i = 0; i < 5; i++) await act(async () => { await new Promise((r) => setTimeout(r, 0)); }); };
const q = (id: string) => box.querySelector(`[data-testid="${id}"]`) as HTMLElement | null;
const setValue = (el: HTMLInputElement, v: string) => {
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, v);
  el.dispatchEvent(new Event('input', { bubbles: true }));
};

beforeEach(() => { get.mockReset(); post.mockReset(); box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); });
afterEach(() => { act(() => root.unmount()); box.remove(); });

describe('devices (W5.1-2a)', () => {
  it('scanner test: shows the code after the profile, a repeat read as ignored, and posts nothing', async () => {
    get.mockImplementation((url: string) => url === '/devices/my-counter'
      ? Promise.resolve({ data: { scanner: PROFILE } }) : Promise.resolve({ data: [] }));
    // A fixed clock: both reads fall inside the 80 ms repeat window however slow the test machine is.
    const clock = vi.spyOn(performance, 'now').mockReturnValue(1000);
    await act(async () => { root.render(<MemoryRouter><ScannerTestPage /></MemoryRouter>); });
    await flush();
    expect(q('scanner-test-profile')?.textContent).toContain('Synthetic scanner v3');
    const input = q('scanner-test-input') as HTMLInputElement;
    for (const _ of [1, 2]) {
      await act(async () => { setValue(input, ']C1SYN-EM1'); });
      await act(async () => { input.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true })); });
      await flush();
    }
    const rows = q('scanner-test-reads')!.querySelectorAll('tbody tr');
    expect(rows).toHaveLength(2);
    expect(rows[1].textContent).toContain('SYN-EM1');
    expect(rows[0].textContent).toContain('ignored (repeat read)');
    expect(post).not.toHaveBeenCalled();
    clock.mockRestore();
  });

  it('device page: a change is sent with the version it was loaded at; a refusal is shown', async () => {
    get.mockResolvedValue({ data: [PROFILE] });
    post.mockRejectedValue(Object.assign(new Error('409'), { isAxiosError: true, response: { status: 409, data: { error: 'This profile was changed meanwhile (now version 4).' } } }));
    await act(async () => { root.render(<MemoryRouter><DevicesPage /></MemoryRouter>); });
    await flush();
    expect(q('device-list')?.textContent).toContain('Whole business');
    expect(q('device-list')?.textContent).toContain('not tested since version 3');   // W5.1-5: a test of an earlier version is not shown
    const change = Array.from(box.querySelectorAll('button')).find((b) => b.textContent === 'Change') as HTMLButtonElement;
    await act(async () => { change.click(); });
    expect(q('device-form')?.textContent).toContain('version 3 → 4');
    await act(async () => { (q('device-save') as HTMLButtonElement).click(); });
    await flush();
    expect(post).toHaveBeenCalledWith('/devices', expect.objectContaining({ id: 'd1', expectedVersion: 3, kind: 'Scanner', scannerPrefix: ']C1', duplicateWindowMs: 80 }));
    expect(q('device-form')?.textContent).toContain('changed meanwhile');
  });
});
