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

  it('formats durations in hours and minutes', () => {
    expect(formatDuration(null)).toBe('—');
    expect(formatDuration(0)).toBe('0 min');
    expect(formatDuration(59 * 60 + 59)).toBe('59 min');
    expect(formatDuration(9 * 3600)).toBe('9 h 00 min');
    expect(formatDuration(8.5 * 3600)).toBe('8 h 30 min');
  });
});
