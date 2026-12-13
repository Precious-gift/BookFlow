import { it, expect } from 'vitest';
import { render, screen, fireEvent, act, waitFor, within } from '@testing-library/react';
import { MetricCardGrid } from '@/components/metric-card-grid';
it('renders formatted backend values and loading without misleading zeros', () => {
  const view = render(<MetricCardGrid loading />);
  expect(screen.getAllByLabelText(/Loading metric/)).toHaveLength(4);
  expect(screen.queryByText('0')).not.toBeInTheDocument();
  view.rerender(<MetricCardGrid loading={false} data={{ todayAppointments: 1234, upcomingAppointments: 5678, totalCustomers: 91011, completedAppointments: 0 }} />);
  for (const value of ['1,234', '5,678', '91,011', '0']) expect(screen.getByText(value)).toBeInTheDocument();
  expect(screen.getByText('All CRM customer records')).toBeInTheDocument();
});


import Dashboard from './page';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { vi } from 'vitest';
import { apiClient } from '@/lib/api-client';
vi.mock('@/lib/api-client', async () => ({ ...(await vi.importActual<typeof import('@/lib/api-client')>('@/lib/api-client')), apiClient: vi.fn() }));
vi.mock('@/components/appointments/appointment-details-drawer', () => ({ AppointmentDetailsDrawer: () => null }));
it('uses the business date and renders ordered non-cancelled appointments and destinations', async () => {
  const client = vi.mocked(apiClient);
  client.mockImplementation(path => {
    if (path === '/api/v1/auth/me') return Promise.resolve({ businessId: 'tenant', role: 'Owner' });
    if (path === '/api/v1/business-profile') return Promise.resolve({ timeZoneId: 'Pacific/Kiritimati' });
    if (path === '/api/v1/dashboard/metrics') return Promise.resolve({ todayAppointments: 2, upcomingAppointments: 0, totalCustomers: 0, completedAppointments: 0 });
    return Promise.resolve({ items: [ { id: 'b', status: 'Pending', startTimeUtc: '2025-01-01T02:00:00Z', customer: { name: 'Later' }, serviceNameSnapshot: 'Service B' }, { id: 'a', status: 'Confirmed', startTimeUtc: '2025-01-01T01:00:00Z', customer: { name: 'Earlier' }, serviceNameSnapshot: 'Service A' }, { id: 'c', status: 'Cancelled', startTimeUtc: '2025-01-01T00:00:00Z', customer: { name: 'Cancelled person' }, serviceNameSnapshot: 'Service C' } ], totalCount: 3, page: 1, pageSize: 100 });
  });
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><Dashboard /></QueryClientProvider>);
  expect(await screen.findByText(/Earlier/)).toBeInTheDocument();
  expect(screen.queryByText(/Cancelled person/)).not.toBeInTheDocument();
  expect(screen.getByText(/Earlier/).compareDocumentPosition(screen.getByText(/Later/)) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  const url = new URL(client.mock.calls.find(([path]) => path.startsWith('/api/v1/appointments?'))![0], 'http://localhost');
  const date = new Intl.DateTimeFormat('en-CA', { timeZone: 'Pacific/Kiritimati', year: 'numeric', month: '2-digit', day: '2-digit' }).format(new Date());
  expect(url.searchParams.get('startDate')).toBe(date); expect(url.searchParams.get('endDate')).toBe(date);
  expect(screen.getByRole('link', { name: 'Add Service' })).toHaveAttribute('href', '/portal/services');
  expect(screen.getByRole('link', { name: 'Set Hours' })).toHaveAttribute('href', '/portal/availability');
  expect(screen.getByRole('link', { name: 'View All Appointments' })).toHaveAttribute('href', '/portal/appointments');
});

it('offers independent retry for metrics and agenda failures', async () => {
  const client = vi.mocked(apiClient);
  client.mockImplementation(path => {
    if (path === '/api/v1/auth/me') return Promise.resolve({ businessId: 'tenant', role: 'Owner' });
    if (path === '/api/v1/business-profile') return Promise.resolve({ timeZoneId: 'UTC' });
    return Promise.reject(new Error('offline'));
  });
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><Dashboard /></QueryClientProvider>);
  expect(await screen.findByText(/Unable to load metrics/)).toBeInTheDocument();
  expect(await screen.findByText(/Unable to load today's agenda/)).toBeInTheDocument();
  client.mockImplementation(path => path === '/api/v1/dashboard/metrics' ? Promise.resolve({ todayAppointments: 0, upcomingAppointments: 0, totalCustomers: 0, completedAppointments: 0 }) : Promise.resolve({ items: [], totalCount: 0, page: 1, pageSize: 100 }));
  for (const button of screen.getAllByRole('button', { name: 'Try again' })) fireEvent.click(button);
  expect(await screen.findByText('No appointments today.')).toBeInTheDocument();
  expect(screen.getAllByText('0')).toHaveLength(4);
});


it('retrieves every agenda page once and renders each appointment in chronological order', async () => {
  const client = vi.mocked(apiClient); client.mockReset();
  const items = Array.from({ length: 101 }, (_, i) => ({ id: `id-${i}`, status: 'Pending', startTimeUtc: new Date(Date.UTC(2025, 0, 1, 0, i)).toISOString(), customer: { name: `Customer ${i}` }, serviceNameSnapshot: 'Historic service' })).reverse();
  client.mockImplementation(path => {
    if (path === '/api/v1/auth/me') return Promise.resolve({ businessId: 'tenant', role: 'Owner' });
    if (path === '/api/v1/business-profile') return Promise.resolve({ timeZoneId: 'UTC' });
    if (path === '/api/v1/dashboard/metrics') return Promise.resolve({ todayAppointments: 101, upcomingAppointments: 0, totalCustomers: 101, completedAppointments: 0 });
    const page = Number(new URL(path, 'http://localhost').searchParams.get('page'));
    return Promise.resolve({ items: page === 1 ? items.slice(0, 100) : items.slice(100), totalCount: 101, page, pageSize: 100 });
  });
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><Dashboard /></QueryClientProvider>);
  await screen.findByText(/Customer 100/);
  const rows = within(screen.getByRole('list')).getAllByRole('listitem');
  expect(rows).toHaveLength(101);
  rows.forEach((row, i) => expect(row).toHaveTextContent(`Customer ${i}`));
  const pages = client.mock.calls.filter(([path]) => path.startsWith('/api/v1/appointments?')).map(([path]) => new URL(path, 'http://localhost').searchParams.get('page'));
  expect(pages).toEqual(['1', '2']);
});

it('requests the next business-local date after midnight regardless of browser timezone', async () => {
  const client = vi.mocked(apiClient); client.mockReset();
  vi.useFakeTimers({ shouldAdvanceTime: true });
  vi.setSystemTime(new Date('2025-01-01T09:59:50Z'));
  try {
    client.mockImplementation(path => {
      if (path === '/api/v1/auth/me') return Promise.resolve({ businessId: 'tenant', role: 'Owner' });
      if (path === '/api/v1/business-profile') return Promise.resolve({ timeZoneId: 'Pacific/Kiritimati' });
      if (path === '/api/v1/dashboard/metrics') return Promise.resolve({ todayAppointments: 0, upcomingAppointments: 0, totalCustomers: 0, completedAppointments: 0 });
      return Promise.resolve({ items: [], totalCount: 0, page: 1, pageSize: 100 });
    });
    render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><Dashboard /></QueryClientProvider>);
    await screen.findByText('No appointments today.');
    expect(screen.getByText(/2025-01-01 · Pacific\/Kiritimati/)).toBeInTheDocument();
    await act(async () => { await vi.advanceTimersByTimeAsync(30000); });
    await waitFor(() => expect(screen.getByText(/2025-01-02 · Pacific\/Kiritimati/)).toBeInTheDocument());
    const dates = client.mock.calls.filter(([path]) => path.startsWith('/api/v1/appointments?')).map(([path]) => { const p = new URL(path, 'http://localhost').searchParams; return [p.get('startDate'), p.get('endDate')]; });
    expect(dates).toEqual([['2025-01-01', '2025-01-01'], ['2025-01-02', '2025-01-02']]);
  } finally { vi.useRealTimers(); }
});
