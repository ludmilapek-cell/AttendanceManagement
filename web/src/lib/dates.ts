/**
 * Calendar helpers for the date-range filters (Zurich-local `yyyy-MM-dd` dates).
 *
 * `zurichToday` reads the browser clock. It only picks the default week shown in the filters and never
 * reaches the server as a punch time: punch times come exclusively from the external time API.
 */

export function zurichToday(now: Date = new Date()): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Zurich' }).format(now); // en-CA formats as yyyy-MM-dd
}

export function addDays(date: string, days: number): string {
  const d = new Date(`${date}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + days);
  return d.toISOString().slice(0, 10);
}

/** Monday to Sunday of the week containing `date`. */
export function weekOf(date: string): { from: string; to: string } {
  const dayOfWeek = new Date(`${date}T00:00:00Z`).getUTCDay(); // 0 = Sunday
  const from = addDays(date, -((dayOfWeek + 6) % 7));
  return { from, to: addDays(from, 6) };
}
