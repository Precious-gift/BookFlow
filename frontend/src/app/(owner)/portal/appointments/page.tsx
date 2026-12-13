'use client';

import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useCurrentUser } from '@/lib/auth';
import { useBusinessProfile, type BusinessProfile } from '@/lib/business-profile';
import { currentMonth, fetchAppointmentPage, fetchCalendar, validRange, type Filters } from '@/lib/appointments';
import { AppointmentFilterBar } from '@/components/appointments/appointment-filter-bar';
import { CalendarView } from '@/components/appointments/calendar-view';
import { AgendaView } from '@/components/appointments/agenda-view';
import { AppointmentDetailsDrawer } from '@/components/appointments/appointment-details-drawer';

function Directory({ profile, tenant }: { profile: BusinessProfile; tenant: string }) {
  const [filters, setFilters] = useState<Filters>(() => { const [startDate, endDate] = currentMonth(profile.timeZoneId); return { startDate, endDate, statuses: [] }; });
  const [view, setView] = useState<'calendar' | 'agenda'>('agenda');
  const [page, setPage] = useState(1);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const valid = validRange(filters.startDate, filters.endDate);
  const normalized = { ...filters, statuses: [...filters.statuses].sort() };
  const query = useQuery({
    queryKey: ['/api/v1/appointments', tenant, view, normalized, view === 'agenda' ? page : 1, view === 'agenda' ? 50 : 100],
    queryFn: ({ signal }) => view === 'agenda' ? fetchAppointmentPage(normalized, page, 50, signal) : fetchCalendar(normalized, signal),
    enabled: valid,
  });
  const changeFilters = (next: Filters) => { setFilters(next); setPage(1); setSelectedId(null); };
  return <div className="space-y-6">
    <div><p className="text-xs text-text-muted">Portal / Appointments</p><h1 className="mt-2 text-2xl font-bold text-text-primary sm:text-3xl">Appointments</h1><p className="mt-1 text-sm text-text-secondary">Browse appointments across your business schedule.</p></div>
    <div className="flex gap-2" aria-label="Appointment view">{(['calendar', 'agenda'] as const).map(option => <button key={option} type="button" aria-pressed={view === option} onClick={() => { setView(option); setSelectedId(null); }} className={`min-h-11 rounded-md px-4 text-sm font-medium ${view === option ? 'bg-primary text-white' : 'bg-surface-secondary text-text-primary'}`}>{option === 'calendar' ? 'Calendar' : 'Agenda'}</button>)}</div>
    <AppointmentFilterBar filters={filters} onChange={changeFilters} />
    {!valid ? <p role="alert" className="text-status-cancelled-text">Enter a valid date range of no more than 366 days.</p> : query.isLoading ? <p role="status" aria-busy="true">Loading appointments…</p> : query.isError ? <div role="alert" className="rounded-lg border border-status-cancelled-border bg-status-cancelled-bg p-4"><p>Unable to load appointments.</p><button type="button" onClick={() => query.refetch()} className="mt-2 min-h-11 rounded-md border border-border bg-surface px-4">Try again</button></div> : query.data ? <>
      {query.data.totalCount === 0 ? <div className="rounded-xl border border-border bg-surface p-8 text-center"><h2 className="font-semibold">No appointments found</h2><p className="mt-2 text-sm text-text-secondary">{filters.statuses.length ? 'No appointments match these filters.' : 'There are no appointments in this date range.'}</p></div> : view === 'agenda' ? <AgendaView data={query.data} timeZone={profile.timeZoneId} currencyCode={profile.currencyCode} currencySymbol={profile.currencySymbol} selectedId={selectedId} onSelect={setSelectedId} onPage={setPage} /> : <CalendarView items={query.data.items} startDate={filters.startDate} endDate={filters.endDate} timeZone={profile.timeZoneId} currencyCode={profile.currencyCode} currencySymbol={profile.currencySymbol} selectedId={selectedId} onSelect={setSelectedId} />}
    </> : null}
    {selectedId && <AppointmentDetailsDrawer key={`${tenant}:${selectedId}`} id={selectedId} tenant={tenant} profile={profile} onClose={() => setSelectedId(null)} />}
  </div>;
}

export default function AppointmentsPage() {
  const profile = useBusinessProfile();
  const user = useCurrentUser();
  if (profile.isLoading || user.isLoading) return <p role="status">Loading appointments…</p>;
  if (profile.isError || user.isError || !profile.data || !user.data?.businessId) return <div role="alert"><p>Unable to load your business information.</p><button type="button" className="min-h-11 underline" onClick={() => { profile.refetch(); user.refetch(); }}>Try again</button></div>;
  return <Directory key={user.data.businessId} profile={profile.data} tenant={user.data.businessId} />;
}
