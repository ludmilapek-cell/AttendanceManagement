import { render, screen } from '@testing-library/react';
import type { Shift } from '../api/types';
import { ShiftTable } from './ShiftTable';

const closed: Shift = {
  id: 's1', clockInAt: '2026-11-20T06:00:00+01:00', clockInSource: 'timeapi.io',
  clockOutAt: '2026-11-20T14:00:00+01:00', clockOutSource: 'timeapi.io', durationSeconds: 8 * 3600,
  isOpen: false, isOverdue: false, needsReview: false,
};

describe('ShiftTable', () => {
  it('flags a closed shift that needs review', () => {
    render(<ShiftTable shifts={[{ ...closed, durationSeconds: 48 * 3600, needsReview: true }]} />);

    const badge = screen.getByText('Check');
    expect(badge).toHaveAttribute('title', expect.stringContaining('forgotten clock-out'));
    expect(badge.closest('tr')).toHaveClass('overdue');
  });

  it('shows no flag for a normal shift', () => {
    render(<ShiftTable shifts={[closed]} />);

    expect(screen.queryByText('Check')).not.toBeInTheDocument();
    expect(screen.getAllByText('08:00:00')).toHaveLength(2); // the row and the total
  });
});
