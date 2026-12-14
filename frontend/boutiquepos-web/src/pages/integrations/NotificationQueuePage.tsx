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
    <div style={{ padding: '24px' }}>
      <h1 style={{ fontSize: '22px', fontWeight: 600, marginBottom: '4px', color: 'var(--rs-neutral-900)' }}>Notification Queue</h1>
      <p style={{ color: 'var(--rs-neutral-600)', marginBottom: '16px' }}>
        WhatsApp notification hooks — foundation phase. Entries show what would be sent;
        live delivery is a future-phase enhancement.
      </p>

      {loading && <p style={{ color: 'var(--rs-neutral-600)' }}>Loading...</p>}

      {!loading && items.length === 0 && <p style={{ color: 'var(--rs-neutral-600)' }}>No queued notifications yet.</p>}

      {items.length > 0 && (
        <table style={{ width: '100%', borderCollapse: 'collapse' }}>
          <thead>
            <tr style={{ textAlign: 'left', borderBottom: '1px solid var(--rs-neutral-300)', background: 'var(--rs-neutral-100)' }}>
              <th style={{ padding: '10px 12px', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>Channel</th>
              <th style={{ padding: '10px 12px', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>Trigger</th>
              <th style={{ padding: '10px 12px', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>Recipient</th>
              <th style={{ padding: '10px 12px', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>Status</th>
              <th style={{ padding: '10px 12px', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>Attempts</th>
              <th style={{ padding: '10px 12px', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>Created</th>
            </tr>
          </thead>
          <tbody>
            {items.map((n) => {
              const style = STATUS_STYLE[n.status] ?? { bg: 'var(--rs-neutral-100)', color: 'var(--rs-neutral-600)' };
              return (
                <tr key={n.notificationQueueId} style={{ borderBottom: '1px solid var(--rs-neutral-300)' }}>
                  <td style={{ padding: '10px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>{n.channel}</td>
                  <td style={{ padding: '10px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>{n.triggerType}</td>
                  <td style={{ padding: '10px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>{n.recipientPhone}</td>
                  <td style={{ padding: '10px 12px' }}>
                    <span style={{ fontSize: '12px', fontWeight: 500, padding: '2px 10px', borderRadius: '12px', background: style.bg, color: style.color }}>
                      {n.status}
                    </span>
                  </td>
                  <td style={{ padding: '10px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>{n.attemptCount}</td>
                  <td style={{ padding: '10px 12px', fontSize: '13px', color: 'var(--rs-neutral-600)' }}>{new Date(n.createdAt).toLocaleString()}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}
    </div>
  );
}