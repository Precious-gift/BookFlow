import { StatusBadge } from '@/components/ui/status-badge';
import type { Appointment } from '@/lib/appointments';
import { formatServicePrice } from '@/lib/services';

export function AppointmentList({ items, timeZone, currencyCode, currencySymbol, selectedId, onSelect }: { items: Appointment[]; timeZone: string; currencyCode: string; currencySymbol: string; selectedId: string | null; onSelect: (id: string) => void }) {
  const formatter = new Intl.DateTimeFormat('en-US', { timeZone, dateStyle: 'medium', timeStyle: 'short' });
  return <ul className="space-y-3">{items.map(item => <li key={item.id}>
    <button type="button" aria-pressed={selectedId === item.id} onClick={() => onSelect(item.id)} className="w-full rounded-lg border border-border border-l-4 border-l-primary bg-primary-subtle p-4 text-left hover:border-primary focus-visible:outline-2 focus-visible:outline-primary">
      <div className="flex flex-wrap items-center gap-2"><strong>{item.customer.name}</strong><StatusBadge status={item.status} size="sm" /></div>
      <p className="mt-2 text-sm text-text-secondary">{formatter.format(new Date(item.startTimeUtc))} · {item.customer.normalizedPhone}</p>
      <p className="mt-1 text-sm">{item.serviceNameSnapshot} · {formatServicePrice(item.servicePriceSnapshot, currencyCode, currencySymbol)}</p>
    </button>
  </li>)}</ul>;
}
