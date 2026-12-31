import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { monitoringService } from '../../services/integrations/monitoringService';
import type { IntegrationSyncLogItem, IntegrationErrorLogItem } from '../../types/integrations';

export default function SyncLogsPage() {
  const [logs, setLogs] = useState<IntegrationSyncLogItem[]>([]);
  const [errors, setErrors] = useState<IntegrationErrorLogItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [retrying, setRetrying] = useState<string | null>(null);

  useEffect(() => {
    load();
  }, []);

  const load = async () => {
    setLoading(true);
    const [logData, errorData] = await Promise.all([
      monitoringService.getSyncLogs(),
      monitoringService.getErrorLogs({ includeResolved: false }),
    ]);
    setLogs(logData);
    setErrors(errorData);
    setLoading(false);
  };

  const handleRetry = async (errorLogId: string) => {
    setRetrying(errorLogId);
    try {
      await monitoringService.retryError(errorLogId);
      await load();
    } finally {
      setRetrying(null);
    }
  };

  const statusColor = (status: string) =>
    status === 'Success' ? 'var(--rs-success)' : status === 'PartialSuccess' ? 'var(--rs-warning)' : 'var(--rs-danger)';

  // Short-value columns stay on one line; Message/Summary are free text and
  // are allowed to wrap normally (no nowrap applied to those two).
  const nowrapCell: React.CSSProperties = { padding: '8px', whiteSpace: 'nowrap' };

  return (
    <div className="ui-page rms-legacy">
      {/* NEW — back link, matching the pattern used on Inventory pages */}
      <Link
        to="/dashboard"
        style={{ fontSize: '13px', color: 'var(--rs-primary)', textDecoration: 'none', display: 'inline-block', marginBottom: '16px' }}
      >
        ← Back to dashboard
      </Link>

      <h1 className="ui-title">
        Integration Monitoring
      </h1>

      {loading && <p>Loading...</p>}

      {!loading && (
        <>
          <h3 style={{ fontSize: '15px', fontWeight: 600, marginBottom: '8px', color: 'var(--rs-neutral-900)' }}>
            Unresolved Errors ({errors.length})
          </h3>
          {errors.length === 0 && (
            <p style={{ color: 'var(--rs-neutral-600)', marginBottom: '20px' }}>No unresolved errors.</p>
          )}
          {errors.length > 0 && (
            <div style={{ overflowX: 'auto', marginBottom: '24px' }}>
              <table className="ui-table" style={{ minWidth: '620px' }}>
                <thead>
                  <tr style={{ textAlign: 'left', borderBottom: '1px solid var(--rs-neutral-300)' }}>
                    <th>Provider</th>
                    <th>Code</th>
                    <th>Message</th>
                    <th>Retries</th>
                    <th></th>
                  </tr>
                </thead>
                <tbody>
                  {errors.map((e) => (
                    <tr key={e.integrationErrorLogId}>
                      <td style={nowrapCell}>{e.providerDisplayName}</td>
                      <td style={nowrapCell}>{e.errorCode}</td>
                      <td style={{ minWidth: '220px' }}>{e.errorMessage}</td>
                      <td style={nowrapCell}>{e.retryCount}</td>
                      <td style={nowrapCell}>
                        {e.isRetryable && (
                          <button
                            onClick={() => handleRetry(e.integrationErrorLogId)}
                            disabled={retrying === e.integrationErrorLogId}
                            style={{
                              fontSize: '12px',
                              color: 'var(--rs-primary)',
                              background: 'none',
                              border: '1px solid var(--rs-primary)',
                              borderRadius: 'var(--rs-radius)',
                              padding: '4px 10px',
                              whiteSpace: 'nowrap',
                            }}
                          >
                            {retrying === e.integrationErrorLogId ? 'Retrying...' : 'Retry'}
                          </button>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}

          <h3 style={{ fontSize: '15px', fontWeight: 600, marginBottom: '8px', color: 'var(--rs-neutral-900)' }}>
            Sync History
          </h3>
          <div style={{ overflowX: 'auto' }}>
            <table className="ui-table" style={{ minWidth: '760px' }}>
              <thead>
                <tr style={{ textAlign: 'left', borderBottom: '1px solid var(--rs-neutral-300)' }}>
                  <th>Provider</th>
                  <th>Type</th>
                  <th>Status</th>
                  <th>Started</th>
                  <th>Processed</th>
                  <th>Failed</th>
                  <th>Summary</th>
                </tr>
              </thead>
              <tbody>
                {logs.map((l) => (
                  <tr key={l.integrationSyncLogId}>
                    <td style={nowrapCell}>{l.providerDisplayName}</td>
                    <td style={nowrapCell}>{l.syncType}</td>
                    <td style={{ ...nowrapCell, color: statusColor(l.status) }}>{l.status}</td>
                    <td style={nowrapCell}>{new Date(l.startedAt).toLocaleString()}</td>
                    <td style={nowrapCell}>{l.itemsProcessed}</td>
                    <td style={nowrapCell}>{l.itemsFailed}</td>
                    <td style={{ minWidth: '220px' }}>{l.summary}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </>
      )}
    </div>
  );
}