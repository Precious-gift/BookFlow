'use client';

import Link from 'next/link';
import { useEffect, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useCurrentUser } from '@/lib/auth';
import { useBusinessProfile, type BusinessProfile } from '@/lib/business-profile';
import { apiClient } from '@/lib/api-client';
import { fetchCalendar, localDate } from '@/lib/appointments';
import { Card } from '@/components/ui/card';
import { MetricCardGrid, type Metrics } from '@/components/metric-card-grid';
import { StatusBadge } from '@/components/ui/status-badge';
import { AppointmentDetailsDrawer } from '@/components/appointments/appointment-details-drawer';

function Dashboard({ tenant, profile }: { tenant: string; profile: BusinessProfile }) {
  const [today, setToday] = useState(() => localDate(new Date(), profile.timeZoneId));
  const [selectedId, setSelectedId] = useState<string | null>(null);
  useEffect(() => {
    const update = () => setToday(localDate(new Date(), profile.timeZoneId));
    update();
    const timer = window.setInterval(update, 30000);
    window.addEventListener('focus', update);
    return () => { window.clearInterval(timer); window.removeEventListener('focus', update); };
  }, [profile.timeZoneId]);
  const metrics = useQuery({ queryKey: ['/api/v1/dashboard/metrics', tenant, today], queryFn: ({ signal }) => apiClient<Metrics>('/api/v1/dashboard/metrics', { signal, cache: 'no-store' }), staleTime: 0, refetchOnWindowFocus: true });
  const agenda = useQuery({ queryKey: ['/api/v1/appointments', tenant, 'dashboard', today], queryFn: ({ signal }) => fetchCalendar({ startDate: today, endDate: today, statuses: [] }, signal), staleTime: 0, refetchOnWindowFocus: true });
  const items = (agenda.data?.items ?? []).filter(item => item.status !== 'Cancelled').sort((a, b) => a.startTimeUtc.localeCompare(b.startTimeUtc) || a.id.localeCompare(b.id));
  const time = (value: string) => new Intl.DateTimeFormat('en-US', { timeZone: profile.timeZoneId, hour: 'numeric', minute: '2-digit' }).format(new Date(value));
  return <div className="space-y-6">
    <div><h1 className="text-2xl font-bold text-text-primary sm:text-3xl">Owner Dashboard</h1><p className="mt-1 text-sm text-text-secondary">Your business at a glance.</p></div>
    {metrics.isLoading ? <MetricCardGrid loading /> : metrics.isError || !metrics.data ? <div role="alert">Unable to load metrics. <button className="min-h-11 underline" onClick={() => metrics.refetch()}>Try again</button></div> : <MetricCardGrid data={metrics.data} loading={false} />}
    <Card><div className="flex flex-wrap items-center justify-between gap-3"><div><h2 className="text-lg font-semibold">Today&apos;s Agenda</h2><p className="text-sm text-text-secondary">{today} · {profile.timeZoneId}</p></div><Link className="min-h-11 inline-flex items-center text-primary underline" href="/portal/appointments">View all appointments</Link></div>
      {agenda.isLoading ? <div role="status" aria-busy="true" className="mt-4 h-24 animate-pulse rounded bg-surface-secondary">Loading agenda…</div> : agenda.isError ? <div role="alert" className="mt-4">Unable to load today&apos;s agenda. <button className="min-h-11 underline" onClick={() => agenda.refetch()}>Try again</button></div> : items.length === 0 ? <p className="mt-5 text-sm text-text-secondary">No appointments today.</p> : <ul className="mt-4 divide-y divide-border">{items.map(item => <li key={item.id} className="flex flex-wrap items-center justify-between gap-3 py-3"><div className="min-w-0"><p className="font-medium">{time(item.startTimeUtc)} · {item.customer.name}</p><p className="break-words text-sm text-text-secondary">{item.serviceNameSnapshot}</p></div><div className="flex items-center gap-3"><StatusBadge status={item.status} /><button className="min-h-11 underline" onClick={() => setSelectedId(item.id)}>Details</button></div></li>)}</ul>}
    </Card>
    <Card><h2 className="text-lg font-semibold">Quick actions</h2><nav aria-label="Quick actions" className="mt-3 flex flex-wrap gap-3">{[['Add Service', '/portal/services'], ['Set Hours', '/portal/availability'], ['View All Appointments', '/portal/appointments']].map(([label, href]) => <Link key={href} href={href} className="inline-flex min-h-11 items-center rounded-md border border-border px-4 text-sm font-medium">{label}</Link>)}</nav></Card>
    {selectedId && <AppointmentDetailsDrawer key={`${tenant}:${selectedId}`} id={selectedId} tenant={tenant} profile={profile} onClose={() => setSelectedId(null)} />}
  </div>;
}

export default function OwnerPortalOverviewPage() {
  const profile = useBusinessProfile();
  const user = useCurrentUser();
  if (profile.isLoading || user.isLoading) return <p role="status">Loading dashboard…</p>;
  if (profile.isError || user.isError || !profile.data || !user.data?.businessId) return <div role="alert">Unable to load your business information. <button className="min-h-11 underline" onClick={() => { profile.refetch(); user.refetch(); }}>Try again</button></div>;
  return <Dashboard key={user.data.businessId} tenant={user.data.businessId} profile={profile.data} />;
}
