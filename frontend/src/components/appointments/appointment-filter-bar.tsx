import type { AppointmentStatus } from '@/components/ui/status-badge';
import type { Filters } from '@/lib/appointments';

const statuses: AppointmentStatus[] = ['Pending', 'Confirmed', 'Completed', 'Cancelled'];
export function AppointmentFilterBar({ filters, onChange }: { filters: Filters; onChange: (filters: Filters) => void }) {
  return <div className="space-y-4 rounded-xl border border-border bg-surface p-4">
    <div className="flex flex-wrap gap-4">{(['startDate', 'endDate'] as const).map(key => <label key={key} className="grid gap-1 text-sm font-medium">{key === 'startDate' ? 'Start date' : 'End date'}<input type="date" value={filters[key]} onChange={event => onChange({ ...filters, [key]: event.target.value })} className="min-h-11 rounded-md border border-border bg-surface px-3" /></label>)}</div>
    <fieldset><legend className="mb-2 text-sm font-medium">Status</legend><div className="flex flex-wrap gap-2">{statuses.map(status => <button type="button" key={status} aria-pressed={filters.statuses.includes(status)} onClick={() => onChange({ ...filters, statuses: filters.statuses.includes(status) ? filters.statuses.filter(s => s !== status) : [...filters.statuses, status] })} className={`min-h-11 rounded-full border px-4 text-sm font-medium ${filters.statuses.includes(status) ? 'border-primary bg-primary text-white' : 'border-border bg-surface-secondary text-text-primary'}`}>{status}</button>)}</div></fieldset>
  </div>;
}
