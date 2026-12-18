'use client';

import { useEffect } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useRouter } from 'next/navigation';
import { apiClient, ApiClientError } from '@/lib/api-client';
import { clearAuthenticatedClientState } from '@/lib/auth';
import { Card, MetricCard } from '@/components/ui/card';
import { useAdminIdentity } from './admin-session';

export interface AdminMetrics {
  totalRegisteredBusinesses: number;
  activeBusinesses: number;
  totalCustomers: number;
  totalAppointments: number;
}

export function AdminMetricCards({ data, loading = false }: { data?: AdminMetrics; loading?: boolean }) {
  const cards = data && [
    ['Total Registered Businesses', data.totalRegisteredBusinesses],
    ['Active Businesses', data.activeBusinesses],
    ['Total Platform Customers', data.totalCustomers],
    ['Total Platform Appointments', data.totalAppointments],
  ] as const;
  return <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4" aria-label="Platform metrics">
    {loading ? [0, 1, 2, 3].map(i => <Card key={i} loading />) : cards?.map(([title, value]) =>
      <MetricCard key={title} title={title} value={new Intl.NumberFormat('en-US').format(value)} />)}
  </div>;
}

export function AdminMetricsView({ title }: { title: string }) {
  const identity = useAdminIdentity();
  const router = useRouter();
  const cache = useQueryClient();
  const metrics = useQuery({
    queryKey: ['/api/v1/admin/metrics', identity.id],
    queryFn: ({ signal }) => apiClient<AdminMetrics>('/api/v1/admin/metrics', { signal, cache: 'no-store' }),
    staleTime: 0, refetchOnWindowFocus: true, retry: false,
  });
  const denied = metrics.error instanceof ApiClientError && [401, 403].includes(metrics.error.status);
  useEffect(() => {
    if (denied) void clearAuthenticatedClientState(cache).then(() => router.replace('/login?adminDenied=1'));
  }, [denied, cache, router]);
  if (denied) return <p role="status">Checking your session…</p>;
  return <div className="space-y-6">
    <header><h1 className="text-2xl font-semibold tracking-tight text-text-primary">{title}</h1>
      <p className="mt-1 text-sm text-text-secondary">Current platform-wide business and usage counts.</p></header>
    {metrics.isLoading ? <AdminMetricCards loading /> : metrics.isError || !metrics.data
      ? <div role="alert" className="rounded-lg border border-border bg-surface p-4">Unable to load platform metrics. <button className="min-h-11 text-primary underline" onClick={() => void metrics.refetch()}>Try again</button></div>
      : <><AdminMetricCards data={metrics.data} />
        <Card><h2 className="text-lg font-semibold">Platform activity summary</h2>
          <p className="mt-2 text-sm text-text-secondary">This snapshot includes all registered businesses, including inactive businesses. Customer and appointment totals include all businesses and all appointment statuses.</p>
          <p className="mt-2 text-sm text-text-secondary">Event history and trends are not available in the current metrics.</p>
        </Card></>}
  </div>;
}
