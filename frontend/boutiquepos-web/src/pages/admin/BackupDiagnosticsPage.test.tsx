// W5 slice 6 (W5-07): backup status from recorded evidence, recording a restore test of a recorded backup, the
// diagnostic download, and no page for anyone but the owner.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import BackupDiagnosticsPage, { receiptFields, withKind } from './BackupDiagnosticsPage';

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
    expect(svc.record.mock.calls[0][0]).toMatchObject({ kind: 'RestoreTest', outcome: 'Succeeded', restoredSha256: sha, method: 'Restore script (psql)' });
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

  it('fills the backup form from the script receipt and refuses a file that is not one (W6-2)', async () => {
    const receipt = JSON.stringify({ file: 'boutiquepos_backup_20261224_210000.sql', database: 'boutiquepos_c1', ranAtUtc: '2026-12-24 15:30', sizeBytes: 23622440, sha256: 'B'.repeat(64), copiedTo: 'E:\\Backups', copyVerified: true });
    const f = receiptFields(receipt)!;
    expect(f.sha256).toBe('b'.repeat(64));
    expect(f.sizeBytes).toBe('23622440');
    expect(f.method).toBe('Backup script (pg_dump) + checked second copy');
    expect(f.notes).toBe('Receipt boutiquepos_backup_20261224_210000.sql');
    expect(new Date(f.ranAt).toISOString()).toBe('2026-12-24T15:30:00.000Z');
    expect(JSON.stringify(f)).not.toContain('Backups');   // the copy path is not stored
    expect(receiptFields('not json')).toBeNull();
    expect(receiptFields(JSON.stringify({ sha256: 'x', ranAtUtc: '2026-12-24 15:30' }))).toBeNull();

    svc.backup.mockResolvedValue(overview());
    await act(async () => { root.render(<MemoryRouter><BackupDiagnosticsPage /></MemoryRouter>); });
    await flush();
    const input = box.querySelector('input[aria-label="Fill from receipt"]') as HTMLInputElement;
    Object.defineProperty(input, 'files', { value: [{ name: 'r.json', text: async () => receipt }] });
    await act(async () => { input.dispatchEvent(new Event('change', { bubbles: true })); });
    await flush();
    expect((box.querySelector('input[aria-label="SHA-256"]') as HTMLInputElement).value).toBe('b'.repeat(64));
    expect((box.querySelector('input[aria-label="Size (bytes)"]') as HTMLInputElement).value).toBe('23622440');
    expect(box.textContent).toContain('Filled from the receipt');
  });

  it('the How text follows What while it is a default text, and a typed text is kept (W6-5)', () => {
    const base = { kind: 'Backup', method: 'Backup script (pg_dump)' };
    expect(withKind(base, 'RestoreTest').method).toBe('Restore script (psql)');
    expect(withKind({ kind: 'RestoreTest', method: 'Restore script (psql)' }, 'Backup').method).toBe('Backup script (pg_dump)');
    expect(withKind({ kind: 'Backup', method: 'Manual copy to USB' }, 'RestoreTest').method).toBe('Manual copy to USB');
    expect(withKind({ kind: 'Backup', method: '' }, 'RestoreTest').method).toBe('Restore script (psql)');
  });
});
