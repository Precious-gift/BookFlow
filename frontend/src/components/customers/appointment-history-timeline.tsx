import type { CustomerDossier } from '@/lib/customers';
import type { BusinessProfile } from '@/lib/business-profile';
import { formatServicePrice } from '@/lib/services';
import { StatusBadge } from '@/components/ui/status-badge';

export function AppointmentHistoryTimeline({ history, profile }: { history: CustomerDossier['appointmentHistory']; profile: BusinessProfile }) {
  return <section aria-labelledby="customer-history-title">
    <h3 id="customer-history-title" className="font-semibold">Appointment history ({history.length})</h3>
    <p className="mt-1 break-words text-xs text-text-secondary">All appointments · {profile.timeZoneId} · newest first</p>
    {!history.length ? <p className="mt-4 text-sm text-text-secondary">No appointment history yet.</p> : <ol className="mt-4 space-y-4 border-l border-border pl-4">
      {history.map(item => <li key={item.id} className="space-y-2 rounded-lg bg-surface-secondary p-3 text-sm">
        <div className="flex flex-wrap items-center justify-between gap-2"><time dateTime={item.startTimeUtc}>{new Intl.DateTimeFormat('en-US', { timeZone: profile.timeZoneId, dateStyle: 'medium', timeStyle: 'short' }).format(new Date(item.startTimeUtc))}</time><StatusBadge status={item.status} /></div>
        <p className="break-words font-medium">{item.serviceNameSnapshot}</p>
        <p>{formatServicePrice(item.servicePriceSnapshot, profile.currencyCode, profile.currencySymbol)}</p>
      </li>)}
    </ol>}
  </section>;
}
