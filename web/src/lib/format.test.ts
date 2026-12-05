import { formatDateTime, formatDuration, formatTime } from './format';

describe('format', () => {
  it('shows times in Zurich time whatever the offset in the string', () => {
    expect(formatTime('2026-12-04T08:00:00+01:00')).toBe('08:00:00');
    expect(formatTime('2026-12-04T07:00:00Z')).toBe('08:00:00');
    expect(formatTime('2026-07-01T09:30:00+02:00')).toBe('09:30:00'); // summer time
  });

  it('includes weekday and date', () => {
    expect(formatDateTime('2026-12-04T08:00:00+01:00')).toBe('Fri 04.12.2026, 08:00:00');
    expect(formatDateTime(null)).toBe('—');
  });

  it('formats durations as hh:mm:ss, exact to the second', () => {
    expect(formatDuration(null)).toBe('—');
    expect(formatDuration(0)).toBe('00:00:00');
    expect(formatDuration(111)).toBe('00:01:51');
    expect(formatDuration(9 * 3600)).toBe('09:00:00');
    expect(formatDuration(8.5 * 3600 + 7)).toBe('08:30:07');
    expect(formatDuration(26 * 3600 + 5 * 60 + 9)).toBe('26:05:09'); // totals can exceed a day
    expect(formatDuration(126 * 3600)).toBe('126:00:00'); // and 99 hours
  });
});
