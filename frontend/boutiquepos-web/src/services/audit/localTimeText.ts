// W2 slice 7 (GAP-W1-036): audit descriptions written by the server give times as
// "2026-12-19 11:46 UTC" while the Audit Log shows local times. For display only, such times are
// shown in the viewer's local time; the stored audit text is never changed.
const UTC_TIME = /(\d{4}-\d{2}-\d{2}) (\d{2}):(\d{2}) UTC/g;

export function localTime(iso: string): string {
  return new Date(iso).toLocaleString('en-IN', { dateStyle: 'medium', timeStyle: 'short' });
}

export function localizeUtcTimes(text: string): string {
  return text.replace(UTC_TIME, (_match, day: string, hour: string, minute: string) =>
    `${localTime(`${day}T${hour}:${minute}:00Z`)} (local time)`);
}
