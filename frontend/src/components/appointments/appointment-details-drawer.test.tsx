import { beforeEach, describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { AppointmentDetailsDrawer } from './appointment-details-drawer';
import type { AppointmentDetails } from '@/lib/appointments';
import { bootstrapCsrf } from '@/lib/csrf';

vi.mock('@/lib/csrf', async () => ({ ...(await vi.importActual<typeof import('@/lib/csrf')>('@/lib/csrf')), bootstrapCsrf: vi.fn() }));

// Keep T-38 assertions scoped to status actions; T-40 verifies the eligibility read and modal.
vi.mock('./reschedule-action', () => ({ RescheduleAction: () => null }));

const tag = '"0x00000000000007D1"';
const freshTag = '"0x00000000000007D2"';
const details: AppointmentDetails = { id: 'one', referenceCode: 'ABC123', status: 'Pending', startTimeUtc: '2025-03-01T01:00:00Z', endTimeUtc: '2025-03-01T02:00:00Z', serviceNameSnapshot: 'Historical cut', servicePriceSnapshot: '12500.75', serviceDurationSnapshot: 60, customer: { id: 'customer', name: 'Jane Doe', normalizedPhone: '+15550123', email: 'jane@example.com', isPhoneValid: true } };
const profile = { name: 'Studio', slug: 'studio', timeZoneId: 'America/Los_Angeles', currencyCode: 'USD', currencySymbol: '$', bio: null, logoUrl: null, category: null, address: null, phone: null, email: null };
const response = (value: unknown, etag = tag, status = 200) => new Response(JSON.stringify(value), { status, headers: { 'Content-Type': 'application/json', ETag: etag } });
const fetchMock = vi.fn<typeof fetch>();
function mount(id = 'one', cache = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: 3 } } })) {
  const close = vi.fn();
  const element = (selected: string) => <QueryClientProvider client={cache}><AppointmentDetailsDrawer key={selected} id={selected} tenant="tenant" profile={profile} onClose={close} /></QueryClientProvider>;
  const result = render(element(id));
  return { ...result, close, cache, select: (selected: string) => result.rerender(element(selected)) };
}
beforeEach(() => {
  vi.mocked(bootstrapCsrf).mockReset().mockResolvedValue(true);
  vi.stubGlobal('fetch', fetchMock); fetchMock.mockReset();
  fetchMock.mockImplementation(async () => response(details));
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', ''); this.querySelector<HTMLElement>('button')?.focus(); };
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open'); };
});
describe('T-38 appointment details', () => {
  it('loads and renders historical snapshots, customer, reference and business-local times without rescheduling', async () => {
    let resolve!: (value: Response) => void;
    fetchMock.mockReturnValueOnce(new Promise(r => { resolve = r; }));
    mount(); expect(screen.getByText('Loading appointment details…')).toBeInTheDocument();
    await act(async () => resolve(response(details)));
    expect(await screen.findByText('Historical cut')).toBeInTheDocument();
    expect(screen.getByText('60 minutes · $12,500.75 USD')).toBeInTheDocument();
    expect(screen.getByText('Reference: ABC123')).toBeInTheDocument();
    expect(screen.getByText('Feb 28, 2025, 5:00 PM')).toBeInTheDocument();
    expect(screen.getByText('Feb 28, 2025, 6:00 PM')).toBeInTheDocument();
    expect(screen.getByText('jane@example.com')).toBeInTheDocument();
    expect(screen.queryByText(/reschedule/i)).not.toBeInTheDocument();
  });
  it.each(['Pending', 'Confirmed', 'Completed', 'Cancelled'] as const)('maps %s actions from retrieved details', async status => {
    fetchMock.mockResolvedValueOnce(response({ ...details, status })); mount();
    await screen.findByText('Historical cut');
    expect(!!screen.queryByRole('button', { name: 'Confirm' })).toBe(status === 'Pending');
    expect(!!screen.queryByRole('button', { name: 'Mark Completed' })).toBe(status === 'Confirmed');
    expect(!!screen.queryByRole('button', { name: 'Cancel Appointment' })).toBe(['Pending', 'Confirmed'].includes(status));
  });
  it('MANDATORY: Confirm sends correct PUT, payload, exact individual If-Match and CSRF; synchronizes authoritative response and both tenant views', async () => {
    const cache = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    cache.setQueryData(['/api/v1/appointments', 'tenant', 'calendar'], { etag: 'directory-etag' });
    cache.setQueryData(['/api/v1/appointments', 'tenant', 'agenda'], { etag: 'directory-etag' });
    cache.setQueryData(['/api/v1/appointments', 'other', 'agenda'], {});
    const invalidate = vi.spyOn(cache, 'invalidateQueries');
    document.cookie = 'XSRF-TOKEN=csrf-value';
    fetchMock.mockResolvedValueOnce(response(details)).mockResolvedValueOnce(response({ ...details, status: 'Confirmed' }, freshTag));
    mount('one', cache); fireEvent.click(await screen.findByRole('button', { name: 'Confirm' }));
    await screen.findByRole('button', { name: 'Mark Completed' });
    const [url, options] = fetchMock.mock.calls[1];
    expect(url).toBe('/api/v1/appointments/one/status'); expect(options?.method).toBe('PUT');
    expect(JSON.parse(options?.body as string)).toEqual({ status: 'Confirmed' });
    expect(new Headers(options?.headers).get('If-Match')).toBe(tag);
    expect(new Headers(options?.headers).get('X-XSRF-TOKEN')).toBe('csrf-value');
    expect(options?.credentials).toBe('same-origin');
    expect(bootstrapCsrf).toHaveBeenCalledTimes(1);
    expect(invalidate).toHaveBeenCalledWith({ queryKey: ['/api/v1/appointments', 'tenant'] });
    expect(invalidate).toHaveBeenCalledWith({ queryKey: ['/api/v1/dashboard/metrics', 'tenant'] });
    expect(cache.getQueryState(['/api/v1/appointments', 'tenant', 'agenda'])?.isInvalidated).toBe(true);
    expect(cache.getQueryState(['/api/v1/appointments', 'tenant', 'calendar'])?.isInvalidated).toBe(true);
    expect(cache.getQueryState(['/api/v1/appointments', 'other', 'agenda'])?.isInvalidated).toBe(false);
    expect(cache.getQueryData(['appointment-details', 'tenant', 'one'])).toMatchObject({ etag: freshTag, data: { status: 'Confirmed' } });
  });
  it('requires cancellation confirmation; dismissal sends no PUT; confirmation persists Cancelled', async () => {
    fetchMock.mockResolvedValueOnce(response(details)).mockResolvedValueOnce(response({ ...details, status: 'Cancelled' }, freshTag));
    mount(); fireEvent.click(await screen.findByRole('button', { name: 'Cancel Appointment' }));
    const dialog = screen.getByRole('dialog', { name: 'Cancel appointment?' });
    expect(within(dialog).getByText(/subject to current availability rules/)).toBeInTheDocument();
    fireEvent.click(within(dialog).getByRole('button', { name: 'Keep appointment' }));
    expect(fetchMock).toHaveBeenCalledTimes(1);
    fireEvent.click(screen.getByRole('button', { name: 'Cancel Appointment' }));
    fireEvent.click(screen.getByRole('button', { name: 'Yes, cancel appointment' }));
    await screen.findByText('Appointment cancelled successfully.');
    expect(JSON.parse(fetchMock.mock.calls[1][1]?.body as string)).toEqual({ status: 'Cancelled' });
    expect(screen.queryByRole('button', { name: 'Cancel Appointment' })).not.toBeInTheDocument();
  });
  it('prevents duplicate submissions and does not optimistically update status', async () => {
    fetchMock.mockResolvedValueOnce(response(details)).mockReturnValueOnce(new Promise(() => {})); mount();
    const button = await screen.findByRole('button', { name: 'Confirm' });
    fireEvent.click(button); fireEvent.click(button);
    await waitFor(() => expect(button).toBeDisabled()); expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(screen.getByRole('status', { name: 'Status: Pending' })).toBeInTheDocument();
  });
  it('blocks stale writes after 412 until explicit refresh, then recalculates actions and uses fresh token without replay', async () => {
    fetchMock.mockResolvedValueOnce(response(details)).mockResolvedValueOnce(response({ detail: 'Changed' }, tag, 412))
      .mockResolvedValueOnce(response({ ...details, status: 'Confirmed' }, freshTag))
      .mockResolvedValueOnce(response({ ...details, status: 'Completed' }, '"0x00000000000007D3"'));
    mount(); fireEvent.click(await screen.findByRole('button', { name: 'Confirm' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('This appointment has changed.');
    expect(screen.getByRole('dialog', { name: 'Appointment details' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Confirm' })); expect(fetchMock).toHaveBeenCalledTimes(2);
    fireEvent.click(screen.getByRole('button', { name: 'Refresh appointment' }));
    const complete = await screen.findByRole('button', { name: 'Mark Completed' });
    expect(fetchMock).toHaveBeenCalledTimes(3); expect(screen.queryByRole('button', { name: 'Confirm' })).not.toBeInTheDocument();
    fireEvent.click(complete); await screen.findByText('Appointment completed successfully.');
    expect(new Headers(fetchMock.mock.calls[3][1]?.headers).get('If-Match')).toBe(freshTag);
  });
  it.each([403, 400, 500, 0])('handles %s errors without mutation retries and blocks unsafe repeats', async status => {
    fetchMock.mockResolvedValueOnce(response(details));
    if (status) fetchMock.mockResolvedValueOnce(response({ detail: 'Server rejected update.' }, tag, status));
    else fetchMock.mockRejectedValueOnce(new TypeError('offline'));
    mount(); fireEvent.click(await screen.findByRole('button', { name: 'Confirm' }));
    const alert = await screen.findByRole('alert');
    if (status === 403) expect(alert).toHaveTextContent('Inactive businesses have read-only access.');
    if (!status || status === 500) expect(alert).toHaveTextContent('outcome is unknown');
    expect(screen.getByRole('button', { name: 'Confirm' })).toBeDisabled(); expect(fetchMock).toHaveBeenCalledTimes(2);
  });
  it.each([404, 500])('renders %s read error and retries explicitly', async status => {
    fetchMock.mockResolvedValueOnce(response({}, tag, status)).mockResolvedValueOnce(response(details)); mount();
    await screen.findByText(status === 404 ? 'Appointment not found.' : 'Unable to load appointment details.');
    fireEvent.click(screen.getByRole('button', { name: 'Try again' })); await screen.findByText('Historical cut');
  });
  it('prevents stale selection details and ETag from reaching the newly selected appointment', async () => {
    let resolve!: (response: Response) => void;
    fetchMock.mockReturnValueOnce(new Promise(r => { resolve = r; })).mockResolvedValueOnce(response({ ...details, id: 'two', referenceCode: 'SECOND', status: 'Confirmed' }, freshTag));
    const view = mount(); view.select('two'); await screen.findByText('Reference: SECOND');
    await act(async () => resolve(response(details)));
    expect(screen.queryByText('Reference: ABC123')).not.toBeInTheDocument();
    fetchMock.mockResolvedValueOnce(response({ ...details, id: 'two', status: 'Completed' }, freshTag));
    fireEvent.click(screen.getByRole('button', { name: 'Mark Completed' })); await screen.findByText('Appointment completed successfully.');
    expect(fetchMock.mock.calls[2][0]).toBe('/api/v1/appointments/two/status');
    expect(new Headers(fetchMock.mock.calls[2][1]?.headers).get('If-Match')).toBe(freshTag);
  });
  it('blocks actions without a valid individual strong ETag', async () => {
    fetchMock.mockResolvedValueOnce(response(details, 'W/"directory"')); mount();
    expect(await screen.findByRole('button', { name: 'Confirm' })).toBeDisabled();
  });
  it('does not PUT when authenticated CSRF bootstrap fails and permits a safe retry', async () => {
    vi.mocked(bootstrapCsrf).mockResolvedValueOnce(false);
    mount(); fireEvent.click(await screen.findByRole('button', { name: 'Confirm' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Unable to prepare a secure update.');
    expect(fetchMock).toHaveBeenCalledTimes(1);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Confirm' })).toBeEnabled());
  });
  it('keeps a failed conflict refresh blocked, then accepts the authoritative terminal status without replay', async () => {
    fetchMock.mockResolvedValueOnce(response(details)).mockResolvedValueOnce(response({}, tag, 412))
      .mockRejectedValueOnce(new TypeError('offline')).mockResolvedValueOnce(response({ ...details, status: 'Cancelled' }, freshTag));
    mount(); fireEvent.click(await screen.findByRole('button', { name: 'Confirm' }));
    await screen.findByRole('alert'); fireEvent.click(screen.getByRole('button', { name: 'Refresh appointment' }));
    await screen.findByText('Unable to load appointment details.');
    expect(screen.queryByRole('button', { name: 'Confirm' })).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    await screen.findByRole('status', { name: 'Status: Cancelled' });
    expect(fetchMock.mock.calls.filter(([, options]) => options?.method === 'PUT')).toHaveLength(1);
  });
  it('does not apply a late mutation to another selection or repopulate a cleared authenticated cache', async () => {
    let resolve!: (value: Response) => void;
    fetchMock.mockResolvedValueOnce(response(details)).mockReturnValueOnce(new Promise(r => { resolve = r; }))
      .mockResolvedValueOnce(response({ ...details, id: 'two', referenceCode: 'SECOND' }, freshTag));
    const view = mount(); fireEvent.click(await screen.findByRole('button', { name: 'Confirm' }));
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2));
    view.select('two'); await screen.findByText('Reference: SECOND');
    view.cache.clear();
    await act(async () => resolve(response({ ...details, status: 'Confirmed' }, freshTag)));
    expect(view.cache.getQueryData(['appointment-details', 'tenant', 'one'])).toBeUndefined();
    expect(screen.queryByText('Appointment confirmed successfully.')).not.toBeInTheDocument();
  });
  it('restores focus and body scrolling; Escape closes only the top confirmation', async () => {
    const trigger = document.createElement('button'); document.body.append(trigger); trigger.focus();
    const view = mount(); await screen.findByText('Historical cut');
    expect(document.body.style.overflow).toBe('hidden');
    fireEvent.click(screen.getByRole('button', { name: 'Cancel Appointment' }));
    fireEvent(screen.getByRole('dialog', { name: 'Cancel appointment?' }), new Event('cancel', { cancelable: true }));
    expect(view.close).not.toHaveBeenCalled(); expect(fetchMock).toHaveBeenCalledTimes(1);
    fireEvent(screen.getByRole('dialog', { name: 'Appointment details' }), new Event('cancel', { cancelable: true }));
    expect(view.close).toHaveBeenCalledTimes(1); view.unmount(); expect(trigger).toHaveFocus(); trigger.remove();
  });
});
