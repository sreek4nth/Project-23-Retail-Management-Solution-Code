// W5 slice 6 (W5-07): backup evidence (owner) and the redacted diagnostic file.
import apiClient from '../../api/apiClient';
import type { BackupOverview, RecordBackupInput } from '../../types/adminOps';

export const adminOpsService = {
  backup: async (): Promise<BackupOverview> => (await apiClient.get<BackupOverview>('/admin/backup')).data,
  record: async (input: RecordBackupInput): Promise<BackupOverview> =>
    (await apiClient.post<BackupOverview>('/admin/backup/records', input)).data,
  /** Downloads the redacted diagnostic file; the server refuses (403) anyone but the owner and records the refusal. */
  downloadDiagnostics: async (): Promise<void> => {
    const res = await apiClient.get('/admin/diagnostics', { responseType: 'blob' });
    const url = URL.createObjectURL(res.data as Blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `diagnostics-${new Date().toISOString().slice(0, 19).replace(/[:T]/g, '-')}.json`;
    document.body.appendChild(a);
    a.click();
    a.remove();
    URL.revokeObjectURL(url);
  },
};
