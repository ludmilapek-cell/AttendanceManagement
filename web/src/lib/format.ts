/** Display helpers. Times are shown in Europe/Zurich, the tenant's time zone, whatever the browser's zone is. */

const zone = 'Europe/Zurich';

const dateTime = new Intl.DateTimeFormat('de-CH', { timeZone: zone, dateStyle: 'medium', timeStyle: 'medium' });
const time = new Intl.DateTimeFormat('de-CH', { timeZone: zone, timeStyle: 'medium' });
const weekday = new Intl.DateTimeFormat('en-GB', { timeZone: zone, weekday: 'short' });

export function formatDateTime(iso: string | null): string {
  return iso ? `${weekday.format(new Date(iso))} ${dateTime.format(new Date(iso))}` : '—';
}

export function formatTime(iso: string): string {
  return time.format(new Date(iso));
}

/** The server computes durations from instants (DST-safe); this only formats them. */
export function formatDuration(seconds: number | null): string {
  if (seconds === null) return '—';
  const minutes = Math.floor(seconds / 60);
  const h = Math.floor(minutes / 60);
  const m = minutes % 60;
  return h > 0 ? `${h} h ${String(m).padStart(2, '0')} min` : `${m} min`;
}
