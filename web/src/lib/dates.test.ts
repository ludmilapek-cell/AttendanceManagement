import { addDays, weekOf, zurichToday } from './dates';

describe('dates', () => {
  it('takes today in Zurich, not in the browser zone', () => {
    // 23:30 UTC on 31 Dec is already 1 Jan in Zurich.
    expect(zurichToday(new Date('2026-12-31T23:30:00Z'))).toBe('2027-01-01');
  });

  it('adds days across months and years', () => {
    expect(addDays('2026-12-31', 1)).toBe('2027-01-01');
    expect(addDays('2026-03-01', -1)).toBe('2026-02-28');
  });

  it('returns Monday to Sunday', () => {
    expect(weekOf('2026-12-04')).toEqual({ from: '2026-11-30', to: '2026-12-06' }); // a Friday
    expect(weekOf('2026-11-30')).toEqual({ from: '2026-11-30', to: '2026-12-06' }); // Monday
    expect(weekOf('2026-12-06')).toEqual({ from: '2026-11-30', to: '2026-12-06' }); // Sunday
  });
});
