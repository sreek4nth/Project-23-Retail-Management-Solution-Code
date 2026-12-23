// W5 slice 6 (W5-07): backup status from recorded evidence, recording a restore test of a recorded backup, the
// diagnostic download, and no page for anyone but the owner.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import BackupDiagnosticsPage from './BackupDiagnosticsPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let role = 'BoutiqueOwner';
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ user: { role } }) }));
const svc = { backup: vi.fn(), record: vi.fn(), downloadDiagnostics: vi.fn() };
vi.mock('../../services/adminOps/adminOpsService', () => ({
  adminOpsService: {
    backup: () => svc.backup(), record: (i: unknown) => svc.record(i), downloadDiagnostics: () => svc.downloadDiagnostics(),
  },
}));

const sha = 'a'.repeat(64);
const overview = (over: Record<string, unknown> = {}, records: unknown[] = []) => ({
  status: {
    state: 'NoPolicy', frequency: 'not_set', retentionDays: 0, lastSucceededAt: '2026-12-23T05:00:00Z', lastSucceededSha256: sha,
    lastFailedAt: null, failedSinceLastSuccess: false, restore: 'None', lastRestoreTestAt: null,
    messages: ['No restore has been tested and recorded, so recovery is not verified.'], ...over,
  },
  records,
});
const backupRow = { recordId: 'r1', kind: 'Backup', outcome: 'Succeeded', ranAt: '2026-12-23T05:00:00Z', method: 'Backup script (pg_dump)', sizeBytes: 123456, sha256: sha, restoredSha256: null, notes: null, recordedBy: 'Demo Owner', recordedAt: '2026-12-23T05:05:00Z' };

let box: HTMLDivElement; let root: Root;
beforeEach(() => { box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); Object.values(svc).forEach((f) => f.mockReset()); role = 'BoutiqueOwner'; });
afterEach(() => { act(() => root.unmount()); box.remove(); });
const flush = async () => { await act(async () => { await new Promise((r) => setTimeout(r, 0)); }); };
const setSelect = (label: string, v: string) => {
  const el = box.querySelector(`select[aria-label="${label}"]`) as HTMLSelectElement;
  Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')!.set!.call(el, v);
  el.dispatchEvent(new Event('change', { bubbles: true }));
};
const button = (text: string) => Array.from(box.querySelectorAll('button')).find((b) => b.textContent === text) as HTMLButtonElement;

describe('Backup & diagnostics (W5 slice 6)', () => {
  it('shows the status from the records and says recovery is not verified without a restore test', async () => {
    svc.backup.mockResolvedValue(overview({}, [backupRow]));
    await act(async () => { root.render(<MemoryRouter><BackupDiagnosticsPage /></MemoryRouter>); });
    await flush();
    expect(box.querySelector('[data-testid="backup-state"]')!.textContent).toContain('no approved policy');
    expect(box.querySelector('[data-testid="restore-state"]')!.textContent).toContain('Recovery not verified');
    expect(box.textContent).toContain('does not take or check backups itself');
  });

  it('records a restore test of a recorded backup, chosen from the list', async () => {
    svc.backup.mockResolvedValue(overview({}, [backupRow]));
    svc.record.mockResolvedValue(overview({ restore: 'Verified', messages: ['A restore of the latest backup was tested and recorded as succeeded.'] }, [backupRow]));
    await act(async () => { root.render(<MemoryRouter><BackupDiagnosticsPage /></MemoryRouter>); });
    await flush();
    await act(async () => { setSelect('What', 'RestoreTest'); });
    await act(async () => { setSelect('Backup restored', sha); });
    await act(async () => { button('Record').click(); });
    await flush();
    expect(svc.record.mock.calls[0][0]).toMatchObject({ kind: 'RestoreTest', outcome: 'Succeeded', restoredSha256: sha });
    expect(svc.record.mock.calls[0][0].sha256).toBeUndefined();
    expect(box.querySelector('[data-testid="restore-state"]')!.textContent).toContain('Latest backup restore-tested');
  });

  it('downloads the diagnostic file, and shows the refusal when the server refuses', async () => {
    svc.backup.mockResolvedValue(overview());
    svc.downloadDiagnostics.mockResolvedValueOnce(undefined).mockRejectedValueOnce({ response: { status: 403, data: { error: 'Only the owner can export diagnostics.' } }, isAxiosError: true });
    await act(async () => { root.render(<MemoryRouter><BackupDiagnosticsPage /></MemoryRouter>); });
    await flush();
    await act(async () => { button('Download diagnostic file').click(); });
    await flush();
    expect(box.querySelector('[role="status"]')!.textContent).toContain('personal data and secrets removed');
    await act(async () => { button('Download diagnostic file').click(); });
    await flush();
    expect(box.querySelector('[role="alert"]')).not.toBeNull();
  });

  it('a manager gets no page and asks for nothing', async () => {
    role = 'StoreManager';
    await act(async () => { root.render(<MemoryRouter><BackupDiagnosticsPage /></MemoryRouter>); });
    expect(box.textContent).toContain('for the owner');
    expect(svc.backup).not.toHaveBeenCalled();
  });
});
