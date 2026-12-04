import { useState } from 'react';
import { ApiError, NetworkError, api } from '../api/client';
import { errorMessage } from '../api/messages';
import type { AttendanceStatus } from '../api/types';
import { formatDateTime, formatDuration, formatTime } from '../lib/format';

interface Props {
  status: AttendanceStatus;
  /** Reloads the status and shift list from the server. */
  onChanged: () => Promise<void>;
}

type Notice = { kind: 'success' | 'info' | 'error'; text: string };

/**
 * The clock-in / clock-out button. It sends no time: the server takes it from the external Zurich time API.
 * It never retries on its own (design D6): after any failure it reloads the real state and the employee decides.
 */
export function PunchPanel({ status, onChanged }: Props) {
  const [pending, setPending] = useState(false);
  const [notice, setNotice] = useState<Notice | null>(null);
  const clockedIn = status.state === 'clockedIn';

  async function punch() {
    setPending(true);
    setNotice(null);
    try {
      if (clockedIn) {
        const shift = await api.clockOut();
        setNotice({
          kind: 'success',
          text: `Clocked out at ${formatTime(shift.clockOutAt!)}. Shift duration: ${formatDuration(shift.durationSeconds)}.`,
        });
      } else {
        const shift = await api.clockIn();
        setNotice({ kind: 'success', text: `Clocked in at ${formatTime(shift.clockInAt)} (official Zurich time).` });
      }
    } catch (error) {
      setNotice(describeFailure(error));
    } finally {
      try {
        await onChanged();
      } finally {
        setPending(false);
      }
    }
  }

  const open = status.openShift;
  return (
    <section className="card punch">
      <p className="state">
        {open ? (
          <>
            <strong>Clocked in</strong> since {formatDateTime(open.clockInAt)}
          </>
        ) : (
          <strong>Clocked out</strong>
        )}
      </p>
      {open?.isOverdue && (
        <p className="notice info">
          This shift has been open for a long time. If you forgot to clock out, clock out now and tell your administrator.
        </p>
      )}
      <button type="button" className={clockedIn ? 'big out' : 'big in'} onClick={punch} disabled={pending}>
        {pending ? 'Getting official time…' : clockedIn ? 'Clock out' : 'Clock in'}
      </button>
      {notice && (
        <p className={`notice ${notice.kind}`} role={notice.kind === 'error' ? 'alert' : 'status'}>
          {notice.text}
        </p>
      )}
    </section>
  );
}

function describeFailure(error: unknown): Notice {
  if (error instanceof NetworkError) {
    return {
      kind: 'error',
      text: 'The server could not be reached, so it is unknown whether your punch was recorded. ' +
        'Your current status has been reloaded: check it before trying again.',
    };
  }

  if (error instanceof ApiError && error.status === 409) {
    // Reconciliation: another device or tab already changed the state. Show what the server has.
    const shift = error.problem.openShift ?? error.problem.lastShift;
    if (error.code === 'already_clocked_in' && shift) {
      return { kind: 'info', text: `You were already clocked in since ${formatDateTime(shift.clockInAt)}.` };
    }
    if (error.code === 'not_clocked_in' && shift?.clockOutAt) {
      return { kind: 'info', text: `You are not clocked in. Your last shift ended ${formatDateTime(shift.clockOutAt)}.` };
    }
  }

  return { kind: 'error', text: errorMessage(error) };
}
