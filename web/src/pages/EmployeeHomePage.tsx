import { useCallback, useEffect, useState } from 'react';
import { api } from '../api/client';
import { errorMessage } from '../api/messages';
import type { AttendanceStatus, Shift } from '../api/types';
import { DateRange } from '../components/DateRange';
import { PunchPanel } from '../components/PunchPanel';
import { ShiftTable } from '../components/ShiftTable';
import { weekOf, zurichToday } from '../lib/dates';

export function EmployeeHomePage() {
  const [status, setStatus] = useState<AttendanceStatus | null>(null);
  const [shifts, setShifts] = useState<Shift[]>([]);
  const [range, setRange] = useState(() => weekOf(zurichToday()));
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(() => Promise.all([api.status(), api.myShifts(range.from, range.to)]), [range]);

  const show = useCallback(([s, list]: [AttendanceStatus, Shift[]]) => {
    setStatus(s);
    setShifts(list);
    setError(null);
  }, []);

  /** Awaited by the punch button, so it re-enables only once the real state is on screen. */
  const reload = useCallback(async () => {
    try {
      show(await load());
    } catch (e) {
      setError(errorMessage(e));
    }
  }, [load, show]);

  useEffect(() => {
    let current = true;
    load().then(
      (data) => current && show(data),
      (e: unknown) => current && setError(errorMessage(e)),
    );
    return () => {
      current = false;
    };
  }, [load, show]);

  return (
    <>
      {error && <p className="notice error" role="alert">{error}</p>}
      {status ? <PunchPanel status={status} onChanged={reload} /> : !error && <p className="muted">Loading…</p>}
      <section className="card">
        <div className="toolbar">
          <h2>My shifts</h2>
          <DateRange from={range.from} to={range.to} onChange={setRange} />
        </div>
        <ShiftTable shifts={shifts} />
      </section>
    </>
  );
}
