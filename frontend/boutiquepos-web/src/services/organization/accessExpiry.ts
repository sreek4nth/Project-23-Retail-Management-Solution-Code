// The owner picks a date. Access works until the end of that day (local time).
// The API needs an exact UTC time. Empty date = no expiry.
export function toExpiryTime(date: string): string | null {
  return date ? new Date(`${date}T23:59:59`).toISOString() : null;
}

export function isPastDate(date: string, now = new Date()): boolean {
  return date !== '' && new Date(`${date}T23:59:59`) <= now;
}