// W6-2: the owner's dashboard warns when no backup is recorded, the last one is overdue or the last attempt failed.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import BackupWarning, { backupWarnings } from './BackupWarning';
import type { BackupStatus } from '../../types/adminOps';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
const backup = vi.fn();
vi.mock('../../services/adminOps/adminOpsService', () => ({ adminOpsService: { backup: () => backup() } }));

const status = (over: Partial<BackupStatus>): BackupStatus => ({
  state: 'OnSchedule', frequency: 'daily', retentionDays: 30, lastSucceededAt: '2026-12-24T16:00:00Z', lastSucceededSha256: 'a'.repeat(64),
  lastFailedAt: null, failedSinceLastSuccess: false, restore: 'Verified', lastRestoreTestAt: '2026-12-24T16:10:00Z', messages: [], ...over,
} as BackupStatus);

let box: HTMLDivElement; let root: Root;
beforeEach(() => { box = document.createElement('div'); root = createRoot(box); backup.mockReset(); });
afterEach(() => act(() => root.unmount()));
const render = async () => {
  await act(async () => { root.render(<MemoryRouter><BackupWarning /></MemoryRouter>); });
  await act(async () => { await new Promise((r) => setTimeout(r, 0)); });
};

describe('BackupWarning (W6-2)', () => {
  it('names each problem and is silent when backups are on schedule or no policy is set', () => {
    expect(backupWarnings(status({ state: 'NoEvidence' }))).toEqual(['No backup has been recorded yet.']);
    expect(backupWarnings(status({ state: 'Overdue', failedSinceLastSuccess: true }))).toEqual([
      'The last recorded backup is older than the approved daily policy allows.', 'The most recent backup attempt failed.']);
    expect(backupWarnings(status({}))).toEqual([]);
    expect(backupWarnings(status({ state: 'NoPolicy' }))).toEqual([]);
  });

  it('shows the warning with a link to the backup page', async () => {
    backup.mockResolvedValue({ status: status({ state: 'Overdue' }), records: [] });
    await render();
    expect(box.querySelector('[data-testid="backup-warning"]')?.textContent).toContain('older than the approved daily policy');
    expect(box.querySelector('a')?.getAttribute('href')).toBe('/admin/backup');
  });

  it('shows nothing when the status cannot be read', async () => {
    backup.mockRejectedValue(new Error('403'));
    await render();
    expect(box.querySelector('[data-testid="backup-warning"]')).toBeNull();
  });
});
