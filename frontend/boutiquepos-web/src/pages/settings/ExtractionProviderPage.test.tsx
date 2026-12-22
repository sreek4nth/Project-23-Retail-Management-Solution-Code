// W3 slice 9 (check W3-06): the optional provider page shows OFF and "no provider installed" by default,
// keeps "Switch on" disabled until a connection test passed, and marks a test double as simulated.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import ExtractionProviderPage from './ExtractionProviderPage';
import type { ProviderOverview } from '../../types/extractionProvider';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const overview = vi.fn(), save = vi.fn(), probe = vi.fn(), setEnabled = vi.fn();
vi.mock('../../services/purchasing/extractionProviderService', () => ({
  extractionProviderService: {
    overview: () => overview(), save: (...a: unknown[]) => save(...a), probe: () => probe(), setEnabled: (...a: unknown[]) => setEnabled(...a),
  },
}));

const base = (over: Partial<ProviderOverview> = {}): ProviderOverview => ({
  settings: { isEnabled: false, timeoutSeconds: 30, maxFileMb: 5, maxPages: 5, monthlyCallLimit: 0, monthlyCostLimit: 0, estimatedCostPerCall: 0,
    allowedSupplierIds: [], version: 1, connectionTestPassed: false },
  adapters: [], callsThisMonth: 0, estimatedCostThisMonth: 0, recentUsage: [],
  note: 'No outside reading provider is installed on this server. External AI is off.', ...over,
});

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { [overview, save, probe, setEnabled].forEach(f => f.mockReset()); box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); });
afterEach(() => { act(() => root.unmount()); box.remove(); });

const render = () => act(async () => { root.render(<MemoryRouter><ExtractionProviderPage /></MemoryRouter>); });
const button = (text: string) => Array.from(box.querySelectorAll('button')).find(b => b.textContent === text) as HTMLButtonElement | undefined;

describe('ExtractionProviderPage', () => {
  it('is off by default with no provider installed', async () => {
    overview.mockResolvedValue(base());
    await render();
    expect(box.querySelector('[data-testid="provider-state"]')?.textContent).toContain('OFF');
    expect(box.querySelector('[data-testid="provider-note"]')?.textContent).toContain('No outside reading provider is installed');
    expect((box.querySelector('select[aria-label="Adapter"]') as HTMLSelectElement).disabled).toBe(true);
    expect(button('Switch on')!.disabled).toBe(true);
    expect(box.textContent).toContain('No calls yet');
  });

  it('marks a test double as simulated and allows switching on only after a passed test', async () => {
    overview.mockResolvedValue(base({
      adapters: [{ code: 'fake-test-double', displayName: 'Fake provider (test double)', models: ['fake-model-a'], isTestDouble: true, allowedByServer: true }],
      settings: { ...base().settings, adapterCode: 'fake-test-double', model: 'fake-model-a', credentialReference: 'env:P23_FAKE', monthlyCallLimit: 5, monthlyCostLimit: 100, connectionTestPassed: true },
      callsThisMonth: 1, estimatedCostThisMonth: 10,
      recentUsage: [{ occurredAt: '2026-12-22T07:00:00Z', kind: 'Extract', outcome: 'Succeeded', adapterCode: 'fake-test-double', model: 'fake-model-a', durationMs: 12,
        inputUnits: 1, outputUnits: 120, estimatedCost: 10, isTestDouble: true }],
    }));
    setEnabled.mockResolvedValue({});
    await render();
    expect(box.querySelector('select[aria-label="Adapter"]')?.textContent).toContain('TEST DOUBLE (simulated)');
    expect(box.querySelector('[data-testid="provider-usage"]')?.textContent).toContain('(test double)');
    expect(box.querySelector('[data-testid="provider-month"]')?.textContent).toContain('1 call(s)');
    expect(button('Switch on')!.disabled).toBe(false);
    await act(async () => { button('Switch on')!.click(); });
    expect(setEnabled).toHaveBeenCalledWith(true);
  });
});
