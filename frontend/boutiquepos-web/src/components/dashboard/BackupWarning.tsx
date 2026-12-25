// W6-2 (W6-02; NR-22): a warning on the owner's dashboard when the recorded backups need attention - none recorded,
// the last one older than the approved policy allows, or the last attempt failed. It reads the same recorded evidence
// as Administration > Backup & diagnostics (owner only on the server); it says nothing when all is well, and nothing
// when the status cannot be read (the backup page shows that error).
import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { adminOpsService } from '../../services/adminOps/adminOpsService';
import type { BackupStatus } from '../../types/adminOps';

export function backupWarnings(s: BackupStatus): string[] {
  const out: string[] = [];
  if (s.state === 'NoEvidence') out.push('No backup has been recorded yet.');
  if (s.state === 'Overdue') out.push(`The last recorded backup is older than the approved ${s.frequency} policy allows.`);
  if (s.failedSinceLastSuccess) out.push('The most recent backup attempt failed.');
  return out;
}

export default function BackupWarning() {
  const [warnings, setWarnings] = useState<string[]>([]);
  useEffect(() => {
    let live = true;
    adminOpsService.backup()
      .then((o) => { if (live) setWarnings(backupWarnings(o.status)); })
      .catch(() => { /* the backup page shows the error */ });
    return () => { live = false; };
  }, []);
  if (warnings.length === 0) return null;
  return (
    <div role="alert" data-testid="backup-warning" style={{
      border: '1px solid var(--rs-warning, #b45309)', background: 'var(--rs-warning-bg, #fff7ed)', color: 'var(--rs-neutral-900)',
      borderRadius: 'var(--rs-radius)', padding: '10px 12px', marginBottom: 16, fontSize: 13,
    }}>
      <strong>Backup needs attention.</strong> {warnings.join(' ')}{' '}
      <Link to="/admin/backup">Open Backup &amp; diagnostics</Link>
    </div>
  );
}
