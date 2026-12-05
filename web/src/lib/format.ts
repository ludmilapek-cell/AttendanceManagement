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

/**
 * Formats a duration as `hh:mm:ss`, exact to the second (e.g. `08:30:00`, `00:01:51`, `126:05:09`).
 * The server computes durations from instants (DST-safe); this only formats them.
 */
export function formatDuration(seconds: number | null): string {
  if (seconds === null) return '—';
  const total = Math.max(0, Math.floor(seconds));
  const h = Math.floor(total / 3600);
  const m = Math.floor((total % 3600) / 60);
  const s = total % 60;
  return `${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}`;
}
