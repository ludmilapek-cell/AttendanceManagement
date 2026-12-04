import { addDays } from '../lib/dates';

interface Props {
  from: string;
  to: string;
  onChange: (range: { from: string; to: string }) => void;
}

/** Zurich-local dates, inclusive. Previous/next shift the range by its own length. */
export function DateRange({ from, to, onChange }: Props) {
  const days = Math.round((Date.parse(to) - Date.parse(from)) / 86_400_000) + 1;
  return (
    <span className="range">
      <button type="button" onClick={() => onChange({ from: addDays(from, -days), to: addDays(to, -days) })}>‹</button>
      <label>
        From <input type="date" value={from} onChange={(e) => e.target.value && onChange({ from: e.target.value, to })} />
      </label>
      <label>
        To <input type="date" value={to} onChange={(e) => e.target.value && onChange({ from, to: e.target.value })} />
      </label>
      <button type="button" onClick={() => onChange({ from: addDays(from, days), to: addDays(to, days) })}>›</button>
    </span>
  );
}
