import type { AdminShift, Shift } from '../api/types';
import { formatDateTime, formatDuration } from '../lib/format';

interface Props {
  shifts: (Shift | AdminShift)[];
  showEmployee?: boolean;
}

export function ShiftTable({ shifts, showEmployee = false }: Props) {
  if (shifts.length === 0) {
    return <p className="muted">No shifts in this period.</p>;
  }

  const total = shifts.reduce((sum, s) => sum + (s.durationSeconds ?? 0), 0);
  return (
    <table>
      <thead>
        <tr>
          {showEmployee && <th>Employee</th>}
          <th>Clock in</th>
          <th>Clock out</th>
          <th className="num">Duration (hh:mm:ss)</th>
        </tr>
      </thead>
      <tbody>
        {shifts.map((s) => (
          <tr key={s.id} className={s.isOverdue || s.needsReview ? 'overdue' : undefined}>
            {showEmployee && <td>{'employeeName' in s ? s.employeeName : ''}</td>}
            <td>{formatDateTime(s.clockInAt)}</td>
            <td>
              {s.isOpen ? (
                <span className={s.isOverdue ? 'badge warn' : 'badge'}>{s.isOverdue ? 'Open (overdue)' : 'Open'}</span>
              ) : (
                formatDateTime(s.clockOutAt)
              )}
            </td>
            <td className="num">
              {formatDuration(s.durationSeconds)}
              {s.needsReview && (
                <span className="badge warn" title="Unusually long shift, probably a forgotten clock-out. Check before payroll.">
                  Check
                </span>
              )}
            </td>
          </tr>
        ))}
      </tbody>
      <tfoot>
        <tr>
          <td colSpan={showEmployee ? 3 : 2}>Total of closed shifts</td>
          <td className="num">{formatDuration(total)}</td>
        </tr>
      </tfoot>
    </table>
  );
}
