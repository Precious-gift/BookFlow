import { beforeEach, describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { AppointmentDetailsDrawer } from './appointment-details-drawer';
import { bootstrapCsrf } from '@/lib/csrf';
import type { AppointmentDetails } from '@/lib/appointments';

vi.mock('@/lib/csrf', async () => ({ ...(await vi.importActual<typeof import('@/lib/csrf')>('@/lib/csrf')), bootstrapCsrf: vi.fn() }));
const tag = '"0x00000000000007D1"';
const freshTag = '"0x00000000000007D2"';
const details: AppointmentDetails = { id: 'one', referenceCode: 'T40', status: 'Pending', startTimeUtc: '2026-12-14T15:00:00Z', endTimeUtc: '2026-12-14T15:45:00Z', serviceNameSnapshot: 'Historical service', servicePriceSnapshot: '20.00', serviceDurationSnapshot: 45, customer: { id: 'customer', name: 'Jane', normalizedPhone: '+15550123', email: null, isPhoneValid: true } };
const profile = { name: 'Studio', slug: 'studio', timeZoneId: 'America/New_York', currencyCode: 'USD', currencySymbol: '$', bio: null, logoUrl: null, category: null, address: null, phone: null, email: null };
const slot = { startTimeUtc: '2026-12-14T16:15:00.0000000Z', endTimeUtc: '2026-12-14T17:00:00Z' };
const available = { timeZoneId: profile.timeZoneId, days: [{ date: '2026-12-14', slots: [slot] }, { date: '2026-12-15', slots: [] }] };
const response = (value: unknown, status = 200, etag = tag) => new Response(JSON.stringify(value), { status, headers: { 'Content-Type': 'application/json', ETag: etag } });
const fetcher = vi.fn<typeof fetch>();
let readDetails: AppointmentDetails;
let availabilityResponse: () => Promise<Response>;
let putResponse: () => Promise<Response>;
function mount() {
  const cache = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: 3 } } });
  cache.setQueryData(['/api/v1/appointments', 'tenant', 'agenda'], {});
  cache.setQueryData(['/api/v1/appointments', 'tenant', 'calendar'], {});
  cache.setQueryData(['/api/v1/appointments', 'other', 'agenda'], {});
  cache.setQueryData(['reschedule-availability', 'other', 'two'], {});
  cache.setQueryData(['public-booking', 'studio', 'availability', 'service'], {});
  const invalidate = vi.spyOn(cache, 'invalidateQueries');
  const close = vi.fn();
  const view = render(<QueryClientProvider client={cache}><AppointmentDetailsDrawer id="one" tenant="tenant" profile={profile} onClose={close} /></QueryClientProvider>);
  return { ...view, cache, invalidate, close };
}
const puts = () => fetcher.mock.calls.filter(([, options]) => options?.method === 'PUT');
const availabilityCalls = () => fetcher.mock.calls.filter(([url]) => String(url).includes('reschedule-availability'));
async function open() { const trigger = await screen.findByRole('button', { name: 'Reschedule' }); trigger.focus(); fireEvent.click(trigger); return screen.findByRole('dialog', { name: 'Reschedule appointment' }); }
async function select() {
  const dialog = screen.getByRole('dialog', { name: 'Reschedule appointment' });
  fireEvent.click(await within(dialog).findByRole('button', { name: /Monday, December 14, 2026, 1 slot/ }));
  fireEvent.click(within(dialog).getByRole('radio', { name: /11:15 AM/ }));
  return within(dialog).getByRole('button', { name: 'Save' });
}
beforeEach(() => {
  vi.setSystemTime(new Date('2026-12-12T12:00:00Z'));
  readDetails = { ...details };
  vi.mocked(bootstrapCsrf).mockReset().mockResolvedValue(true);
  document.cookie = 'XSRF-TOKEN=csrf-value; path=/';
  availabilityResponse = async () => response(available);
  putResponse = async () => { readDetails = { ...details, ...slot }; return response(readDetails, 200, freshTag); };
  fetcher.mockReset().mockImplementation(async (url, options) => {
    if (options?.method === 'PUT') return putResponse();
    if (String(url).includes('reschedule-availability')) return availabilityResponse();
    return response(readDetails, 200, puts().length ? freshTag : tag);
  });
  vi.stubGlobal('fetch', fetcher);
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', ''); this.querySelector<HTMLElement>('button')?.focus(); };
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open'); };
});
describe('T-40 owner rescheduling', () => {
  it.each(['Pending', 'Confirmed', 'Completed', 'Cancelled'] as const)('shows Reschedule only for eligible %s', async status => {
    readDetails.status = status; mount(); await screen.findByText('Historical service');
    if (status === 'Pending' || status === 'Confirmed') expect(await screen.findByRole('button', { name: 'Reschedule' })).toBeEnabled();
    else { expect(screen.queryByRole('button', { name: 'Reschedule' })).not.toBeInTheDocument(); expect(availabilityCalls()).toHaveLength(0); }
  });
  it('hides Reschedule when authoritative activation check returns 403', async () => {
    availabilityResponse = async () => response({}, 403); mount();
    await screen.findByText('Rescheduling is not permitted. Inactive businesses have read-only access.');
    expect(screen.queryByRole('button', { name: 'Reschedule' })).not.toBeInTheDocument();
  });
  it('MANDATORY: selection sends exact UTC PUT, individual If-Match and CSRF, closes and invalidates tenant caches', async () => {
    const { cache, invalidate } = mount(); const dialog = await open();
    expect(within(dialog).getByText(/Historical duration: 45 minutes/)).toHaveTextContent('America/New_York');
    expect(within(dialog).getByText(/Current:/)).toHaveTextContent('Dec 14, 2026, 10:00 AM');
    expect(await within(dialog).findByRole('button', { name: /Tuesday, December 15, 2026, Unavailable/ })).toBeDisabled();
    fireEvent.click(await select());
    await screen.findByText('Appointment rescheduled successfully.');
    expect(screen.queryByRole('dialog', { name: 'Reschedule appointment' })).not.toBeInTheDocument();
    expect(puts()).toHaveLength(1);
    const [url, options] = puts()[0];
    expect(url).toBe('/api/v1/appointments/one/reschedule');
    expect(JSON.parse(options!.body as string)).toEqual({ startTimeUtc: slot.startTimeUtc });
    expect(new Headers(options!.headers).get('If-Match')).toBe(tag);
    expect(new Headers(options!.headers).get('X-XSRF-TOKEN')).toBe('csrf-value');
    expect(options!.credentials).toBe('same-origin');
    expect(cache.getQueryData(['appointment-details', 'tenant', 'one'])).toMatchObject({ etag: freshTag, data: { startTimeUtc: slot.startTimeUtc } });
    for (const queryKey of [['/api/v1/dashboard/metrics', 'tenant'], ['/api/v1/appointments', 'tenant'], ['appointment-details', 'tenant', 'one'], ['reschedule-availability', 'tenant'], ['public-booking', 'studio', 'availability']]) expect(invalidate).toHaveBeenCalledWith({ queryKey });
    expect(cache.getQueryState(['/api/v1/appointments', 'other', 'agenda'])?.isInvalidated).toBe(false);
    expect(cache.getQueryState(['reschedule-availability', 'other', 'two'])?.isInvalidated).toBe(false);
    expect(availabilityCalls().every(([url]) => String(url).startsWith('/api/v1/appointments/one/reschedule-availability?'))).toBe(true);
  });
  it('prevents duplicate saves and keeps authoritative times until success', async () => {
    putResponse = () => new Promise(() => {}); mount(); await open(); const save = await select();
    fireEvent.click(save); fireEvent.click(save);
    await waitFor(() => expect(save).toBeDisabled()); expect(puts()).toHaveLength(1);
    expect(screen.getByRole('button', { name: 'Close' })).toBeDisabled();
    expect(screen.getByText(/Current:/)).toHaveTextContent('10:00 AM');
  });
  it('recovers from 409 by clearing selection and refetching availability without replay', async () => {
    putResponse = async () => response({}, 409); mount(); await open(); fireEvent.click(await select());
    await screen.findByText('That slot is no longer available. Choose another available time.');
    await waitFor(() => expect(availabilityCalls().length).toBeGreaterThan(2));
    expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled(); expect(puts()).toHaveLength(1);
    putResponse = async () => response({ ...details, ...slot }, 200, freshTag);
    fireEvent.click(await select()); await screen.findByText('Appointment rescheduled successfully.'); expect(puts()).toHaveLength(2);
  });
  it.each([412, 500, 0])('blocks %s stale or uncertain outcomes until explicit authoritative refresh with no replay', async status => {
    putResponse = async () => { if (!status) throw new TypeError('offline'); return response({}, status); };
    mount(); await open(); fireEvent.click(await select());
    await screen.findByText(status === 412 ? /This appointment has changed/ : /The update outcome is unknown/);
    expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled();
    readDetails = { ...details, status: 'Confirmed' };
    fireEvent.click(screen.getByRole('button', { name: 'Refresh appointment and availability' }));
    await waitFor(() => expect(screen.queryByText(/before saving again/)).not.toBeInTheDocument());
    expect(puts()).toHaveLength(1);
    putResponse = async () => response({ ...readDetails, ...slot }, 200, freshTag);
    fireEvent.click(await select()); await screen.findByText('Appointment rescheduled successfully.');
    expect(new Headers(puts()[1][1]!.headers).get('If-Match')).toBe(freshTag);
  });
  it('reevaluates terminal status after refresh and never replays a stale mutation', async () => {
    putResponse = async () => response({}, 412); mount(); await open(); fireEvent.click(await select());
    await screen.findByText(/This appointment has changed/); readDetails.status = 'Cancelled';
    fireEvent.click(screen.getByRole('button', { name: 'Refresh appointment and availability' }));
    await screen.findByText('This appointment can no longer be rescheduled.'); expect(puts()).toHaveLength(1);
    expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled();
  });
  it('keeps a failed details refresh blocked and preserves stale-write protection after dismissal', async () => {
    putResponse = async () => response({}, 412); mount(); await open(); fireEvent.click(await select());
    await screen.findByText(/This appointment has changed/);
    fetcher.mockImplementation(async url => String(url).includes('reschedule-availability') ? response(available) : response({}, 500));
    fireEvent.click(screen.getByRole('button', { name: 'Refresh appointment and availability' }));
    await screen.findByText('Unable to refresh. Please try again before saving.');
    fireEvent.click(screen.getByRole('button', { name: 'Close' }));
    expect(screen.getByRole('button', { name: 'Reschedule' })).toBeDisabled(); expect(puts()).toHaveLength(1);
  });
  it('shows loading, empty month, and request error separately', async () => {
    mount(); await screen.findByRole('button', { name: 'Reschedule' });
    let resolve!: (value: Response) => void;
    availabilityResponse = () => new Promise(r => { resolve = r; }); await open();
    expect(screen.getByText('Loading available dates and times…')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled();
    await act(async () => resolve(response({ ...available, days: [{ date: '2026-12-14', slots: [] }] })));
    await screen.findByText('No available dates this month. Try another month.');
    availabilityResponse = async () => response({}, 500);
    fireEvent.click(screen.getByRole('button', { name: 'Next month' })); await screen.findByText('Unable to load available times.');
    expect(screen.queryByText('No available dates this month. Try another month.')).not.toBeInTheDocument();
  });
  it('clears selection on date or availability changes and ignores late responses from the previous month', async () => {
    const view = mount(); await open(); await select();
    let resolve!: (value: Response) => void;
    availabilityResponse = () => new Promise(r => { resolve = r; });
    fireEvent.click(screen.getByRole('button', { name: 'Next month' }));
    await waitFor(() => expect(availabilityCalls().some(([url]) => String(url).includes('2027-01'))).toBe(true));
    availabilityResponse = async () => response(available);
    fireEvent.click(screen.getByRole('button', { name: 'Previous month' }));
    await select();
    await act(async () => resolve(response({ timeZoneId: profile.timeZoneId, days: [] })));
    expect(screen.getByRole('radio', { name: /11:15 AM/ })).toBeChecked();
    availabilityResponse = async () => response({ ...available, days: [{ date: '2026-12-14', slots: [] }] });
    await act(async () => { await view.cache.invalidateQueries({ queryKey: ['reschedule-availability', 'tenant'] }); });
    await waitFor(() => expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled());
    await screen.findByText('No available times on this date.');
  });
  it('dismisses the top modal with Escape and restores trigger focus without sending a mutation', async () => {
    const { close } = mount(); await open();
    fireEvent(screen.getByRole('dialog', { name: 'Reschedule appointment' }), new Event('cancel', { cancelable: true }));
    expect(close).not.toHaveBeenCalled(); expect(puts()).toHaveLength(0);
    expect(screen.getByRole('button', { name: 'Reschedule' })).toHaveFocus();
  });
  it.each([400, 403])('uses existing %s failure conventions and blocks submission', async status => {
    putResponse = async () => response({ detail: 'Invalid reschedule.' }, status); mount(); await open(); fireEvent.click(await select());
    await screen.findByText(status === 403 ? 'Rescheduling is not permitted. Inactive businesses have read-only access.' : 'Invalid reschedule.');
    expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled(); expect(puts()).toHaveLength(1);
  });
  it('does not send PUT when CSRF bootstrap fails', async () => {
    vi.mocked(bootstrapCsrf).mockResolvedValue(false); mount(); await open(); fireEvent.click(await select());
    await screen.findByText('Unable to prepare a secure update. Please try again.'); expect(puts()).toHaveLength(0);
  });
});
