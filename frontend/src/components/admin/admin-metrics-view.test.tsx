import React from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import AdminLayout from '@/app/(admin)/admin/layout';
import Dashboard from '@/app/(admin)/admin/page';
import Usage from '@/app/(admin)/admin/usage/page';
import { AdminMetricCards } from './admin-metrics-view';

const replace = vi.fn();
vi.mock('next/navigation', () => ({ useRouter: () => ({ replace }), usePathname: () => '/admin' }));
const admin = { id: 'a', role: 'Admin', email: 'admin@example.com', businessId: null };
const counts = { totalRegisteredBusinesses: 1234, activeBusinesses: 987, totalCustomers: 5432, totalAppointments: 12345 };
function response(data: unknown, status = 200) { return new Response(JSON.stringify(data), { status, headers: { 'Content-Type': 'application/json' } }); }
function setup(page = <Dashboard />) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } });
  render(<QueryClientProvider client={client}><AdminLayout>{page}</AdminLayout></QueryClientProvider>);
  return client;
}
afterEach(() => { cleanup(); vi.unstubAllGlobals(); replace.mockReset(); });

describe('Admin metrics', () => {
  it('renders all four formatted API counts in AdminMetricCards', () => {
    render(<AdminMetricCards data={counts} />);
    for (const value of ['1,234', '987', '5,432', '12,345']) expect(screen.getByText(value)).toBeInTheDocument();
    for (const label of ['Total Registered Businesses', 'Active Businesses', 'Total Platform Customers', 'Total Platform Appointments']) expect(screen.getByText(label)).toBeInTheDocument();
  });
  it.each([['Dashboard', <Dashboard key="dashboard" />], ['Usage', <Usage key="usage" />]])('allows an Admin to view %s and the aggregate summary', async (_, page) => {
    const fetchMock = vi.fn(async (url: string) => response(url.includes('/auth/me') ? admin : counts));
    vi.stubGlobal('fetch', fetchMock); setup(page);
    expect(await screen.findByText('12,345')).toBeInTheDocument();
    expect(screen.getByText(/including inactive businesses/i)).toBeInTheDocument();
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });
  it.each([['anonymous', null], ['Owner', { ...admin, role: 'Owner' }]])('redirects %s without fetching metrics', async (_, user) => {
    const fetchMock = vi.fn(async () => user ? response(user) : response({}, 401));
    vi.stubGlobal('fetch', fetchMock); setup();
    await waitFor(() => expect(replace).toHaveBeenCalledWith('/login?adminDenied=1'));
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(screen.queryByText('Admin Dashboard', { selector: 'h1' })).not.toBeInTheDocument();
  });
  it('shows loading, zero values, and retries failures', async () => {
    let resolveMetrics!: (value: Response) => void;
    const fetchMock = vi.fn((url: string) => url.includes('/auth/me') ? Promise.resolve(response(admin)) : new Promise<Response>(resolve => { resolveMetrics = resolve; }));
    vi.stubGlobal('fetch', fetchMock); setup();
    await screen.findAllByLabelText('Loading card content');
    resolveMetrics(response({}, 500));
    fireEvent.click(await screen.findByRole('button', { name: 'Try again' }));
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(3));
    resolveMetrics(response({ totalRegisteredBusinesses: 0, activeBusinesses: 0, totalCustomers: 0, totalAppointments: 0 }));
    expect(await screen.findAllByText('0')).toHaveLength(4);
  });
  it.each([401, 403])('clears cached data and redirects on metrics HTTP %s', async status => {
    vi.stubGlobal('fetch', vi.fn(async (url: string) => url.includes('/auth/me') ? response(admin) : response({}, status)));
    const client = setup();
    await waitFor(() => expect(replace).toHaveBeenCalledWith('/login?adminDenied=1'));
    expect(client.getQueryData(['/api/v1/admin/metrics', 'a'])).toBeUndefined();
  });
  it('does not show cached Admin metrics after an account change to Owner', async () => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    client.setQueryData(['/api/v1/admin/metrics', 'a'], counts);
    const fetchMock = vi.fn(async () => response({ ...admin, role: 'Owner' }));
    vi.stubGlobal('fetch', fetchMock);
    render(<QueryClientProvider client={client}><AdminLayout><Dashboard /></AdminLayout></QueryClientProvider>);
    await waitFor(() => expect(replace).toHaveBeenCalledWith('/login?adminDenied=1'));
    expect(screen.queryByText('12,345')).not.toBeInTheDocument();
    expect(client.getQueryData(['/api/v1/admin/metrics', 'a'])).toBeUndefined();
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });
});
