import { useEffect, useState } from 'react';
import { api } from '../api/client';
import { errorMessage } from '../api/messages';
import type { AdminShift, Employee } from '../api/types';
import { DateRange } from '../components/DateRange';
import { ShiftTable } from '../components/ShiftTable';
import { weekOf, zurichToday } from '../lib/dates';

export function AdminShiftsPage() {
  const [employees, setEmployees] = useState<Employee[]>([]);
  const [employeeId, setEmployeeId] = useState('');
  const [range, setRange] = useState(() => weekOf(zurichToday()));
  const [shifts, setShifts] = useState<AdminShift[]>([]);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    api.employees(true).then(setEmployees, (e: unknown) => setError(errorMessage(e)));
  }, []);

  useEffect(() => {
    let current = true;
    api.adminShifts(range.from, range.to, employeeId || undefined).then(
      (items) => {
        if (current) {
          setShifts(items);
          setError(null);
        }
      },
      (e: unknown) => current && setError(errorMessage(e)),
    );
    return () => {
      current = false;
    };
  }, [range, employeeId]);

  return (
    <>
      {error && <p className="notice error" role="alert">{error}</p>}
      <section className="card">
        <div className="toolbar">
          <h2>Shifts</h2>
          <label>
            Employee{' '}
            <select value={employeeId} onChange={(e) => setEmployeeId(e.target.value)}>
              <option value="">All employees</option>
              {employees.map((e) => (
                <option key={e.id} value={e.id}>{e.displayName}{e.isActive ? '' : ' (inactive)'}</option>
              ))}
            </select>
          </label>
          <DateRange from={range.from} to={range.to} onChange={setRange} />
        </div>
        <ShiftTable shifts={shifts} showEmployee />
        <p className="muted">Rows highlighted in amber are still open after the overdue limit: a likely forgotten clock-out.</p>
      </section>
    </>
  );
}
