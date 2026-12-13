import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import AppointmentsPage from '@/app/(owner)/portal/appointments/page';
import { apiClient } from '@/lib/api-client';
import { currentMonth, decodeAppointmentPage, fetchCalendar, validRange } from '@/lib/appointments';

vi.mock('@/components/appointments/appointment-details-drawer', () => ({ AppointmentDetailsDrawer: ({ id }: { id: string }) => <div role="dialog">Details for {id}</div> }));

vi.mock('@/lib/api-client', async () => ({ ...(await vi.importActual<typeof import('@/lib/api-client')>('@/lib/api-client')), apiClient: vi.fn() }));
const client = vi.mocked(apiClient);
const profile = { name: 'Studio', slug: 'studio', timeZoneId: 'America/Los_Angeles', currencyCode: 'USD', currencySymbol: '$', bio: null, logoUrl: null, category: null, address: null, phone: null, email: null };
const appointment = { id: 'one', status: 'Pending', startTimeUtc: '2025-03-01T01:00:00Z', endTimeUtc: '2025-03-01T02:00:00Z', serviceNameSnapshot: 'Historic cut', servicePriceSnapshot: '12500.50', customer: { name: 'Jane Doe', normalizedPhone: '+15550123' } };
function renderPage() { return render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><AppointmentsPage /></QueryClientProvider>); }
function setup(handler: (url: URL, signal?: AbortSignal | null) => unknown = () => ({ items: [appointment], totalCount: 1, page: 1, pageSize: 50 })) {
  client.mockImplementation((path, options) => {
    if (path === '/api/v1/business-profile') return Promise.resolve(profile);
    if (path === '/api/v1/auth/me') return Promise.resolve({ id: 'owner', businessId: 'tenant', email: 'owner@example.com', role: 'Owner' });
    return Promise.resolve(handler(new URL(path, 'http://localhost'), options?.signal));
  });
}
describe('appointment directory', () => {
  beforeEach(() => { vi.clearAllMocks(); setup(); });
  it('renders the historical service, contact, local time, status and selection without mutation controls', async () => {
    renderPage();
    expect(await screen.findByText('Historic cut · $12,500.50 USD')).toBeInTheDocument();
    expect(screen.getByText(/Feb 28, 2025, 5:00 PM/)).toHaveTextContent('+15550123');
    expect(screen.getByRole('status', { name: 'Status: Pending' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /Jane Doe/ }));
    expect(screen.getByRole('dialog')).toHaveTextContent('Details for one');
    expect(screen.queryByRole('button', { name: /^(reschedule|confirm|cancel appointment|mark completed)$/i })).not.toBeInTheDocument();
  });
  it('sends status filters and renders filtered empty results', async () => {
    setup(url => url.searchParams.has('status') ? { items: [], totalCount: 0, page: 1, pageSize: 50 } : { items: [appointment], totalCount: 1, page: 1, pageSize: 50 });
    renderPage(); await screen.findByText('Historic cut · $12,500.50 USD');
    fireEvent.click(screen.getByRole('button', { name: 'Confirmed' }));
    expect(await screen.findByText('No appointments match these filters.')).toBeInTheDocument();
    const paths = client.mock.calls.map(([path]) => path);
    const url = new URL(paths.find(path => path.includes('status=Confirmed'))!, 'http://localhost');
    expect(url.searchParams.get('page')).toBe('1'); expect(url.searchParams.get('startDate')).toMatch(/^\d{4}-\d{2}-01$/);
  });
  it('paginates, resets page on filter changes and preserves filters across views', async () => {
    setup(url => ({ items: [appointment], totalCount: 51, page: Number(url.searchParams.get('page')), pageSize: Number(url.searchParams.get('pageSize')) }));
    renderPage(); await screen.findByText(/Showing 1–1 of 51/);
    fireEvent.click(screen.getByRole('button', { name: 'Next' }));
    await screen.findByText(/Showing 51–51 of 51/);
    fireEvent.click(screen.getByRole('button', { name: 'Pending' }));
    await waitFor(() => expect(client.mock.calls.some(([path]) => path.includes('page=1') && path.includes('status=Pending'))).toBe(true));
    fireEvent.click(screen.getByRole('button', { name: 'Confirmed' }));
    await waitFor(() => expect(client.mock.calls.some(([path]) => path.includes('status=Pending') && path.includes('status=Confirmed'))).toBe(true));
    fireEvent.click(screen.getByRole('button', { name: 'Calendar' }));
    await waitFor(() => expect(client.mock.calls.some(([path]) => path.includes('pageSize=100') && path.includes('status=Pending') && path.includes('status=Confirmed'))).toBe(true));
    expect(screen.getByRole('button', { name: 'Pending' })).toHaveAttribute('aria-pressed', 'true');
  });
  it('shows loading, empty and error states', async () => {
    setup(() => new Promise(() => {})); const first = renderPage();
    expect(await screen.findByText('Loading appointments…')).toBeInTheDocument(); first.unmount();
    setup(() => ({ items: [], totalCount: 0, page: 1, pageSize: 50 })); const second = renderPage();
    expect(await screen.findByText('There are no appointments in this date range.')).toBeInTheDocument(); second.unmount();
    setup(() => Promise.reject(new Error('offline'))); renderPage();
    expect(await screen.findByText('Unable to load appointments.')).toBeInTheDocument(); expect(screen.getByRole('button', { name: 'Try again' })).toBeInTheDocument();
  });
  it('uses business local dates and validates inclusive ranges', () => {
    expect(currentMonth('America/Los_Angeles', new Date('2025-03-01T01:00:00Z'))).toEqual(['2025-02-01', '2025-02-28']);
    expect(validRange('2024-01-01', '2024-12-31')).toBe(true); expect(validRange('2024-01-01', '2025-01-01')).toBe(false);
  });
  it('does not publish an incomplete calendar when a page fails', async () => {
    client.mockImplementation(() => Promise.resolve({ items: [appointment], totalCount: 2, page: 1, pageSize: 100 }));
    await expect(fetchCalendar({ startDate: '2025-01-01', endDate: '2025-01-31', statuses: [] }, new AbortController().signal)).rejects.toThrow();
  });
  it('does not replace newer results with a stale response', async () => {
    let resolveOld!: (value: unknown) => void;
    let oldSignal: AbortSignal | null | undefined;
    setup((url, signal) => {
      if (!url.searchParams.has('status')) { oldSignal = signal; return new Promise(resolve => { resolveOld = resolve; }); }
      return { items: [], totalCount: 0, page: 1, pageSize: 50 };
    });
    renderPage(); await screen.findByRole('button', { name: 'Pending' });
    await waitFor(() => expect(resolveOld).toBeDefined());
    fireEvent.click(screen.getByRole('button', { name: 'Pending' }));
    expect(await screen.findByText('No appointments match these filters.')).toBeInTheDocument();
    expect(oldSignal?.aborted).toBe(true);
    resolveOld({ items: [appointment], totalCount: 1, page: 1, pageSize: 50 });
    await waitFor(() => expect(screen.queryByText('Historic cut · $12,500.50 USD')).not.toBeInTheDocument());
  });
  it('loads all calendar pages within the same range', async () => {
    client.mockImplementation(path => { const url = new URL(path, 'http://localhost'); const page = Number(url.searchParams.get('page')); return Promise.resolve({ items: page === 1 ? Array.from({ length: 100 }, (_, i) => ({ ...appointment, id: String(i) })) : [{ ...appointment, id: 'last' }], totalCount: 101, page, pageSize: 100 }); });
    const result = await fetchCalendar({ startDate: '2025-01-01', endDate: '2025-01-31', statuses: ['Pending'] }, new AbortController().signal);
    expect(result.items).toHaveLength(101);
    expect(client.mock.calls.map(([path]) => new URL(path, 'http://localhost').searchParams.get('page'))).toEqual(['1', '2']);
  });
  it('preserves decimal snapshot digits and quoted customer text during decoding', () => {
    const result = decodeAppointmentPage('{"items":[{"servicePriceSnapshot":9999999999999999.99,"customer":{"name":"servicePriceSnapshot: 1.00"}}],"totalCount":1,"page":1,"pageSize":50}');
    expect(result.items[0].servicePriceSnapshot).toBe('9999999999999999.99');
    expect(result.items[0].customer.name).toBe('servicePriceSnapshot: 1.00');
  });
});
