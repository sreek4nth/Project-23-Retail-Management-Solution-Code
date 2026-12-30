// src/pages/integrations/NotificationQueuePage.tsx
// Phase 10 — WhatsApp notification queue (foundation phase, no live delivery yet).
// Phase 10 UI/UX: colors switched to design tokens, status shown as a badge.
// Logic unchanged.

import { useEffect, useState } from 'react';
import { notificationService } from '../../services/integrations/notificationService';
import type { NotificationQueueItem } from '../../types/integrations';

const STATUS_STYLE: Record<string, { bg: string; color: string }> = {
  Sent:    { bg: 'var(--rs-success-bg)', color: 'var(--rs-success)' },
  Pending: { bg: 'var(--rs-warning-bg)', color: 'var(--rs-warning)' },
  Failed:  { bg: 'var(--rs-danger-bg)',  color: 'var(--rs-danger)' },
};

export default function NotificationQueuePage() {
  const [items, setItems] = useState<NotificationQueueItem[]>([]);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    notificationService.getQueue().then((data) => {
      setItems(data);
      setLoading(false);
    });
  }, []);

  return (
    <div className="ui-page rms-legacy">
      <h1 className="ui-title">Notification Queue</h1>
      <p className="ui-sub">
        WhatsApp notification hooks — foundation phase. Entries show what would be sent;
        live delivery is a future-phase enhancement.
      </p>

      {loading && <p style={{ color: 'var(--rs-neutral-600)' }}>Loading...</p>}

      {!loading && items.length === 0 && <p style={{ color: 'var(--rs-neutral-600)' }}>No queued notifications yet.</p>}

      {items.length > 0 && (
        <table className="ui-table">
          <thead>
            <tr style={{ textAlign: 'left', borderBottom: '1px solid var(--rs-neutral-300)', background: 'var(--rs-neutral-100)' }}>
              <th>Channel</th>
              <th>Trigger</th>
              <th>Recipient</th>
              <th>Status</th>
              <th>Attempts</th>
              <th>Created</th>
            </tr>
          </thead>
          <tbody>
            {items.map((n) => {
              const style = STATUS_STYLE[n.status] ?? { bg: 'var(--rs-neutral-100)', color: 'var(--rs-neutral-600)' };
              return (
                <tr key={n.notificationQueueId}>
                  <td>{n.channel}</td>
                  <td>{n.triggerType}</td>
                  <td>{n.recipientPhone}</td>
                  <td>
                    <span style={{ fontSize: '12px', fontWeight: 500, padding: '2px 10px', borderRadius: '12px', background: style.bg, color: style.color }}>
                      {n.status}
                    </span>
                  </td>
                  <td>{n.attemptCount}</td>
                  <td>{new Date(n.createdAt).toLocaleString()}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}
    </div>
  );
}