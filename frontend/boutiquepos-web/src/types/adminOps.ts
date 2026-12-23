// W5 slice 6 (W5-07): backup evidence and status, matching /api/admin/backup.
export interface BackupRecordItem {
  recordId: string;
  kind: 'Backup' | 'RestoreTest';
  outcome: 'Succeeded' | 'Failed';
  ranAt: string;
  method: string;
  sizeBytes: number | null;
  sha256: string | null;
  restoredSha256: string | null;
  notes: string | null;
  recordedBy: string;
  recordedAt: string;
}

export interface BackupStatus {
  state: 'NoEvidence' | 'NoPolicy' | 'OnSchedule' | 'Overdue';
  frequency: 'not_set' | 'daily' | 'weekly';
  retentionDays: number;
  lastSucceededAt: string | null;
  lastSucceededSha256: string | null;
  lastFailedAt: string | null;
  failedSinceLastSuccess: boolean;
  restore: 'Verified' | 'OlderOnly' | 'None';
  lastRestoreTestAt: string | null;
  messages: string[];
}

export interface BackupOverview {
  status: BackupStatus;
  records: BackupRecordItem[];
}

export interface RecordBackupInput {
  kind: 'Backup' | 'RestoreTest';
  outcome: 'Succeeded' | 'Failed';
  ranAt: string;          // ISO, UTC
  method: string;
  sizeBytes?: number;
  sha256?: string;
  restoredSha256?: string;
  notes?: string;
}
