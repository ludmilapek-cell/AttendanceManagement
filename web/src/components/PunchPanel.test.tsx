import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { AttendanceStatus, Shift } from '../api/types';
import { json, mockFetch } from '../test/http';
import { PunchPanel } from './PunchPanel';

const clockedOut: AttendanceStatus = { state: 'clockedOut', openShift: null };
const openShift: Shift = {
  id: 's1', clockInAt: '2026-12-04T08:00:00+01:00', clockInSource: 'timeapi.io',
  clockOutAt: null, clockOutSource: null, durationSeconds: null, isOpen: true, isOverdue: false, needsReview: false,
};

afterEach(() => vi.unstubAllGlobals());

function setup(status: AttendanceStatus = clockedOut) {
  const onChanged = vi.fn(() => Promise.resolve());
  render(<PunchPanel status={status} onChanged={onChanged} />);
  return { onChanged, user: userEvent.setup() };
}

describe('PunchPanel', () => {
  it('clocks in and shows the time recorded by the server', async () => {
    const fetchMock = mockFetch(json(201, openShift));
    const { onChanged, user } = setup();

    await user.click(screen.getByRole('button', { name: 'Clock in' }));

    expect(await screen.findByRole('status')).toHaveTextContent('Clocked in at 08:00:00 (official Zurich time).');
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(onChanged).toHaveBeenCalled();
  });

  it('clocks out when clocked in', async () => {
    const fetchMock = mockFetch(json(200, {
      ...openShift, isOpen: false, clockOutAt: '2026-12-04T16:30:00+01:00', clockOutSource: 'timeapi.io', durationSeconds: 30600,
    }));
    const { user } = setup({ state: 'clockedIn', openShift });

    await user.click(screen.getByRole('button', { name: 'Clock out' }));

    expect(await screen.findByRole('status')).toHaveTextContent('Clocked out at 16:30:00. Shift duration: 08:30:00.');
    expect(fetchMock.mock.calls[0]![0]).toBe('/api/attendance/clock-out');
  });

  it('says NOT recorded on 503 and does not retry', async () => {
    const fetchMock = mockFetch(json(503, { status: 503, code: 'time_source_unavailable' }, { 'Retry-After': '5' }));
    const { onChanged, user } = setup();

    await user.click(screen.getByRole('button', { name: 'Clock in' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('NOT recorded');
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(onChanged).toHaveBeenCalledTimes(1); // reloads the real state
  });

  it('on a network error, does not retry and asks the employee to check the reloaded status', async () => {
    const fetchMock = mockFetch(new TypeError('Failed to fetch'));
    const { onChanged, user } = setup();

    await user.click(screen.getByRole('button', { name: 'Clock in' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('unknown whether your punch was recorded');
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(onChanged).toHaveBeenCalledTimes(1);
  });

  it('shows the open shift from a 409 instead of an error', async () => {
    mockFetch(json(409, { status: 409, code: 'already_clocked_in', openShift }));
    const { user } = setup();

    await user.click(screen.getByRole('button', { name: 'Clock in' }));

    expect(await screen.findByRole('status')).toHaveTextContent('You were already clocked in since Fri 04.12.2026, 08:00:00.');
  });

  it('disables the button while the request is pending', async () => {
    let resolve!: (r: Response) => void;
    vi.stubGlobal('fetch', vi.fn(() => new Promise<Response>((r) => { resolve = r; })));
    const { user } = setup();

    await user.click(screen.getByRole('button', { name: 'Clock in' }));

    const button = screen.getByRole('button', { name: 'Getting official time…' });
    expect(button).toBeDisabled();
    resolve(json(201, openShift));
    expect(await screen.findByRole('status')).toBeInTheDocument();
  });

  it('warns about an overdue open shift', () => {
    setup({ state: 'clockedIn', openShift: { ...openShift, isOverdue: true } });
    expect(screen.getByText(/forgot to clock out/)).toBeInTheDocument();
  });
});
