import { civilDate, dateLabel, monthRange, shiftMonth, type AvailabilityDay } from '@/lib/public-booking';

type Props = {
  month: string; today: string; zone: string; days?: AvailabilityDay[];
  selectedDate: string | null; loading: boolean; onMonth: (month: string) => void; onDate: (date: string) => void;
};

export function AvailabilityCalendar({ month, today, zone, days, selectedDate, loading, onMonth, onDate }: Props) {
  const first = civilDate(month + '-01');
  const title = first.toLocaleDateString('en-US', { month: 'long', year: 'numeric', timeZone: 'UTC' });
  const leading = (first.getUTCDay() + 6) % 7;
  const count = Number(monthRange(month, today).endDate.slice(-2));
  const counts = new Map(days?.map(day => [day.date, day.slots.length]));
  return <section aria-label="Availability calendar" className="panel calendar">
    <div className="calendar-heading">
      <div><h3 aria-live="polite">{title}</h3><p className="muted">{zone}</p></div>
      <div className="month-controls">
        <button aria-label="Previous month" disabled={month <= today.slice(0, 7)} onClick={() => onMonth(shiftMonth(month, -1))}>‹</button>
        <button aria-label="Return to current month" onClick={() => onMonth(today.slice(0, 7))}>Current</button>
        <button aria-label="Next month" disabled={month === '9999-12'} onClick={() => onMonth(shiftMonth(month, 1))}>›</button>
      </div>
    </div>
    <div className="days" aria-busy={loading}>
      {['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'].map(label => <span className="weekday" key={label}>{label}</span>)}
      {Array.from({ length: leading }, (_, index) => <span key={'pad' + index} aria-hidden="true" />)}
      {Array.from({ length: count }, (_, index) => {
        const number = index + 1;
        const date = month + '-' + String(number).padStart(2, '0');
        const past = date < today;
        const slots = counts.get(date);
        const selected = selectedDate === date && !!slots;
        const detail = past ? 'Past' : slots === undefined ? (loading ? 'Loading' : 'Unverified') :
          slots === 0 ? 'Unavailable' : slots + (slots === 1 ? ' slot' : ' slots');
        return <button key={date} type="button" className="day" data-past={past} data-open={!!slots}
          aria-current={date === today ? 'date' : undefined} aria-pressed={selected}
          aria-label={dateLabel(date) + ', ' + detail} disabled={past || !slots}
          onClick={() => onDate(date)}>
          <strong>{number}</strong><small aria-hidden="true">{selected ? '✓ Selected' : past ? '' : slots === 0 ? '—' : slots === undefined ? '…' : detail}</small>
        </button>;
      })}
    </div>
    <p className="legend"><span>● Open slots</span> <span>✓ Selected</span> <span>— Unavailable</span></p>
  </section>;
}
