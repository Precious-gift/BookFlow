import { AppointmentList } from './appointment-list';
import { localDate, type Appointment } from '@/lib/appointments';

export function CalendarView({ items, startDate, endDate, timeZone, currencyCode, currencySymbol, selectedId, onSelect }: { items: Appointment[]; startDate: string; endDate: string; timeZone: string; currencyCode: string; currencySymbol: string; selectedId: string | null; onSelect: (id: string) => void }) {
  const groups = items.reduce<Record<string, Appointment[]>>((result, item) => { const date = localDate(item.startTimeUtc, timeZone); (result[date] ??= []).push(item); return result; }, {});
  const days: string[] = [];
  for (let value = Date.parse(`${startDate}T00:00:00Z`); value <= Date.parse(`${endDate}T00:00:00Z`); value += 86400000) days.push(new Date(value).toISOString().slice(0, 10));
  const months = days.reduce<Record<string, string[]>>((result, day) => { (result[day.slice(0, 7)] ??= []).push(day); return result; }, {});
  return <div className="space-y-4"><p className="text-sm text-text-secondary">{items.length} appointments in the visible date range</p>
    {Object.entries(months).map(([month, monthDays]) => <section key={month} aria-label={`Calendar ${month}`}><h2 className="mb-2 font-semibold">{month}</h2><div className="grid grid-cols-7 gap-1"><>{['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'].map(day => <span key={day} className="text-center text-xs text-text-secondary">{day}</span>)}</>{Array.from({ length: new Date(`${monthDays[0]}T00:00:00Z`).getUTCDay() }, (_, i) => <span key={`empty-${i}`} />)}{monthDays.map(day => <a key={day} href={groups[day] ? `#day-${day}` : undefined} className="min-w-0 rounded-md border border-border bg-surface p-1 text-center text-xs sm:p-2"><span className="block">{Number(day.slice(8))}</span><span className="block text-text-secondary">{groups[day]?.length ?? 0}</span><span className="sr-only"> appointments on {day}</span></a>)}</div></section>)}
    {Object.entries(groups).map(([date, appointments]) => <section id={`day-${date}`} key={date} className="rounded-xl border border-border bg-surface p-4"><h2 className="mb-3 font-semibold">{date}</h2><AppointmentList items={appointments} timeZone={timeZone} currencyCode={currencyCode} currencySymbol={currencySymbol} selectedId={selectedId} onSelect={onSelect} /></section>)}
  </div>;
}
